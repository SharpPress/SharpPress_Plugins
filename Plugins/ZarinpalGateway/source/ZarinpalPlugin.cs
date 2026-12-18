using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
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

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ZarinpalSettings>("zarinpal.settings.title");
            var gateway = new ZarinpalPayments(context.Translations, () => context.Settings.Get<ZarinpalSettings>(), Http);
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            return Task.CompletedTask;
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

    public sealed class ZarinpalPayments : IPaymentGateway
    {
        public const string SandboxMerchantId = "00000000-0000-0000-0000-000000000000";

        private readonly ITranslator _t;
        private readonly Func<ZarinpalSettings> _settings;
        private readonly HttpClient _http;

        public ZarinpalPayments(ITranslator translations, Func<ZarinpalSettings> settings, HttpClient http)
        {
            _t = translations;
            _settings = settings;
            _http = http;
        }

        public string Id => "zarinpal";
        public string Name => _settings().Sandbox ? _t["zarinpal.nameSandbox"] : _t["zarinpal.name"];
        public string Description => _t["zarinpal.help"];

        private string Host => _settings().Sandbox ? "https://sandbox.zarinpal.com" : "https://payment.zarinpal.com";

        private string Merchant
        {
            get
            {
                var settings = _settings();
                var merchant = settings.MerchantId.Trim();
                return settings.Sandbox && !Guid.TryParse(merchant, out _) ? SandboxMerchantId : merchant;
            }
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

            var body = new Dictionary<string, object>
            {
                ["merchant_id"] = Merchant,
                ["amount"] = rials,
                ["currency"] = "IRR",
                ["description"] = _t.Get("zarinpal.orderDescription", new { order = request.OrderNumber }),
                ["callback_url"] = request.ReturnUrl,
                ["metadata"] = new Dictionary<string, string> { ["email"] = request.CustomerEmail, ["order_id"] = request.OrderNumber }
            };

            try
            {
                var (code, data, message) = await PostAsync("/pg/v4/payment/request.json", body, cancellationToken);
                if (code == 100 && data?.TryGetProperty("authority", out var authority) == true && authority.GetString() is { Length: > 0 } value)
                    return PaymentStart.Redirect($"{Host}/pg/StartPay/{Uri.EscapeDataString(value)}");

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
            if (!status.Equals("OK", StringComparison.OrdinalIgnoreCase))
                return new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t["zarinpal.cancelled"]);
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["zarinpal.currency"]);

            try
            {
                var (code, data, message) = await PostAsync("/pg/v4/payment/verify.json", new Dictionary<string, object>
                {
                    ["merchant_id"] = Merchant,
                    ["amount"] = rials,
                    ["authority"] = authority
                }, cancellationToken);

                if (code == 100 && data?.TryGetProperty("ref_id", out var refId) == true)
                    return PaymentResult.Paid(refId.ToString(), _t.Get("zarinpal.paid", new { reference = refId.ToString() }));
                if (code == 101)
                    return PaymentResult.Failed(_t["zarinpal.alreadyVerified"]);

                return PaymentResult.Failed(_t.Get("zarinpal.refused", new { code, message }));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("zarinpal.unreachable", new { error = ex.Message }));
            }
        }

        private async Task<(int? Code, JsonElement? Data, string Message)> PostAsync(string path, Dictionary<string, object> body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Host + path) { Content = JsonContent.Create(body) };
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
