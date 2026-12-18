using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RankRun
{
    public enum SendOutcome
    {
        Sent,
        Retry,
        Fail
    }

    public sealed record SendResult(SendOutcome Outcome, string Message = "");

    public sealed record GameServer(string Identifier, string Name);

    public interface IGameServers
    {
        Task<IReadOnlyList<GameServer>> ServersAsync(CancellationToken cancellationToken);
        Task<SendResult> SendAsync(string server, string command, CancellationToken cancellationToken);
    }

    public sealed class PufferlandClient : IGameServers
    {
        public const string DefaultAddress = "https://pufferland.ir/api/client";

        private readonly HttpClient _http;
        private readonly Func<RankRunSettings> _settings;

        public PufferlandClient(HttpClient http, Func<RankRunSettings> settings)
        {
            _http = http;
            _settings = settings;
        }

        private string Base()
        {
            var address = _settings().ApiAddress.Trim().TrimEnd('/');
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? address : DefaultAddress;
        }

        private HttpRequestMessage Request(HttpMethod method, string url)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings().ApiKey.Trim());
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        public async Task<IReadOnlyList<GameServer>> ServersAsync(CancellationToken cancellationToken)
        {
            if (_settings().ApiKey.Trim().Length == 0)
                return Array.Empty<GameServer>();

            var list = new List<GameServer>();
            for (var page = 1; page <= 10; page++)
            {
                using var request = Request(HttpMethod.Get, $"{Base()}?per_page=100&page={page}");
                using var response = await _http.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                var root = document.RootElement;
                if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    break;
                foreach (var item in data.EnumerateArray())
                {
                    if (item.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("identifier", out var id) && id.GetString() is { Length: > 0 } identifier)
                        list.Add(new GameServer(identifier, attributes.TryGetProperty("name", out var name) ? name.GetString() ?? identifier : identifier));
                }

                var totalPages = root.TryGetProperty("meta", out var meta) && meta.TryGetProperty("pagination", out var pagination) && pagination.TryGetProperty("total_pages", out var total) && total.TryGetInt32(out var pages) ? pages : 1;
                if (page >= totalPages)
                    break;
            }
            return list;
        }

        public async Task<SendResult> SendAsync(string server, string command, CancellationToken cancellationToken)
        {
            try
            {
                using var request = Request(HttpMethod.Post, $"{Base()}/servers/{Uri.EscapeDataString(server)}/command");
                request.Content = new StringContent(JsonSerializer.Serialize(new { command }), System.Text.Encoding.UTF8, "application/json");
                using var response = await _http.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                    return new SendResult(SendOutcome.Sent);

                var detail = Detail(await response.Content.ReadAsStringAsync(cancellationToken));
                var message = $"{(int)response.StatusCode} {detail}".Trim();
                return response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity => new SendResult(SendOutcome.Fail, message),
                    _ => new SendResult(SendOutcome.Retry, message)
                };
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return new SendResult(SendOutcome.Retry, ex.Message);
            }
        }

        public static string Detail(string body)
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0
                    && errors[0].TryGetProperty("detail", out var detail))
                    return detail.GetString() ?? string.Empty;
            }
            catch (JsonException)
            {
            }
            return body.Length > 200 ? body[..200] : body;
        }
    }
}
