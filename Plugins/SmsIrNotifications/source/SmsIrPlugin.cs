using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DigiShop;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.5.6")]

namespace SmsIrNotifications
{
    public class SmsIrPlugin : IPlugin
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public string Name => "SMS.ir Notifications";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(SmsIrPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "smsir.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<SmsIrSettings>("smsir.settings.title");
            var notifier = new SmsNotifier(context.Translations, () => context.Settings.Get<SmsIrSettings>(), new SmsIrClient(Http),
                () => context.Plugins.Get<IShop>(), message => context.Logger.LogWarning(message));
            context.Events.On<OrderPlacedEvent>(placed => notifier.PlacedAsync(placed.Number));
            context.Events.On<OrderStatusChangedEvent>(changed => notifier.StatusAsync(changed.Number, changed.Status));
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public class SmsIrSettings
    {
        [Display(Name = "smsir.settings.apiKey", Description = "smsir.settings.apiKeyHelp", GroupName = "smsir.settings.groups.account")]
        public string ApiKey { get; set; } = string.Empty;

        [Display(Name = "smsir.settings.customerTemplate", Description = "smsir.settings.customerTemplateHelp", GroupName = "smsir.settings.groups.customers")]
        public int CustomerTemplateId { get; set; }

        [Display(Name = "smsir.settings.notifyPlaced", GroupName = "smsir.settings.groups.customers")]
        public bool NotifyPlaced { get; set; } = true;

        [Display(Name = "smsir.settings.notifyStatus", Description = "smsir.settings.notifyStatusHelp", GroupName = "smsir.settings.groups.customers")]
        public bool NotifyStatus { get; set; } = true;

        [Display(Name = "smsir.settings.ownerMobile", Description = "smsir.settings.ownerMobileHelp", GroupName = "smsir.settings.groups.owner")]
        public string OwnerMobile { get; set; } = string.Empty;

        [Display(Name = "smsir.settings.ownerTemplate", Description = "smsir.settings.ownerTemplateHelp", GroupName = "smsir.settings.groups.owner")]
        public int OwnerTemplateId { get; set; }
    }

    public interface ISmsSender
    {
        Task<string?> SendTemplateAsync(string apiKey, string mobile, int templateId, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken);
    }

    public sealed class SmsIrClient : ISmsSender
    {
        public const string Host = "https://api.sms.ir/v1/";
        public const int MaxValueLength = 25;

        private readonly HttpClient _http;

        public SmsIrClient(HttpClient http) => _http = http;

        public async Task<string?> SendTemplateAsync(string apiKey, string mobile, int templateId, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Host + "send/verify")
                {
                    Content = JsonContent.Create(new
                    {
                        mobile,
                        templateId,
                        parameters = parameters.Select(pair => new { name = pair.Key, value = Fit(pair.Value) }).ToArray()
                    })
                };
                request.Headers.Add("X-API-KEY", apiKey);
                request.Headers.Add("Accept", "application/json");
                using var response = await _http.SendAsync(request, cancellationToken);
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Number && status.GetInt32() == 1)
                    return null;
                var code = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("status", out var s) ? s.ToString() : ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                var message = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var m) ? m.ToString() : string.Empty;
                return $"{code} {message}".Trim();
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
            {
                return ex.Message;
            }
        }

        public static string Fit(string value) => value.Length <= MaxValueLength ? value : value[..MaxValueLength];
    }

    public sealed class SmsNotifier
    {
        private readonly ITranslator _t;
        private readonly Func<SmsIrSettings> _settings;
        private readonly ISmsSender _sender;
        private readonly Func<IShop?> _shop;
        private readonly Action<string> _warn;

        public SmsNotifier(ITranslator translations, Func<SmsIrSettings> settings, ISmsSender sender, Func<IShop?> shop, Action<string> warn)
        {
            _t = translations;
            _settings = settings;
            _sender = sender;
            _shop = shop;
            _warn = warn;
        }

        public static string? Mobile(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return null;
            var digits = new StringBuilder();
            foreach (var c in phone)
            {
                if (c is >= '0' and <= '9')
                    digits.Append(c);
                else if (c is >= '۰' and <= '۹')
                    digits.Append((char)('0' + (c - '۰')));
                else if (c is >= '٠' and <= '٩')
                    digits.Append((char)('0' + (c - '٠')));
            }
            var number = digits.ToString();
            if (number.StartsWith("0098", StringComparison.Ordinal))
                number = number[4..];
            else if (number.StartsWith("98", StringComparison.Ordinal) && number.Length == 12)
                number = number[2..];
            else if (number.StartsWith('0'))
                number = number[1..];
            return number.Length == 10 && number[0] == '9' ? number : null;
        }

        public async Task PlacedAsync(string orderNumber)
        {
            var settings = _settings();
            if (settings.ApiKey.Trim().Length == 0 || _shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;

            if (settings.NotifyPlaced && settings.CustomerTemplateId > 0)
                await CustomerAsync(settings, order, OrderStatus.Pending);

            if (settings.OwnerTemplateId > 0 && Mobile(settings.OwnerMobile) is { } owner)
            {
                var amount = order.Total.ToString("0.##", CultureInfo.InvariantCulture);
                await SendAsync(settings, owner, settings.OwnerTemplateId, new Dictionary<string, string>
                {
                    ["ORDER"] = order.Number,
                    ["AMOUNT"] = amount,
                    ["NAME"] = order.CustomerName
                }, order.Number);
            }
        }

        public async Task StatusAsync(string orderNumber, OrderStatus status)
        {
            var settings = _settings();
            if (!settings.NotifyStatus || settings.CustomerTemplateId <= 0 || settings.ApiKey.Trim().Length == 0)
                return;
            if (_shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;
            await CustomerAsync(settings, order, status);
        }

        private async Task CustomerAsync(SmsIrSettings settings, ShopOrder order, OrderStatus status)
        {
            if (Mobile(order.Phone) is not { } mobile)
                return;
            await SendAsync(settings, mobile, settings.CustomerTemplateId, new Dictionary<string, string>
            {
                ["ORDER"] = order.Number,
                ["STATUS"] = _t[$"smsir.status.{status.ToString().ToLowerInvariant()}"],
                ["NAME"] = order.CustomerName
            }, order.Number);
        }

        private async Task SendAsync(SmsIrSettings settings, string mobile, int templateId, Dictionary<string, string> parameters, string orderNumber)
        {
            var error = await _sender.SendTemplateAsync(settings.ApiKey.Trim(), mobile, templateId, parameters, CancellationToken.None);
            if (error != null)
                _warn($"SMS.ir: the text for order {orderNumber} was not sent: {error}");
        }
    }
}
