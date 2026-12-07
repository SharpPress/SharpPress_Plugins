using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HookIt.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace HookIt.Services
{
    public sealed class WebhookDeliveryService : IDisposable
    {
        private readonly IPluginDatabase _db;
        private readonly IPluginLogger _logger;
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

        public WebhookDeliveryService(IPluginDatabase db, IPluginLogger logger)
        {
            _db = db;
            _logger = logger;
        }

        public static bool IsAllowedUrl(string? url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

        public async Task DeliverAsync(WebhookConfig webhook, IEvent eventData)
        {
            if (!webhook.IsEnabled || !IsAllowedUrl(webhook.Url))
                return;

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var log = new WebhookDeliveryLog { WebhookId = webhook.Id, EventTypeName = webhook.EventTypeName, Url = webhook.Url };

            try
            {
                var json = JsonSerializer.Serialize(Payload(eventData));
                using var request = new HttpRequestMessage(HttpMethod.Post, webhook.Url)
                {
                    Content = new StringContent(json, Encoding.UTF8, webhook.ContentType ?? "application/json")
                };

                if (!string.IsNullOrWhiteSpace(webhook.Secret))
                    request.Headers.Add("X-Webhook-Signature", "sha256=" + Signature(json, webhook.Secret));
                request.Headers.Add("X-Webhook-Event", webhook.EventTypeName);
                request.Headers.Add("X-Webhook-Delivery", Guid.NewGuid().ToString());

                using var response = await _http.SendAsync(request);
                log.StatusCode = (int)response.StatusCode;
                var body = await response.Content.ReadAsStringAsync();
                log.ResponseBody = body.Length > 2000 ? body[..2000] : body;
                webhook.LastError = null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or JsonException)
            {
                log.ErrorMessage = ex.Message;
                webhook.LastError = ex.Message;
                _logger.LogError($"HookIt: {webhook.EventTypeName} -> {webhook.Url} failed: {ex.Message}");
            }

            log.DurationMs = stopwatch.ElapsedMilliseconds;
            await _db.SaveAsync(log);
            await _db.SaveAsync(webhook);
        }

        private static Dictionary<string, object?> Payload(IEvent eventData)
        {
            var payload = new Dictionary<string, object?>
            {
                ["eventId"] = eventData.Id.ToString(),
                ["timestamp"] = eventData.Timestamp.ToString("O"),
                ["eventType"] = eventData.GetType().Name
            };

            foreach (var property in eventData.GetType().GetProperties())
            {
                if (property.Name is "Id" or "Timestamp" || property.GetIndexParameters().Length > 0)
                    continue;

                var value = property.GetValue(eventData);
                if (value is string or ValueType)
                    payload[property.Name] = value;
                else if (value != null)
                    payload[property.Name] = value.ToString();
            }

            return payload;
        }

        private static string Signature(string payload, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        }

        public void Dispose() => _http.Dispose();
    }
}
