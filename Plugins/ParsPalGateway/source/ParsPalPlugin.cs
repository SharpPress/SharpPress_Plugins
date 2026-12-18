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

namespace ParsPalGateway
{
    public class ParsPalPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "ParsPal Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ParsPalPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "parspal.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ParsPalSettings>("parspal.settings.title");
            await context.Database.CreateTableAsync<ParsPalPending>();
            await context.Database.CreateIndexAsync<ParsPalPending>(nameof(ParsPalPending.OrderNumber));
            var gateway = new ParsPalPayments(context.Translations, () => context.Settings.Get<ParsPalSettings>(), Http,
                new DatabasePendingStore(context.Database), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow, message => context.Logger.Log(message));
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            context.Scheduler.Every("parspal:settle-pending", ParsPalPayments.SettleEvery, gateway.SettleAsync);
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

    public class ParsPalPending : FeatherData
    {
        [StringLength(32)]
        public string OrderNumber { get; set; } = string.Empty;

        public long PaymentId { get; set; }

        public long Rials { get; set; }

        public bool Sandbox { get; set; }

        public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    }

    public interface IPendingStore
    {
        Task AddAsync(ParsPalPending pending);
        Task<ParsPalPending?> FindAsync(string orderNumber);
        Task<IReadOnlyList<ParsPalPending>> AllAsync();
        Task RemoveAsync(ParsPalPending pending);
    }

    public sealed class DatabasePendingStore : IPendingStore
    {
        private readonly IPluginDatabase _db;

        public DatabasePendingStore(IPluginDatabase db) => _db = db;

        public async Task AddAsync(ParsPalPending pending)
        {
            foreach (var old in await _db.WhereAsync<ParsPalPending>(item => item.OrderNumber == pending.OrderNumber))
                await _db.DeleteAsync<ParsPalPending>(old.Id);
            await _db.SaveAsync(pending);
        }

        public Task<ParsPalPending?> FindAsync(string orderNumber) => _db.FindAsync<ParsPalPending>(item => item.OrderNumber == orderNumber);
        public async Task<IReadOnlyList<ParsPalPending>> AllAsync() => await _db.GetAllAsync<ParsPalPending>();
        public Task RemoveAsync(ParsPalPending pending) => _db.DeleteAsync<ParsPalPending>(pending.Id);
    }

    public sealed class ParsPalPayments : IPaymentGateway
    {
        public const string LiveHost = "https://api.parspal.com/v1";
        public const string SandboxHost = "https://sandbox.api.parspal.com/v1";
        public const string SandboxApiKey = "00000000aaaabbbbcccc000000000000";
        public const long MinimumRials = 100000;
        public static readonly TimeSpan SettleEvery = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan SettleAfter = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(2);

        private readonly ITranslator _t;
        private readonly Func<ParsPalSettings> _settings;
        private readonly HttpClient _http;
        private readonly IPendingStore _pending;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly Action<string> _log;

        public ParsPalPayments(ITranslator translations, Func<ParsPalSettings> settings, HttpClient http, IPendingStore pending, Func<IShop?> shop, Func<DateTime> clock, Action<string> log)
        {
            _t = translations;
            _settings = settings;
            _http = http;
            _pending = pending;
            _shop = shop;
            _clock = clock;
            _log = log;
        }

        public string Id => "parspal";
        public string Name => _settings().Sandbox ? _t["parspal.nameSandbox"] : _t["parspal.name"];
        public string Description => _t["parspal.help"];

        public static long? Rials(decimal amount, string currency) => currency.ToUpperInvariant() switch
        {
            "IRR" => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero),
            "IRT" => (long)Math.Round(amount * 10, 0, MidpointRounding.AwayFromZero),
            _ => null
        };

        public bool IsAvailable(PaymentRequest request) => Rials(request.Amount, request.Currency) is >= MinimumRials && (_settings().Sandbox || _settings().ApiKey.Trim().Length > 0);

        public async Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            if (Rials(request.Amount, request.Currency) is not { } rials)
                return PaymentStart.Done(PaymentResult.Failed(_t["parspal.currency"]));

            var sandbox = _settings().Sandbox;
            try
            {
                var answer = await PostAsync(sandbox, "/payment/request", new Dictionary<string, object?>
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
                {
                    if (Long(answer, "payment_id") is { } paymentId)
                        await _pending.AddAsync(new ParsPalPending { OrderNumber = request.OrderNumber, PaymentId = paymentId, Rials = rials, Sandbox = sandbox, StartedAt = _clock() });
                    return PaymentStart.Redirect(link);
                }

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
            var pending = await _pending.FindAsync(callback.OrderNumber);
            if (status != "100")
                return await FinishAsync(pending, new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t.Get("parspal.notPaid", new { status })));
            if (receipt.Length == 0)
                return PaymentResult.Failed(_t["parspal.missing"]);
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["parspal.currency"]);

