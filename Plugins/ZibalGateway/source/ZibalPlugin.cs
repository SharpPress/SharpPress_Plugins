using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.0.0")]

namespace ZibalGateway
{
    public class ZibalPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "Zibal Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ZibalPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "zibal.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ZibalSettings>("zibal.settings.title");
            var gateway = new ZibalPayments(context.Translations, () => context.Settings.Get<ZibalSettings>(), Http);
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public class ZibalSettings
    {
        [Display(Name = "zibal.settings.merchant", Description = "zibal.settings.merchantHelp", GroupName = "zibal.settings.groups.account")]
        public string Merchant { get; set; } = string.Empty;

        [Display(Name = "zibal.settings.sandbox", Description = "zibal.settings.sandboxHelp", GroupName = "zibal.settings.groups.testing")]
        public bool Sandbox { get; set; }
    }

    public sealed class ZibalPayments : IPaymentGateway
    {
        public const string Host = "https://gateway.zibal.ir";
        public const string SandboxMerchant = "zibal";
        public const long MinimumRials = 1000;

        private readonly ITranslator _t;
        private readonly Func<ZibalSettings> _settings;
        private readonly HttpClient _http;

        public ZibalPayments(ITranslator translations, Func<ZibalSettings> settings, HttpClient http)
        {
            _t = translations;
            _settings = settings;
            _http = http;
        }

        public string Id => "zibal";
        public string Name => _settings().Sandbox ? _t["zibal.nameSandbox"] : _t["zibal.name"];
        public string Description => _t["zibal.help"];

        private string Merchant => _settings().Sandbox ? SandboxMerchant : _settings().Merchant.Trim();

        public static long? Rials(decimal amount, string currency) => currency.ToUpperInvariant() switch
        {
            "IRR" => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero),
            "IRT" => (long)Math.Round(amount * 10, 0, MidpointRounding.AwayFromZero),
            _ => null
        };

        public bool IsAvailable(PaymentRequest request)
            => Rials(request.Amount, request.Currency) is >= MinimumRials && (_settings().Sandbox || _settings().Merchant.Trim().Length > 0);

        public async Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            if (Rials(request.Amount, request.Currency) is not { } rials)
                return PaymentStart.Done(PaymentResult.Failed(_t["zibal.currency"]));

            try
            {
                var answer = await PostAsync("/v1/request", new Dictionary<string, object>
                {
                    ["merchant"] = Merchant,
                    ["amount"] = rials,
                    ["callbackUrl"] = request.ReturnUrl,
                    ["description"] = _t.Get("zibal.orderDescription", new { order = request.OrderNumber }),
                    ["orderId"] = request.OrderNumber
                }, cancellationToken);

                if (Int(answer, "result") == 100 && Long(answer, "trackId") is { } trackId)
                    return PaymentStart.Redirect($"{Host}/start/{trackId.ToString(CultureInfo.InvariantCulture)}");

                return PaymentStart.Done(PaymentResult.Failed(_t.Get("zibal.refused", new { code = Int(answer, "result"), message = Text(answer, "message") })));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentStart.Done(PaymentResult.Failed(_t.Get("zibal.unreachable", new { error = ex.Message })));
            }
        }

        public async Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
        {
            if (!long.TryParse(callback.Values.GetValueOrDefault("trackId"), NumberStyles.None, CultureInfo.InvariantCulture, out var trackId))
                return PaymentResult.Failed(_t["zibal.missing"]);
            if (callback.Values.GetValueOrDefault("success") != "1")
                return new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t.Get("zibal.notPaid", new { status = callback.Values.GetValueOrDefault("status") ?? string.Empty }));
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["zibal.currency"]);

            try
            {
                var answer = await PostAsync("/v1/verify", new Dictionary<string, object> { ["merchant"] = Merchant, ["trackId"] = trackId }, cancellationToken);
                var result = Int(answer, "result");
                if (result == 201)
                    return PaymentResult.Failed(_t["zibal.alreadyVerified"]);
                if (result != 100)
                    return PaymentResult.Failed(_t.Get("zibal.refused", new { code = result, message = Text(answer, "message") }));
                if (Long(answer, "amount") != rials || Text(answer, "orderId") != callback.OrderNumber)
                    return PaymentResult.Failed(_t["zibal.mismatch"]);

                var reference = Long(answer, "refNumber")?.ToString(CultureInfo.InvariantCulture) ?? trackId.ToString(CultureInfo.InvariantCulture);
                return PaymentResult.Paid(reference, _t.Get("zibal.paid", new { reference }));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("zibal.unreachable", new { error = ex.Message }));
            }
        }

        private async Task<JsonElement> PostAsync(string path, Dictionary<string, object> body, CancellationToken cancellationToken)
        {
            using var response = await _http.PostAsJsonAsync(Host + path, body, cancellationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement.Clone();
        }

        private static int? Int(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

        private static long? Long(JsonElement root, string name)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
                return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
                return number;
            return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }

        private static string Text(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : string.Empty;
    }
}
