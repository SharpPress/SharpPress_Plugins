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

namespace ZibalGateway
{
    public class ZibalPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "Zibal Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ZibalPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "zibal.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ZibalSettings>("zibal.settings.title");
            await context.Database.CreateTableAsync<ZibalPending>();
            await context.Database.CreateIndexAsync<ZibalPending>(nameof(ZibalPending.OrderNumber));
            var gateway = new ZibalPayments(context.Translations, () => context.Settings.Get<ZibalSettings>(), Http,
                new DatabasePendingStore(context.Database), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow, message => context.Logger.Log(message));
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            context.Scheduler.Every("zibal:settle-pending", ZibalPayments.SettleEvery, gateway.SettleAsync);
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

    public class ZibalPending : FeatherData
    {
        [StringLength(32)]
        public string OrderNumber { get; set; } = string.Empty;

        public long TrackId { get; set; }

        public long Rials { get; set; }

        public bool Sandbox { get; set; }

        public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    }

    public interface IPendingStore
    {
        Task AddAsync(ZibalPending pending);
        Task<ZibalPending?> FindAsync(string orderNumber);
        Task<IReadOnlyList<ZibalPending>> AllAsync();
        Task RemoveAsync(ZibalPending pending);
    }

    public sealed class DatabasePendingStore : IPendingStore
    {
        private readonly IPluginDatabase _db;

        public DatabasePendingStore(IPluginDatabase db) => _db = db;

        public async Task AddAsync(ZibalPending pending)
        {
            foreach (var old in await _db.WhereAsync<ZibalPending>(item => item.OrderNumber == pending.OrderNumber))
                await _db.DeleteAsync<ZibalPending>(old.Id);
            await _db.SaveAsync(pending);
        }

        public Task<ZibalPending?> FindAsync(string orderNumber) => _db.FindAsync<ZibalPending>(item => item.OrderNumber == orderNumber);
        public async Task<IReadOnlyList<ZibalPending>> AllAsync() => await _db.GetAllAsync<ZibalPending>();
        public Task RemoveAsync(ZibalPending pending) => _db.DeleteAsync<ZibalPending>(pending.Id);
    }

    public sealed class ZibalPayments : IPaymentGateway
    {
        public const string Host = "https://gateway.zibal.ir";
        public const string SandboxMerchant = "zibal";
        public const long MinimumRials = 1000;
        public static readonly TimeSpan SettleEvery = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan SettleAfter = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(2);

        private readonly ITranslator _t;
        private readonly Func<ZibalSettings> _settings;
        private readonly HttpClient _http;
        private readonly IPendingStore _pending;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly Action<string> _log;

        public ZibalPayments(ITranslator translations, Func<ZibalSettings> settings, HttpClient http, IPendingStore pending, Func<IShop?> shop, Func<DateTime> clock, Action<string> log)
        {
            _t = translations;
            _settings = settings;
            _http = http;
            _pending = pending;
            _shop = shop;
            _clock = clock;
            _log = log;
        }

        public string Id => "zibal";
        public string Name => _settings().Sandbox ? _t["zibal.nameSandbox"] : _t["zibal.name"];
        public string Description => _t["zibal.help"];

        private string Merchant(bool sandbox) => sandbox ? SandboxMerchant : _settings().Merchant.Trim();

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

            var sandbox = _settings().Sandbox;
            try
            {
                var answer = await PostAsync("/v1/request", new Dictionary<string, object>
                {
                    ["merchant"] = Merchant(sandbox),
                    ["amount"] = rials,
                    ["callbackUrl"] = request.ReturnUrl,
                    ["description"] = _t.Get("zibal.orderDescription", new { order = request.OrderNumber }),
                    ["orderId"] = request.OrderNumber
                }, cancellationToken);

                if (Int(answer, "result") == 100 && Long(answer, "trackId") is { } trackId)
                {
                    await _pending.AddAsync(new ZibalPending { OrderNumber = request.OrderNumber, TrackId = trackId, Rials = rials, Sandbox = sandbox, StartedAt = _clock() });
                    return PaymentStart.Redirect($"{Host}/start/{trackId.ToString(CultureInfo.InvariantCulture)}");
                }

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

            var pending = await _pending.FindAsync(callback.OrderNumber);
            if (pending != null && pending.TrackId != trackId)
                return PaymentResult.Failed(_t["zibal.wrongTrack"]);

            if (callback.Values.GetValueOrDefault("success") != "1")
                return await FinishAsync(pending, new PaymentResult(PaymentStatus.Cancelled, string.Empty, _t.Get("zibal.notPaid", new { status = callback.Values.GetValueOrDefault("status") ?? string.Empty })));
            if (Rials(callback.Amount, callback.Currency) is not { } rials)
                return PaymentResult.Failed(_t["zibal.currency"]);

            return await FinishAsync(pending, await CheckAsync(pending?.Sandbox ?? _settings().Sandbox, trackId, rials, callback.OrderNumber, pending != null, cancellationToken));
        }

        private async Task<PaymentResult> FinishAsync(ZibalPending? pending, PaymentResult result)
        {
            if (pending != null && result.Status != PaymentStatus.Pending)
                await _pending.RemoveAsync(pending);
            return result;
        }

        private async Task<PaymentResult> CheckAsync(bool sandbox, long trackId, long rials, string orderNumber, bool bound, CancellationToken cancellationToken)
        {
            try
            {
                var body = new Dictionary<string, object> { ["merchant"] = Merchant(sandbox), ["trackId"] = trackId };
                var answer = await PostAsync("/v1/verify", body, cancellationToken);
                var result = Int(answer, "result");
                if (result == 201 && bound)
                {
                    answer = await PostAsync("/v1/inquiry", body, cancellationToken);
                    if (Int(answer, "result") != 100 || Int(answer, "status") != 1)
                        return PaymentResult.Failed(_t["zibal.alreadyVerified"]);
                }
                else if (result == 201)
                    return PaymentResult.Failed(_t["zibal.alreadyVerified"]);
                else if (result == 202)
                    return PaymentResult.Failed(_t["zibal.notCompleted"]);
                else if (result != 100)
                    return PaymentResult.Failed(_t.Get("zibal.refused", new { code = result, message = Text(answer, "message") }));

                if (Long(answer, "amount") != rials || Text(answer, "orderId") != orderNumber)
                    return PaymentResult.Failed(_t["zibal.mismatch"]);

                var reference = Long(answer, "refNumber")?.ToString(CultureInfo.InvariantCulture) ?? trackId.ToString(CultureInfo.InvariantCulture);
                return PaymentResult.Paid(reference, _t.Get("zibal.paid", new { reference }));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException)
            {
                return PaymentResult.Pending(_t.Get("zibal.unreachable", new { error = ex.Message }));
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

                var result = await CheckAsync(pending.Sandbox, pending.TrackId, pending.Rials, pending.OrderNumber, true, cancellationToken);
                if (result.Status == PaymentStatus.Paid)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, result);
                    await _pending.RemoveAsync(pending);
                    _log($"Zibal: order {pending.OrderNumber} was settled as paid, reference {result.TransactionId}.");
                }
                else if (result.Status == PaymentStatus.Failed && age >= GiveUpAfter)
                {
                    await shop.ApplyPaymentAsync(pending.OrderNumber, Id, PaymentResult.Failed(_t["zibal.expired"]));
                    await _pending.RemoveAsync(pending);
                    _log($"Zibal: order {pending.OrderNumber} was never paid and was marked failed.");
                }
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
