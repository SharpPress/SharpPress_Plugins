using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace BackInStock
{
    public class StockAlert : FeatherData
    {
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public int VariantId { get; set; }
        [StringLength(64)] public string Token { get; set; } = string.Empty;
        [StringLength(300)] public string Site { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? SentAt { get; set; }
        public int Attempts { get; set; }
    }

    public enum AlertOutcome
    {
        Saved,
        BadEmail,
        NoProduct,
        AlreadyInStock,
        TooMany
    }

    public sealed class StockAlerts
    {
        public const int MaxPerEmail = 50;
        public const int MaxAttempts = 5;
        public const int BatchSize = 100;
        public const int KeepSentDays = 30;
        public const int KeepWaitingDays = 365;

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public StockAlerts(IPluginDatabase db, ITranslator translations, Func<DateTime> clock)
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

        public static bool Available(ProductInfo product, int variantId)
        {
            if (variantId == 0 || !product.Product.TrackStock)
                return product.InStock && (variantId == 0 || product.Variants.Any(variant => variant.Id == variantId));
            if (product.Variants.FirstOrDefault(variant => variant.Id == variantId) is not { } found)
                return false;
            return found.Stock > 0 || (product.InStock && product.Stock <= 0);
        }

        public static IReadOnlyList<(int Id, string Name)> Missing(ProductInfo product)
        {
            if (product.Variants.Count == 0)
                return product.InStock ? Array.Empty<(int, string)>() : new[] { (0, string.Empty) };
            return product.Variants.Where(variant => !Available(product, variant.Id)).Select(variant => (variant.Id, variant.Name)).ToList();
        }

        public async Task<AlertOutcome> RequestAsync(string? rawEmail, ProductInfo? product, int variantId, string site)
        {
            var email = Normalize(rawEmail);
            if (!IsEmail(email))
                return AlertOutcome.BadEmail;
            if (product == null || (variantId != 0 && product.Variants.All(variant => variant.Id != variantId)) || (variantId == 0 && product.Variants.Count > 0))
                return AlertOutcome.NoProduct;
            if (Available(product, variantId))
                return AlertOutcome.AlreadyInStock;

            await _gate.WaitAsync();
            try
            {
                var waiting = (await _db.WhereAsync<StockAlert>(alert => alert.Email == email)).Where(alert => alert.SentAt == null).ToList();
                if (waiting.FirstOrDefault(alert => alert.ProductId == product.Id && alert.VariantId == variantId) is { } existing)
                {
                    existing.Attempts = 0;
                    existing.Site = site;
                    await _db.SaveAsync(existing);
                    return AlertOutcome.Saved;
                }
                if (waiting.Count >= MaxPerEmail)
                    return AlertOutcome.TooMany;

                await _db.SaveAsync(new StockAlert
                {
                    Email = email,
                    ProductId = product.Id,
                    VariantId = variantId,
                    Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(),
                    Site = site,
                    CreatedAt = _clock()
                });
                return AlertOutcome.Saved;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<int> SendAsync(Func<IReadOnlyCollection<int>, Task<IReadOnlyList<ProductInfo>>> products, Func<string, string, string, Task> send, Action<string> warn, CancellationToken token)
        {
            var waiting = (await _db.GetAllAsync<StockAlert>()).Where(alert => alert.SentAt == null && alert.Attempts < MaxAttempts).OrderBy(alert => alert.CreatedAt).ToList();
            if (waiting.Count == 0)
                return 0;

            var found = (await products(waiting.Select(alert => alert.ProductId).Distinct().ToList())).ToDictionary(product => product.Id);
            var sent = 0;
            foreach (var alert in waiting.Where(alert => found.TryGetValue(alert.ProductId, out var product) && Available(product, alert.VariantId)).Take(BatchSize))
            {
                token.ThrowIfCancellationRequested();
                var product = found[alert.ProductId];
                try
                {
                    await send(alert.Email, _t.Get("backinstock.mail.subject", new { product = NameOf(product, alert.VariantId) }), Body(product, alert));
                    alert.SentAt = _clock();
                    sent++;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    alert.Attempts++;
                    warn(ex.Message);
                }

                await _db.SaveAsync(alert);
            }

            return sent;
        }

        public static string NameOf(ProductInfo product, int variantId)
            => product.Variants.FirstOrDefault(variant => variant.Id == variantId) is { } variant ? $"{product.Name} ({variant.Name})" : product.Name;

        public string Body(ProductInfo product, StockAlert alert)
        {
            static string E(string value) => HtmlEncoder.Default.Encode(value);
            var name = NameOf(product, alert.VariantId);
            var direction = _t.IsRightToLeft ? "rtl" : "ltr";
            return $"""
                <div dir="{direction}" style="font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;">
                <p>{E(_t.Get("backinstock.mail.body", new { product = name }))}</p>
                <p><strong>{E(name)}</strong><br />{E(product.Price)}</p>
                <p><a href="{E(alert.Site + product.Url)}" style="display:inline-block;padding:10px 20px;background:#2f5f98;color:#ffffff;text-decoration:none;border-radius:6px;">{E(_t["backinstock.mail.button"])}</a></p>
                <p style="color:#666666;font-size:13px;">{E(_t["backinstock.mail.once"])} <a href="{E(alert.Site + AlertForm.Url + "/stop/" + alert.Token)}" style="color:#666666;">{E(_t["backinstock.mail.delete"])}</a></p>
                </div>
                """;
        }

        public async Task<StockAlert?> FindAsync(string token)
            => token.Length != 48 ? null : await _db.FindAsync<StockAlert>(alert => alert.Token == token);

        public async Task CleanAsync()
        {
            var sentBefore = _clock().AddDays(-KeepSentDays);
            var askedBefore = _clock().AddDays(-KeepWaitingDays);
            foreach (var alert in (await _db.GetAllAsync<StockAlert>()).Where(alert => alert.SentAt < sentBefore || (alert.SentAt == null && alert.CreatedAt < askedBefore)))
                await _db.DeleteAsync<StockAlert>(alert.Id);
        }
    }

    public sealed class RequestLimit
    {
        private readonly int _count;
        private readonly TimeSpan _window;
        private readonly Func<DateTime> _clock;
        private readonly Dictionary<string, Queue<DateTime>> _seen = new();

        public RequestLimit(int count, TimeSpan window, Func<DateTime> clock)
        {
            _count = count;
            _window = window;
            _clock = clock;
        }

        public bool Allow(string visitor)
        {
            var now = _clock();
            lock (_seen)
            {
                if (_seen.Count > 5000)
                {
                    foreach (var old in _seen.Where(pair => pair.Value.All(time => now - time >= _window)).Select(pair => pair.Key).ToList())
                        _seen.Remove(old);
                }

                if (!_seen.TryGetValue(visitor, out var times))
                    _seen[visitor] = times = new Queue<DateTime>();
                while (times.Count > 0 && now - times.Peek() >= _window)
                    times.Dequeue();
                if (times.Count >= _count)
                    return false;
                times.Enqueue(now);
                return true;
            }
        }
    }
}
