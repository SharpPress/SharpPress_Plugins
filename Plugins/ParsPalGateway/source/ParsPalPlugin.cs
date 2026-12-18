using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.0.0")]

namespace ParsPalGateway
{
    public class ParsPalPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "ParsPal Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ParsPalPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "parspal.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ParsPalSettings>("parspal.settings.title");
            var gateway = new ParsPalPayments(context.Translations, () => context.Settings.Get<ParsPalSettings>(), Http);
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public class ParsPalSettings
    {
        [Display(Name = "parspal.settings.apiKey", Description = "parspal.settings.apiKeyHelp", GroupName = "parspal.settings.groups.account")]
        [DataType(DataType.Password)]
        public string ApiKey { get; set; } = string.Empty;

        [Display(Name = "parspal.settings.sandbox", Description = "parspal.settings.sandboxHelp", GroupName = "parspal.settings.groups.testing")]
        public bool Sandbox { get; set; }
    }

    public sealed class ParsPalPayments : IPaymentGateway
    {
        public const string LiveHost = "https://api.parspal.com/v1";
        public const string SandboxHost = "https://sandbox.api.parspal.com/v1";
        public const string SandboxApiKey = "00000000aaaabbbbcccc000000000000";
        public const long MinimumRials = 100000;

        private readonly ITranslator _t;
        private readonly Func<ParsPalSettings> _settings;
        private readonly HttpClient _http;

        public ParsPalPayments(ITranslator translations, Func<ParsPalSettings> settings, HttpClient http)
        {
            _t = translations;
            _settings = settings;
            _http = http;
        }

        public string Id => "parspal";
        public string Name => _settings().Sandbox ? _t["parspal.nameSandbox"] : _t["parspal.name"];
        public string Description => _t["parspal.help"];

        private string Host => _settings().Sandbox ? SandboxHost : LiveHost;
        private string ApiKey => _settings().Sandbox ? SandboxApiKey : _settings().ApiKey.Trim();

        public static long? Rials(decimal amount, string currency) => currency.ToUpperInvariant() switch
        {
            "IRR" => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero),
            "IRT" => (long)Math.Round(amount * 10, 0, MidpointRounding.AwayFromZero),
            _ => null
        };

        public bool IsAvailable(PaymentRequest request) => Rials(request.Amount, request.Currency) is >= MinimumRials &&(_settings().Sandbox || _settings().ApiKey.Trim().Length > 0);

        public async Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            if (Rials(request.Amount, request.Currency) is not { } rials)
                return PaymentStart.Done(PaymentResult.Failed(_t["parspal.currency"]));

            try
            {
                var answer = await PostAsync("/payment/request", new Dictionary<string, object?>
                {
                    ["amount"] = rials,
                    ["return_url"] = request.ReturnUrl,
                    ["currency"] = "IRR",
                    ["order_id"] = request.OrderNumber,
                    ["description"] = _t.Get("parspal.orderDescription", new { order = request.OrderNumber }),
                    ["payer"] = new Dictionary<string, string?>
                    {
                        ["name"] = string.IsNullOrWhiteSpace(request.CustomerName) ? null : request.CustomerName,
                        ["email"] = string.IsNullOrWhiteSpace(request.CustomerEmail) ? null : request.CustomerEmail
                    }
                }, cancellationToken);

                if (Text(answer, "status") == "ACCEPTED" && Text(answer, "link") is { Length: > 0 } link && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                    return PaymentStart.Redirect(link);

                return PaymentStart.Done(PaymentResult.Failed(Refused(answer)));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentStart.Done(PaymentResult.Failed(_t.Get("parspal.unreachable", new { error = ex.Message })));
            }
        }

        public async Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
        {
            var status = callback.Values.GetValueOrDefault("status") ?? string.Empty;
            var receipt = callback.Values.GetValueOrDefault("receipt_number") ?? string.Empty;
            if (status != "100")
                return new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t.Get("parspal.notPaid", new { status }));
            if (receipt.Length == 0)
                return PaymentResult.Failed(_t["parspal.missing"]);
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["parspal.currency"]);

            try
            {
                var answer = await PostAsync("/payment/verify", new Dictionary<string, object?>
                {
                    ["amount"] = rials,
                    ["receipt_number"] = receipt,
                    ["currency"] = "IRR"
                }, cancellationToken);

                return Text(answer, "status") switch
                {
                    "SUCCESSFUL" => PaymentResult.Paid(receipt, _t.Get("parspal.paid", new { reference = receipt })),
                    "VERIFIED" => PaymentResult.Failed(_t["parspal.alreadyVerified"]),
                    "AMOUNT_NOT_MATCH" => PaymentResult.Failed(_t["parspal.mismatch"]),
                    _ => PaymentResult.Failed(Refused(answer))
                };
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("parspal.unreachable", new { error = ex.Message }));
            }
        }

        private string Refused(JsonElement answer)
        {
            var code = Text(answer, "error_type");
            return _t.Get("parspal.refused", new { code = code.Length > 0 ? code : Text(answer, "status"), message = Text(answer, "message") });
        }

        private async Task<JsonElement> PostAsync(string path, Dictionary<string, object?> body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Host + path) { Content = JsonContent.Create(body) };
            request.Headers.Add("ApiKey", ApiKey);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(request, cancellationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement.Clone();
        }

        private static string Text(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : string.Empty;
    }
}
