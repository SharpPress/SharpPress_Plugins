using System.Net.Http.Json;
using System.Text.Json;

namespace TelegramAlerts
{
    public sealed record SendResult(bool Ok, string Error = "", bool Final = false, int RetryAfter = 0);

    public sealed record FoundChat(string Id, string Name);

    public sealed class TelegramClient
    {
        public const string DefaultApi = "https://api.telegram.org";

        private readonly HttpClient _http;

        public TelegramClient(HttpClient http) => _http = http;

        public static string? Api(string? address)
        {
            var value = (address ?? string.Empty).Trim().TrimEnd('/');
            if (value.Length == 0)
                return DefaultApi;
            return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ? value : null;
        }

        private static string Hide(string text, string token) => token.Length == 0 ? text : text.Replace(token, "***", StringComparison.Ordinal);

        private async Task<(JsonElement? Root, SendResult Result)> CallAsync(TelegramSettings settings, string method, object payload, CancellationToken cancellationToken)
        {
            var token = settings.BotToken.Trim();
            if (token.Length == 0 || token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is ':' or '_' or '-')))
                return (null, new SendResult(false, "token", true));
            if (Api(settings.ApiAddress) is not { } api)
                return (null, new SendResult(false, "address", true));

            try
            {
                using var response = await _http.PostAsJsonAsync($"{api}/bot{token}/{method}", payload, cancellationToken);
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement.Clone();
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
                    return (root, new SendResult(true));

                var code = (int)response.StatusCode;
                var problem = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("description", out var description) ? description.ToString() : "HTTP " + code;
                var wait = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Object
                    && parameters.TryGetProperty("retry_after", out var retry) && retry.TryGetInt32(out var seconds) ? seconds : 0;
                return (null, new SendResult(false, Hide(problem, token), code is 400 or 401 or 403 or 404, wait));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
            {
                return (null, new SendResult(false, Hide(ex.Message, token)));
            }
        }

        public async Task<SendResult> SendAsync(TelegramSettings settings, string chatId, string html, CancellationToken cancellationToken)
            => (await CallAsync(settings, "sendMessage", new { chat_id = chatId, text = html, parse_mode = "HTML", link_preview_options = new { is_disabled = true } }, cancellationToken)).Result;

        public async Task<(IReadOnlyList<FoundChat> Chats, string Error)> FindChatsAsync(TelegramSettings settings, CancellationToken cancellationToken)
        {
            var (root, result) = await CallAsync(settings, "getUpdates", new { limit = 100 }, cancellationToken);
            if (root is not { } answer || !answer.TryGetProperty("result", out var updates) || updates.ValueKind != JsonValueKind.Array)
                return (Array.Empty<FoundChat>(), result.Error);

            var chats = new List<FoundChat>();
            foreach (var update in updates.EnumerateArray())
            {
                foreach (var kind in new[] { "message", "channel_post", "my_chat_member" })
                {
                    if (!update.TryGetProperty(kind, out var item) || !item.TryGetProperty("chat", out var chat) || !chat.TryGetProperty("id", out var id))
                        continue;
                    string Text(string key) => chat.TryGetProperty(key, out var value) ? value.ToString() : string.Empty;
                    var name = Text("title").Length > 0 ? Text("title") : string.Join(' ', new[] { Text("first_name"), Text("last_name") }.Where(part => part.Length > 0));
                    if (chats.All(known => known.Id != id.ToString()))
                        chats.Add(new FoundChat(id.ToString(), name));
                }
            }

            return (chats, string.Empty);
        }
    }
}
