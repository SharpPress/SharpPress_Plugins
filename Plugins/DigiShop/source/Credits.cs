using System.ComponentModel.DataAnnotations;
using SharpPress.Models;
using SharpPress.Plugins;

namespace DigiShop.Extensions
{
    public sealed record CreditOffer(decimal Amount, string Help = "", string Problem = "");

    public interface ICreditSource
    {
        string Id { get; }
        string Label { get; }
        string ReceiptName => Label;
        bool NeedsCode { get; }
        Task<CreditOffer?> OfferAsync(string username, string input, decimal due);
        Task<decimal> ReserveAsync(string orderNumber, string username, string input, decimal amount);
        Task ReleaseAsync(string orderNumber);
    }

    public interface ICreditProducts
    {
        Task<IReadOnlyCollection<int>> ProductIdsAsync();
    }

    public interface IAdminOrderSection
    {
        Task<string> HtmlAsync(Microsoft.AspNetCore.Http.HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items);
    }

    public sealed record CreditLine(string Id, string Label, bool NeedsCode, string Help, string Input, decimal Amount, string Problem, string ReceiptName);

    public sealed record CreditPlan(IReadOnlyList<CreditLine> Lines, decimal Due)
    {
        public decimal Used => Lines.Sum(line => line.Amount);
        public CreditLine? Problem => Lines.FirstOrDefault(line => line.Problem.Length > 0);
        public bool CoversAll => Used > 0 && Due == 0;

        public static async Task<CreditPlan> BuildAsync(IEnumerable<ICreditSource> sources, string username, IReadOnlyDictionary<string, string>? inputs, decimal total, int digits)
        {
            var left = total;
            var lines = new List<CreditLine>();
            foreach (var source in sources)
            {
                var input = inputs?.GetValueOrDefault(source.Id)?.Trim() ?? string.Empty;
                if (await source.OfferAsync(username, input, left) is not { } offer)
                    continue;
                var problem = input.Length > 0 ? offer.Problem : string.Empty;
                var amount = input.Length > 0 && problem.Length == 0 ? Math.Clamp(Floor(offer.Amount, digits), 0m, left) : 0m;
                lines.Add(new CreditLine(source.Id, source.Label, source.NeedsCode, offer.Help, input, amount, problem, source.ReceiptName));
                left -= amount;
            }

            return new CreditPlan(lines, left);
        }

        public static decimal Floor(decimal amount, int digits)
        {
            var scale = (decimal)Math.Pow(10, digits);
            return Math.Floor(amount * scale) / scale;
        }
    }

    public class ShopOrderCredit : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(40)] public string SourceId { get; set; } = string.Empty;
        [StringLength(120)] public string Label { get; set; } = string.Empty;
        [StringLength(100)] public string Input { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public bool Taken { get; set; }
    }

    public abstract class LedgerEntry : FeatherData
    {
        [StringLength(80)] public string Account { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        [StringLength(20)] public string Kind { get; set; } = string.Empty;
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(300)] public string Note { get; set; } = string.Empty;
        [StringLength(50)] public string By { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed class Ledger<T> where T : LedgerEntry, new()
    {
        public const string Spent = "spent";
        public const string Added = "added";
        public const string Adjusted = "adjusted";

        private readonly IPluginDatabase _db;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public Ledger(IPluginDatabase db, Func<DateTime> clock)
        {
            _db = db;
            _clock = clock;
        }

        public static string AccountOf(string username) => username.Trim().ToLowerInvariant();

        public async Task<IReadOnlyList<T>> EntriesAsync(string account)
            => (await _db.WhereAsync<T>(entry => entry.Account == account)).OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id).ToList();

        public async Task<decimal> BalanceAsync(string account)
            => account.Length == 0 ? 0m : (await _db.WhereAsync<T>(entry => entry.Account == account)).Sum(entry => entry.Amount);

        public async Task<IReadOnlyList<(string Account, decimal Balance)>> BalancesAsync()
            => (await _db.GetAllAsync<T>()).GroupBy(entry => entry.Account).Select(group => (group.Key, group.Sum(entry => entry.Amount))).OrderByDescending(pair => pair.Item2).ThenBy(pair => pair.Key).ToList();

        private async Task<bool> SetLockedAsync(string account, string kind, string orderNumber, decimal target, string note)
        {
            var current = (await _db.WhereAsync<T>(entry => entry.OrderNumber == orderNumber)).Where(entry => entry.Account == account && entry.Kind == kind).Sum(entry => entry.Amount);
            if (current == target)
                return false;
            await _db.SaveAsync(new T { Account = account, Kind = kind, OrderNumber = orderNumber, Amount = target - current, Note = note, CreatedAt = _clock() });
            return true;
        }

        public async Task<bool> AddForOrderAsync(string account, string orderNumber, decimal amount, string note = "")
        {
            if (account.Length == 0 || orderNumber.Length == 0)
                return false;
            await _gate.WaitAsync();
            try
            {
                return await SetLockedAsync(account, Added, orderNumber, amount, note);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> SpendAsync(string account, string orderNumber, decimal amount)
        {
            if (account.Length == 0 || orderNumber.Length == 0 || amount <= 0)
                return false;
            await _gate.WaitAsync();
            try
            {
                var rows = await _db.WhereAsync<T>(entry => entry.Account == account);
                var already = rows.Where(entry => entry.Kind == Spent && entry.OrderNumber == orderNumber).Sum(entry => entry.Amount);
                if (rows.Sum(entry => entry.Amount) - already < amount)
                    return false;
                await SetLockedAsync(account, Spent, orderNumber, -amount, string.Empty);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task GiveBackAsync(string orderNumber) => ClearAsync(orderNumber, Spent);

        public Task TakeBackAsync(string orderNumber) => ClearAsync(orderNumber, Added);

        private async Task ClearAsync(string orderNumber, string kind)
        {
            if (orderNumber.Length == 0)
                return;
            await _gate.WaitAsync();
            try
            {
                foreach (var account in (await _db.WhereAsync<T>(entry => entry.OrderNumber == orderNumber)).Where(entry => entry.Kind == kind).Select(entry => entry.Account).Distinct().ToList())
                    await SetLockedAsync(account, kind, orderNumber, 0m, string.Empty);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> AdjustAsync(string account, decimal amount, string note, string by)
        {
            if (account.Length == 0 || amount == 0)
                return false;
            await _gate.WaitAsync();
            try
            {
                if (amount < 0 && (await _db.WhereAsync<T>(entry => entry.Account == account)).Sum(entry => entry.Amount) + amount < 0)
                    return false;
                await _db.SaveAsync(new T { Account = account, Kind = Adjusted, Amount = amount, Note = note.Length > 300 ? note[..300] : note, By = by, CreatedAt = _clock() });
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task ForgetAsync(string account)
        {
            foreach (var entry in await _db.WhereAsync<T>(entry => entry.Account == account))
                await _db.DeleteAsync<T>(entry.Id);
        }
    }

    public static class CreditMath
    {
        public static decimal PaidShare(ShopOrder order, decimal lineTotal, string currency)
            => order.Subtotal <= 0 ? 0m : CreditPlan.Floor(lineTotal * Math.Clamp(1m - order.Discount / order.Subtotal, 0m, 1m), Money.Digits(currency));
    }
}
