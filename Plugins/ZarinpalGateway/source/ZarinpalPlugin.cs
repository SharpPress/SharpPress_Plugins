using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using DigiShop;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.0.0")]

namespace ZarinpalGateway
{
    public class ZarinpalPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "Zarinpal Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ZarinpalPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "zarinpal.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ZarinpalSettings>("zarinpal.settings.title");
            await context.Database.CreateTableAsync<ZarinpalPending>();
            await context.Database.CreateIndexAsync<ZarinpalPending>(nameof(ZarinpalPending.OrderNumber));
            var gateway = new ZarinpalPayments(context.Translations, () => context.Settings.Get<ZarinpalSettings>(), Http,
                new DatabasePendingStore(context.Database), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow, message => context.Logger.Log(message));
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            context.Scheduler.Every("zarinpal:settle-pending", ZarinpalPayments.SettleEvery, gateway.SettleAsync);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public class ZarinpalSettings
    {
        [Display(Name = "zarinpal.settings.merchantId", Description = "zarinpal.settings.merchantIdHelp", GroupName = "zarinpal.settings.groups.account")]
        public string MerchantId { get; set; } = string.Empty;

        [Display(Name = "zarinpal.settings.sandbox", Description = "zarinpal.settings.sandboxHelp", GroupName = "zarinpal.settings.groups.testing")]
        public bool Sandbox { get; set; }
    }

    public class ZarinpalPending : FeatherData
    {
        [StringLength(32)]
        public string OrderNumber { get; set; } = string.Empty;

        [StringLength(100)]
        public string Authority { get; set; } = string.Empty;

        public long Rials { get; set; }

        public bool Sandbox { get; set; }

        public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    }

    public interface IPendingStore
    {
        Task AddAsync(ZarinpalPending pending);
        Task<ZarinpalPending?> FindAsync(string orderNumber);
        Task<IReadOnlyList<ZarinpalPending>> AllAsync();
        Task RemoveAsync(ZarinpalPending pending);
    }

    public sealed class DatabasePendingStore : IPendingStore
    {
        private readonly IPluginDatabase _db;

        public DatabasePendingStore(IPluginDatabase db) => _db = db;

        public async Task AddAsync(ZarinpalPending pending)
        {
            foreach (var old in await _db.WhereAsync<ZarinpalPending>(item => item.OrderNumber == pending.OrderNumber))
                await _db.DeleteAsync<ZarinpalPending>(old.Id);
            await _db.SaveAsync(pending);
        }

        public Task<ZarinpalPending?> FindAsync(string orderNumber) => _db.FindAsync<ZarinpalPending>(item => item.OrderNumber == orderNumber);
        public async Task<IReadOnlyList<ZarinpalPending>> AllAsync() => await _db.GetAllAsync<ZarinpalPending>();
        public Task RemoveAsync(ZarinpalPending pending) => _db.DeleteAsync<ZarinpalPending>(pending.Id);
    }

    public sealed class ZarinpalPayments : IPaymentGateway
    {
        public const string SandboxMerchantId = "00000000-0000-0000-0000-000000000000";
        public static readonly TimeSpan SettleEvery = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan SettleAfter = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(2);

        private readonly ITranslator _t;
        private readonly Func<ZarinpalSettings> _settings;
        private readonly HttpClient _http;
        private readonly IPendingStore _pending;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly Action<string> _log;

        public ZarinpalPayments(ITranslator translations, Func<ZarinpalSettings> settings, HttpClient http, IPendingStore pending, Func<IShop?> shop, Func<DateTime> clock, Action<string> log)
        {
            _t = translations;
            _settings = settings;
            _http = http;
            _pending = pending;
            _shop = shop;
            _clock = clock;
            _log = log;
        }

        public string Id => "zarinpal";
        public string Name => _settings().Sandbox ? _t["zarinpal.nameSandbox"] : _t["zarinpal.name"];
        public string Description => _t["zarinpal.help"];

        private static string Host(bool sandbox) => sandbox ? "https://sandbox.zarinpal.com" : "https://payment.zarinpal.com";

        private string Merchant(bool sandbox)
        {
            var merchant = _settings().MerchantId.Trim();
            return sandbox && !Guid.TryParse(merchant, out _) ? SandboxMerchantId : merchant;
        }

        public static long? Rials(decimal amount, string currency) => currency.ToUpperInvariant() switch
        {
            "IRR" => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero),
            "IRT" => (long)Math.Round(amount * 10, 0, MidpointRounding.AwayFromZero),
            _ => null
        };

        public bool IsAvailable(PaymentRequest request) => Rials(request.Amount, request.Currency) != null && (_settings().Sandbox || Guid.TryParse(_settings().MerchantId.Trim(), out _));

        public async Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            if (Rials(request.Amount, request.Currency) is not { } rials)
                return PaymentStart.Done(PaymentResult.Failed(_t["zarinpal.currency"]));

            var sandbox = _settings().Sandbox;
            var body = new Dictionary<string, object>
            {
                ["merchant_id"] = Merchant(sandbox),
                ["amount"] = rials,
                ["currency"] = "IRR",
                ["description"] = _t.Get("zarinpal.orderDescription", new { order = request.OrderNumber }),
                ["callback_url"] = request.ReturnUrl,
                ["metadata"] = new Dictionary<string, string> { ["email"] = request.CustomerEmail, ["order_id"] = request.OrderNumber }
            };

