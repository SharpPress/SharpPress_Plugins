using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace DonationGoals
{
    public class DonationGoal : FeatherData
    {
        [StringLength(160)] public string Title { get; set; } = string.Empty;
        [StringLength(120)] public string Slug { get; set; } = string.Empty;
        [StringLength(300)] public string Summary { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        [StringLength(500)] public string ImageUrl { get; set; } = string.Empty;
        public decimal Target { get; set; }
        public decimal MinAmount { get; set; }
        [StringLength(200)] public string Amounts { get; set; } = string.Empty;
        public DateTime? EndsAt { get; set; }
        public bool IsOpen { get; set; } = true;
        public bool ShowSupporters { get; set; } = true;
        public int SortOrder { get; set; }
        public int ProductId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool AcceptsAt(DateTime now) => IsOpen && ProductId > 0 && (EndsAt == null || EndsAt > now);

        public IReadOnlyList<decimal> Choices()
            => Amounts.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => decimal.TryParse(part, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0m)
                .Where(amount => amount > 0 && amount >= MinAmount).Distinct().Take(8).ToList();
    }

    public class DonationEntry : FeatherData
    {
        public int GoalId { get; set; }
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(96)] public string Username { get; set; } = string.Empty;
        [StringLength(80)] public string Name { get; set; } = string.Empty;
        [StringLength(300)] public string Message { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        [StringLength(3)] public string Currency { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed record GoalProgress(decimal Raised, int Count, int Percent);

    public sealed record Supporter(string Name, decimal Amount, int Count);

    public sealed class DonationService : IOpenPrices, ICreditProducts, ICheckoutFieldSource
    {
        public const string Url = "/donate";
        public const string NameField = "donor_name";
        public const string MessageField = "donor_message";
        public const decimal MaxAmount = 1_000_000_000m;

        private static readonly Regex SlugRule = new(@"^[\p{L}\p{Nd}]+(-[\p{L}\p{Nd}]+)*$", RegexOptions.CultureInvariant);

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile IReadOnlyList<DonationGoal> _goals = Array.Empty<DonationGoal>();
        private volatile IReadOnlyList<DonationEntry> _entries = Array.Empty<DonationEntry>();

        public DonationService(IPluginDatabase db, ITranslator translations, Func<IShop?> shop, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _shop = shop;
            _clock = clock;
        }

        public IReadOnlyList<DonationGoal> Goals => _goals;

        public IReadOnlyList<DonationEntry> Entries => _entries;

        public async Task LoadAsync()
        {
            _goals = (await _db.GetAllAsync<DonationGoal>()).OrderBy(goal => goal.SortOrder).ThenByDescending(goal => goal.Id).ToList();
            _entries = (await _db.GetAllAsync<DonationEntry>()).OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id).ToList();
        }

        public DonationGoal? Find(string slug) => _goals.FirstOrDefault(goal => goal.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));

        public bool Accepts(DonationGoal goal) => goal.AcceptsAt(_clock());

        public static string UrlOf(DonationGoal goal) => $"{Url}/{Uri.EscapeDataString(goal.Slug)}";

        public OpenPrice? For(int productId)
            => _goals.FirstOrDefault(goal => goal.ProductId == productId && productId > 0) is { } goal && Accepts(goal)
                ? new OpenPrice(goal.MinAmount, MaxAmount, UrlOf(goal))
                : null;

        public Task<IReadOnlyCollection<int>> ProductIdsAsync()
            => Task.FromResult<IReadOnlyCollection<int>>(_goals.Where(goal => goal.ProductId > 0).Select(goal => goal.ProductId).ToList());

        public FieldMode? Mode(string builtInKey) => null;

        public IReadOnlyList<CheckoutField> Fields
        {
            get
            {
                var products = _goals.Where(Accepts).Select(goal => goal.ProductId).ToList();
                return products.Count == 0
                    ? Array.Empty<CheckoutField>()
                    : new[]
                    {
                        new CheckoutField(NameField, _t["donationgoals.checkout.name"], "text", false, 80, "", _t["donationgoals.checkout.nameHelp"], null, products),
                        new CheckoutField(MessageField, _t["donationgoals.checkout.message"], "text", false, 300, "", _t["donationgoals.checkout.messageHelp"], null, products)
                    };
            }
        }

        private string Currency => _shop()?.Currency ?? string.Empty;

        private IEnumerable<DonationEntry> Counted(int goalId)
        {
            var currency = Currency;
            return _entries.Where(entry => (goalId == 0 || entry.GoalId == goalId) && entry.Currency == currency);
        }

        public GoalProgress Progress(DonationGoal goal)
        {
            var entries = Counted(goal.Id).ToList();
            var raised = entries.Sum(entry => entry.Amount);
            return new GoalProgress(raised, entries.Count, goal.Target > 0 ? (int)Math.Min(9999m, Math.Floor(Math.Max(0m, raised) / goal.Target * 100m)) : 0);
        }

        public IReadOnlyList<Supporter> Top(int goalId, int limit)
            => Counted(goalId).Where(entry => entry.Name.Length > 0)
                .GroupBy(entry => entry.Username.Length > 0 ? "u:" + entry.Username.ToLowerInvariant() : "n:" + entry.Name.ToLowerInvariant())
                .Select(group => new Supporter(group.First().Name, group.Sum(entry => entry.Amount), group.Count()))
                .Where(supporter => supporter.Amount > 0)
                .OrderByDescending(supporter => supporter.Amount).Take(Math.Clamp(limit, 1, 100)).ToList();

        public IReadOnlyList<DonationEntry> Recent(int goalId, int limit) => Counted(goalId).Take(Math.Clamp(limit, 1, 100)).ToList();

        public static string Plain(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static string Cut(string text, int length) => text.Length > length ? text[..length] : text;

        public static decimal? ReadAmount(string? text)
        {
            var clean = new StringBuilder();
            foreach (var c in (text ?? string.Empty).Trim())
            {
                if (char.IsDigit(c))
                    clean.Append((char)('0' + (int)char.GetNumericValue(c)));
                else if (c is '.' or '٫')
                    clean.Append('.');
                else if (c is not (',' or '٬' or '،' or '_') && !char.IsWhiteSpace(c))
                    return null;
            }

            return decimal.TryParse(clean.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount > 0 && amount <= MaxAmount ? amount : null;
        }

        public static string CleanAmounts(string? text)
            => string.Join(',', (text ?? string.Empty).Split(new[] { ',', '،', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(ReadAmount).Where(amount => amount != null).Distinct().Take(8).Select(amount => amount!.Value.ToString("0.##", CultureInfo.InvariantCulture)));

        public string? Problem(DonationGoal goal)
        {
            if (goal.Title.Length == 0)
                return "title";
            if (!SlugRule.IsMatch(goal.Slug) || goal.Slug.Length > 120)
                return "slug";
            if (_goals.Any(other => other.Id != goal.Id && other.Slug == goal.Slug))
                return "slugTaken";
            return goal.Target < 0 || goal.MinAmount < 0 || goal.Target > MaxAmount * 100 || goal.MinAmount > MaxAmount ? "amount" : null;
        }

        public async Task<string?> SaveGoalAsync(DonationGoal goal)
        {
            goal.Title = Plain(goal.Title);
            goal.Slug = goal.Slug.Trim().ToLowerInvariant();
            goal.Summary = Plain(goal.Summary);
            goal.ImageUrl = goal.ImageUrl.Trim();
            goal.Amounts = CleanAmounts(goal.Amounts);
            await _gate.WaitAsync();
            try
            {
                if (Problem(goal) is { } problem)
                    return problem;
                if (_shop() is not { } shop)
                    return "shop";

                var product = goal.ProductId > 0 ? (await shop.ProductsAsync()).FirstOrDefault(item => item.Id == goal.ProductId) : null;
                product ??= new Product { Slug = "donate-" + goal.Slug, RequiresShipping = false, TrackStock = false };
                product.Name = Cut(_t.Get("donationgoals.product", new { title = goal.Title }), 200);
                product.ImageUrl = goal.ImageUrl;
                product.IsActive = false;
                if (await shop.SaveProductAsync(product) is not { } saved)
                    return "shop";
                goal.ProductId = saved.Id;
                await _db.SaveAsync(goal);
                await LoadAsync();
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DeleteGoalAsync(int id)
        {
            await _gate.WaitAsync();
            try
            {
                foreach (var entry in await _db.WhereAsync<DonationEntry>(entry => entry.GoalId == id))
                    await _db.DeleteAsync<DonationEntry>(entry.Id);
                await _db.DeleteAsync<DonationGoal>(id);
                await LoadAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> AddByHandAsync(int goalId, decimal amount, string name, string message)
        {
            if (_goals.All(goal => goal.Id != goalId) || amount <= 0 || amount > MaxAmount)
                return false;
            await _gate.WaitAsync();
            try
            {
                await _db.SaveAsync(new DonationEntry { GoalId = goalId, Amount = amount, Currency = Currency, Name = Cut(Plain(name), 80), Message = Cut(Plain(message), 300), CreatedAt = _clock() });
                await LoadAsync();
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task HideNameAsync(int entryId)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<DonationEntry>(entryId) is not { } entry)
                    return;
                entry.Name = string.Empty;
                entry.Message = string.Empty;
                await _db.SaveAsync(entry);
                await LoadAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> RemoveByHandAsync(int entryId)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<DonationEntry>(entryId) is not { OrderNumber.Length: 0 })
                    return false;
                await _db.DeleteAsync<DonationEntry>(entryId);
                await LoadAsync();
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task OrderChangedAsync(string number)
        {
            await _gate.WaitAsync();
            try
            {
                if (_shop() is not { } shop || await shop.FindOrderAsync(number) is not { } order)
                    return;
                var products = _goals.Where(goal => goal.ProductId > 0).ToDictionary(goal => goal.ProductId, goal => goal.Id);
                var given = (await shop.OrderItemsAsync(order.Id)).Where(item => products.ContainsKey(item.ProductId))
                    .GroupBy(item => products[item.ProductId]).ToDictionary(group => group.Key, group => group.Sum(item => item.LineTotal));
                var existing = await _db.WhereAsync<DonationEntry>(entry => entry.OrderNumber == number);
                if (given.Count == 0 && existing.Count == 0)
                    return;

                if (!ShopService.IsPaidFor(order))
                {
                    foreach (var entry in existing)
                        await _db.DeleteAsync<DonationEntry>(entry.Id);
                }
                else
                {
                    var fields = await shop.OrderFieldsAsync(number);
                    foreach (var (goalId, amount) in given.Where(pair => existing.All(entry => entry.GoalId != pair.Key)))
                        await _db.SaveAsync(new DonationEntry
                        {
                            GoalId = goalId,
                            OrderNumber = number,
                            Username = order.Username,
                            Name = Cut(Plain(fields.GetValueOrDefault(NameField) ?? string.Empty), 80),
                            Message = Cut(Plain(fields.GetValueOrDefault(MessageField) ?? string.Empty), 300),
                            Amount = amount,
                            Currency = order.Currency,
                            CreatedAt = order.PaidAt ?? _clock()
                        });
                }

                await LoadAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task ForgetAsync(string username)
        {
            await _gate.WaitAsync();
            try
            {
                foreach (var entry in await _db.WhereAsync<DonationEntry>(entry => entry.Username == username))
                {
                    entry.Username = string.Empty;
                    entry.Name = string.Empty;
                    entry.Message = string.Empty;
                    await _db.SaveAsync(entry);
                }

                await LoadAsync();
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