            var sandbox = pending?.Sandbox ?? _settings().Sandbox;
            try
            {
                var answer = await VerifyAsync(sandbox, rials, receipt, cancellationToken);
                var result = Text(answer, "status") switch
                {
                    "SUCCESSFUL" when pending != null && Long(answer, "id") is { } id && id != pending.PaymentId => PaymentResult.Failed(_t["parspal.wrongPayment"]),
                    "SUCCESSFUL" => PaymentResult.Paid(receipt, _t.Get("parspal.paid", new { reference = receipt })),
                    "VERIFIED" when pending != null => await InquireAsync(pending, cancellationToken),
                    "VERIFIED" => PaymentResult.Failed(_t["parspal.alreadyVerified"]),
                    "AMOUNT_NOT_MATCH" => PaymentResult.Failed(_t["parspal.mismatch"]),
                    _ => PaymentResult.Failed(Refused(answer))
                };
                return await FinishAsync(pending, result);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("parspal.unreachable", new { error = ex.Message }));
            }
        }

        private async Task<PaymentResult> FinishAsync(ParsPalPending? pending, PaymentResult result)
        {
            if (pending != null && result.Status != PaymentStatus.Pending)
                await _pending.RemoveAsync(pending);
            return result;
        }

        private async Task<PaymentResult> InquireAsync(ParsPalPending pending, CancellationToken cancellationToken)
        {
            var answer = await PostAsync(pending.Sandbox, "/payment/inquiry", new Dictionary<string, object?> { ["payment_id"] = pending.PaymentId, ["amount"] = pending.Rials }, cancellationToken);
            if (Text(answer, "status") != "ACCEPTED")
                return PaymentResult.Failed(Refused(answer));

            var receipt = Text(answer, "receipt_number");
            if (Bool(answer, "is_verified") && receipt.Length > 0)
                return PaymentResult.Paid(receipt, _t.Get("parspal.paid", new { reference = receipt }));
            if (!Bool(answer, "is_paymented") || receipt.Length == 0)
                return PaymentResult.Failed(_t["parspal.notCompleted"]);

            var verify = await VerifyAsync(pending.Sandbox, pending.Rials, receipt, cancellationToken);
            return Text(verify, "status") is "SUCCESSFUL" or "VERIFIED"
                ? PaymentResult.Paid(receipt, _t.Get("parspal.paid", new { reference = receipt }))
                : PaymentResult.Failed(Refused(verify));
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

                PaymentResult result;
                try
                {
                    result = await InquireAsync(pending, cancellationToken);
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
                {
                    continue;
                }

                if (result.Status == PaymentStatus.Paid)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, result);
                    await _pending.RemoveAsync(pending);
                    _log($"ParsPal: order {pending.OrderNumber} was settled as paid, receipt {result.TransactionId}.");
                }
                else if (age >= GiveUpAfter)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, PaymentResult.Failed(_t["parspal.expired"]));
                    await _pending.RemoveAsync(pending);
                    _log($"ParsPal: order {pending.OrderNumber} was never paid and was marked failed.");
                }
            }
        }

        private Task<JsonElement> VerifyAsync(bool sandbox, long rials, string receipt, CancellationToken cancellationToken)
            => PostAsync(sandbox, "/payment/verify", new Dictionary<string, object?> { ["amount"] = rials, ["receipt_number"] = receipt, ["currency"] = "IRR" }, cancellationToken);

        private string Refused(JsonElement answer)
        {
            var code = Text(answer, "error_type");
            return _t.Get("parspal.refused", new { code = code.Length > 0 ? code : Text(answer, "status"), message = Text(answer, "message") });
        }

        private async Task<JsonElement> PostAsync(bool sandbox, string path, Dictionary<string, object?> body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, (sandbox ? SandboxHost : LiveHost) + path) { Content = JsonContent.Create(body) };
            request.Headers.Add("ApiKey", sandbox ? SandboxApiKey : _settings().ApiKey.Trim());
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(request, cancellationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement.Clone();
        }

        private static string Text(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : string.Empty;

        private static bool Bool(JsonElement root, string name)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

        private static long? Long(JsonElement root, string name)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
                return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
                return number;
            return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }
    }
}