            try
            {
                var (code, data, message) = await PostAsync(sandbox, "/pg/v4/payment/request.json", body, cancellationToken);
                if (code == 100 && data?.TryGetProperty("authority", out var authority) == true && authority.GetString() is { Length: > 0 } value)
                {
                    await _pending.AddAsync(new ZarinpalPending { OrderNumber = request.OrderNumber, Authority = value, Rials = rials, Sandbox = sandbox, StartedAt = _clock() });
                    return PaymentStart.Redirect($"{Host(sandbox)}/pg/StartPay/{Uri.EscapeDataString(value)}");
                }

                return PaymentStart.Done(PaymentResult.Failed(_t.Get("zarinpal.refused", new { code, message })));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentStart.Done(PaymentResult.Failed(_t.Get("zarinpal.unreachable", new { error = ex.Message })));
            }
        }

        public async Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
        {
            var authority = callback.Values.GetValueOrDefault("Authority") ?? string.Empty;
            var status = callback.Values.GetValueOrDefault("Status") ?? string.Empty;
            if (authority.Length == 0)
                return PaymentResult.Failed(_t["zarinpal.missing"]);

            var pending = await _pending.FindAsync(callback.OrderNumber);
            if (pending != null && pending.Authority != authority)
                return PaymentResult.Failed(_t["zarinpal.wrongAuthority"]);

            if (!status.Equals("OK", StringComparison.OrdinalIgnoreCase))
                return await FinishAsync(pending, new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t["zarinpal.cancelled"]));
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["zarinpal.currency"]);

            var result = await VerifyAsync(pending?.Sandbox ?? _settings().Sandbox, authority, rials, pending != null, cancellationToken);
            return await FinishAsync(pending, result);
        }

        private async Task<PaymentResult> FinishAsync(ZarinpalPending? pending, PaymentResult result)
        {
            if (pending != null && result.Status != PaymentStatus.Pending)
                await _pending.RemoveAsync(pending);
            return result;
        }

        private async Task<PaymentResult> VerifyAsync(bool sandbox, string authority, long rials, bool bound, CancellationToken cancellationToken)
        {
            try
            {
                var (code, data, message) = await PostAsync(sandbox, "/pg/v4/payment/verify.json", new Dictionary<string, object>
                {
                    ["merchant_id"] = Merchant(sandbox),
                    ["amount"] = rials,
                    ["authority"] = authority
                }, cancellationToken);

                var reference = data?.TryGetProperty("ref_id", out var refId) == true ? refId.ToString() : authority;
                if (code == 100 || (code == 101 && bound))
                    return PaymentResult.Paid(reference, _t.Get("zarinpal.paid", new { reference }));
                if (code == 101)
                    return PaymentResult.Failed(_t["zarinpal.alreadyVerified"]);
                if (code == -51)
                    return new PaymentResult(PaymentStatus.Failed, string.Empty, _t["zarinpal.notPaid"]);

                return PaymentResult.Failed(_t.Get("zarinpal.refused", new { code, message }));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("zarinpal.unreachable", new { error = ex.Message }));
            }
        }

        public async Task SettleAsync(CancellationToken cancellationToken)
        {
            if (_shop() is not { } shop)
                return;

            foreach (var pending in await _pending.AllAsync())
            {
                var age = _clock() - pending.StartedAt;
                if (age < SettleAfter)
                    continue;

                var order = await shop.FindOrderAsync(pending.OrderNumber);
                if (order == null || order.Status != OrderStatus.Pending)
                {
                    await _pending.RemoveAsync(pending);
                    continue;
                }

                var result = await VerifyAsync(pending.Sandbox, pending.Authority, pending.Rials, true, cancellationToken);
                if (result.Status == PaymentStatus.Paid)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, result);
                    await _pending.RemoveAsync(pending);
                    _log($"Zarinpal: order {pending.OrderNumber} was settled as paid, reference {result.TransactionId}.");
                }
                else if (result.Status == PaymentStatus.Failed && age >= GiveUpAfter)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, PaymentResult.Failed(_t["zarinpal.expired"]));
                    await _pending.RemoveAsync(pending);
                    _log($"Zarinpal: order {pending.OrderNumber} was never paid and was marked failed.");
                }
            }
        }

        private async Task<(int? Code, JsonElement? Data, string Message)> PostAsync(bool sandbox, string path, Dictionary<string, object> body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Host(sandbox) + path) { Content = JsonContent.Create(body) };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(request, cancellationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;

            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("code", out var code) && code.TryGetInt32(out var value))
                return (value, data.Clone(), data.TryGetProperty("message", out var text) ? text.ToString() : string.Empty);

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                int? errorCode = errors.TryGetProperty("code", out var c) && c.TryGetInt32(out var number) ? number : null;
                return (errorCode, null, errors.TryGetProperty("message", out var m) ? m.ToString() : string.Empty);
            }

            return (null, null, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
        }
    }
}
