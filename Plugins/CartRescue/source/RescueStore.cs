using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace CartRescue
{
    public class CartRescueSettings
    {
        [Display(Name = "cartrescue.settings.delay", Description = "cartrescue.settings.delayHelp")]
        [Range(1, 72)]
        public int DelayHours { get; set; } = 4;

        [Display(Name = "cartrescue.settings.ask", Description = "cartrescue.settings.askHelp")]
        public bool AskFirst { get; set; } = true;

        [Display(Name = "cartrescue.settings.coupon", Description = "cartrescue.settings.couponHelp")]
        [StringLength(50)]
        public string CouponCode { get; set; } = string.Empty;
    }

    public class RescueCart : FeatherData
    {
        [StringLength(64)] public string CartToken { get; set; } = string.Empty;
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        [StringLength(64)] public string Key { get; set; } = string.Empty;
        [StringLength(300)] public string Site { get; set; } = string.Empty;
        public DateTime SavedAt { get; set; } = DateTime.UtcNow;
        public DateTime? SentAt { get; set; }
        public DateTime? OpenedAt { get; set; }
        public int Attempts { get; set; }
        public decimal CartValue { get; set; }
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public decimal PaidTotal { get; set; }
        [StringLength(3)] public string Currency { get; set; } = string.Empty;
    }

    public class RescueOptOut : FeatherData
    {
        [StringLength(64)] public string EmailHash { get; set; } = string.Empty;
    }

    public sealed record RescueNumbers(int Waiting, int Sent, int Opened, int Recovered, decimal Revenue);

    public sealed class RescueStore
    {
        public const int MaxAttempts = 5;
        public const int BatchSize = 100;
        public const int QuietDays = 14;
        public const int GiveUpDays = 7;
        public const int KeepDays = 90;

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public RescueStore(IPluginDatabase db, ITranslator translations, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _clock = clock;
        }

        public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

        public static bool IsEmail(string email)
        {
            if (email.Length is 0 or > 200 || email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ',' or ';' or '<' or '>'))
                return false;
            var at = email.IndexOf('@');
            return at > 0 && at == email.LastIndexOf('@') && email[(at + 1)..] is var domain && domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
        }

        public static string Hash(string email) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(email)))).ToLowerInvariant();

        public async Task<bool> IsOptedOutAsync(string email)
        {
            var hash = Hash(email);
            return await _db.FindAsync<RescueOptOut>(row => row.EmailHash == hash) != null;
        }

        public async Task<bool> SaveAsync(string? rawEmail, CartSnapshot? cart, string site)
        {
            var email = Normalize(rawEmail);
            if (cart == null || cart.Items.Count == 0 || !IsEmail(email) || await IsOptedOutAsync(email))
                return false;

            await _gate.WaitAsync();
            try
            {
                var now = _clock();
                var known = await _db.WhereAsync<RescueCart>(row => row.Email == email || row.CartToken == cart.Token);
                if (known.Any(row => row.Email == email && row.SentAt is { } sent && now - sent < TimeSpan.FromDays(QuietDays)))
                    return false;

                var waiting = known.Where(row => row.SentAt == null).ToList();
                var saved = waiting.FirstOrDefault(row => row.CartToken == cart.Token) ?? waiting.FirstOrDefault() ?? new RescueCart { Key = NewKey() };
                saved.CartToken = cart.Token;
                saved.Email = email;
                saved.Site = site;
                saved.SavedAt = now;
                saved.CartValue = cart.Subtotal;
                saved.Attempts = 0;
                await _db.SaveAsync(saved);
                foreach (var extra in waiting.Where(row => row.Id != saved.Id))
                    await _db.DeleteAsync<RescueCart>(extra.Id);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

        public async Task ForgetCartAsync(string cartToken)
        {
            if (cartToken.Length == 0)
                return;
            foreach (var row in (await _db.WhereAsync<RescueCart>(row => row.CartToken == cartToken)).Where(row => row.SentAt == null))
                await _db.DeleteAsync<RescueCart>(row.Id);
        }

        public async Task<int> SendAsync(Func<string, Task<CartSnapshot?>> find, Func<decimal, string> money, CartRescueSettings settings, Func<string, string, string, Task> send, Action<string> warn, CancellationToken token)
        {
            var delay = TimeSpan.FromHours(Math.Clamp(settings.DelayHours, 1, 72));
            var sent = 0;
            var rows = (await _db.GetAllAsync<RescueCart>()).Where(row => row.SentAt == null && row.Attempts < MaxAttempts && _clock() - row.SavedAt >= delay).OrderBy(row => row.SavedAt).Take(BatchSize).ToList();
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var cart = await find(row.CartToken);
                if (cart == null || cart.Items.Count == 0 || _clock() - row.SavedAt > TimeSpan.FromDays(GiveUpDays) || await IsOptedOutAsync(row.Email))
                {
                    await _db.DeleteAsync<RescueCart>(row.Id);
                    continue;
                }
                if (_clock() - cart.UpdatedAt < delay)
                    continue;

                try
                {
                    await send(row.Email, _t["cartrescue.mail.subject"], Body(row, cart, money, settings.CouponCode));
                    row.SentAt = _clock();
                    row.CartValue = cart.Subtotal;
                    sent++;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    row.Attempts++;
                    warn(ex.Message);
                }

                await _db.SaveAsync(row);
            }

            return sent;
        }

        public string Body(RescueCart row, CartSnapshot cart, Func<decimal, string> money, string coupon)
        {
            static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);
            var end = _t.IsRightToLeft ? "left" : "right";
            var html = new StringBuilder($"<div dir=\"{(_t.IsRightToLeft ? "rtl" : "ltr")}\" style=\"font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;\">");
            html.Append($"<p>{E(_t["cartrescue.mail.body"])}</p><table role=\"presentation\" width=\"100%\" cellpadding=\"8\" cellspacing=\"0\" style=\"border-collapse:collapse;\">");
            foreach (var item in cart.Items.Take(20))
                html.Append($"<tr><td style=\"border-bottom:1px solid #dddddd;\"><a href=\"{E(row.Site + item.Url)}\" style=\"color:#222222;\">{E(item.Name)}</a> × {E(_t.Number(item.Quantity))}</td><td style=\"border-bottom:1px solid #dddddd;text-align:{end};\">{E(money(item.Total))}</td></tr>");
            html.Append($"<tr><td><strong>{E(_t["cartrescue.mail.total"])}</strong></td><td style=\"text-align:{end};\"><strong>{E(money(cart.Subtotal))}</strong></td></tr></table>");
            if (!string.IsNullOrWhiteSpace(coupon))
                html.Append($"<p>{E(_t.Get("cartrescue.mail.coupon", new { code = coupon.Trim() }))}</p>");
            html.Append($"<p><a href=\"{E(row.Site + RescuePages.Url + "/" + row.Key)}\" style=\"display:inline-block;padding:10px 20px;background:#2f5f98;color:#ffffff;text-decoration:none;border-radius:6px;\">{E(_t["cartrescue.mail.button"])}</a></p>");
            html.Append($"<p style=\"color:#666666;font-size:13px;\">{E(_t["cartrescue.mail.once"])} <a href=\"{E(row.Site + RescuePages.Url + "/" + row.Key + "/stop")}\" style=\"color:#666666;\">{E(_t["cartrescue.mail.stop"])}</a></p></div>");
            return html.ToString();
        }

        public async Task<RescueCart?> FindAsync(string key)
            => key.Length != 48 ? null : await _db.FindAsync<RescueCart>(row => row.Key == key);

        public async Task OpenedAsync(RescueCart row)
        {
            if (row.OpenedAt != null)
                return;
            row.OpenedAt = _clock();
            await _db.SaveAsync(row);
        }

        public async Task StopAsync(RescueCart row)
        {
            if (!await IsOptedOutAsync(row.Email))
                await _db.SaveAsync(new RescueOptOut { EmailHash = Hash(row.Email) });
            var email = row.Email;
            foreach (var other in await _db.WhereAsync<RescueCart>(other => other.Email == email))
                await _db.DeleteAsync<RescueCart>(other.Id);
        }

        public async Task OrderedAsync(string orderEmail, string orderNumber)
        {
            var email = Normalize(orderEmail);
            if (email.Length == 0)
                return;
            foreach (var row in await _db.WhereAsync<RescueCart>(row => row.Email == email))
            {
                if (row.SentAt == null)
                {
                    await _db.DeleteAsync<RescueCart>(row.Id);
                }
                else if (row.OrderNumber.Length == 0 && row.OpenedAt != null && _clock() - row.OpenedAt < TimeSpan.FromDays(QuietDays))
                {
                    row.OrderNumber = orderNumber;
                    await _db.SaveAsync(row);
                }
            }
        }

        public async Task PaidAsync(string orderNumber, decimal total, string currency)
        {
            foreach (var row in await _db.WhereAsync<RescueCart>(row => row.OrderNumber == orderNumber))
            {
                row.PaidTotal = total;
                row.Currency = currency;
                await _db.SaveAsync(row);
            }
        }

        public async Task<RescueNumbers> NumbersAsync(string currency)
        {
            var rows = await _db.GetAllAsync<RescueCart>();
            var sent = rows.Where(row => row.SentAt != null).ToList();
            var paid = sent.Where(row => row.PaidTotal > 0).ToList();
            return new RescueNumbers(rows.Count - sent.Count, sent.Count, sent.Count(row => row.OpenedAt != null), paid.Count, paid.Where(row => row.Currency.Equals(currency, StringComparison.OrdinalIgnoreCase)).Sum(row => row.PaidTotal));
        }

        public async Task CleanAsync()
        {
            var sentBefore = _clock().AddDays(-KeepDays);
            var savedBefore = _clock().AddDays(-GiveUpDays);
            foreach (var row in (await _db.GetAllAsync<RescueCart>()).Where(row => row.SentAt < sentBefore || (row.SentAt == null && row.SavedAt < savedBefore)))
                await _db.DeleteAsync<RescueCart>(row.Id);
        }
    }
}
