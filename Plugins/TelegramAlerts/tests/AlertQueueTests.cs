using System.Net;
using System.Text;
using System.Text.Json;
using DigiShop.Tests;
using Xunit;

namespace TelegramAlerts.Tests
{
    public class AlertQueueTests
    {
        private const string Token = "123:ABC-def_9";

        private sealed class Handler : HttpMessageHandler
        {
            public List<(string Url, JsonElement Body)> Calls { get; } = new();
            public Func<HttpResponseMessage> Answer { get; set; } = () => Reply(200, "{\"ok\":true,\"result\":{}}");

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls.Add((request.RequestUri!.ToString(), JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone()));
                return Answer();
            }
        }

        private static HttpResponseMessage Reply(int status, string json) => new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        private readonly Handler _http = new();
        private readonly MemoryDatabase _db = new();
        private readonly TelegramSettings _settings = new() { BotToken = Token, ChatIds = "11, -100" };
        private readonly List<string> _warnings = new();
        private readonly AlertQueue _queue;
        private DateTime _now = DateTime.UtcNow;

        public AlertQueueTests()
            => _queue = new AlertQueue(_db, new KeyText(), () => _settings, new TelegramClient(new HttpClient(_http)), () => _now, _warnings.Add);

        private static SiteAlert Alert(string kind = "order", params string[] lines)
            => SiteAlert.From(new { kind, title = "T", lines, url = "https://x.test/admin?a=1&b=2" });

        private async Task<List<TelegramMessage>> Rows() => await _db.GetAllAsync<TelegramMessage>();

        [Fact]
        public async Task EveryChatGetsAnEscapedMessage()
        {
            Assert.Equal(2, await _queue.AddAsync(Alert("order", "<b>Sara</b> & co", " ", "10")));
            await _queue.SendAsync(default);

            Assert.Equal(new[] { "11", "-100" }, _http.Calls.Select(call => call.Body.GetProperty("chat_id").GetString()));
            Assert.Equal($"https://api.telegram.org/bot{Token}/sendMessage", _http.Calls[0].Url);
            Assert.Equal("<b>telegramalerts.kind.order</b>\n&lt;b&gt;Sara&lt;/b&gt; &amp; co\n10\n\n<a href=\"https://x.test/admin?a=1&amp;b=2\">telegramalerts.message.open</a>", _http.Calls[0].Body.GetProperty("text").GetString());
            Assert.All(await Rows(), row => Assert.Equal(MessageState.Sent, row.State));
            await _queue.SendAsync(default);
            Assert.Equal(2, _http.Calls.Count);
        }

        [Fact]
        public async Task TurnedOffKindsAndMissingSetupSendNothing()
        {
            _settings.Bookings = false;
            Assert.Equal(0, await _queue.AddAsync(Alert("bookingCancelled", "x")));
            Assert.Equal(2, await _queue.AddAsync(Alert("something-new", "x")));
            _settings.BotToken = "";
            Assert.Equal(0, await _queue.AddAsync(Alert("order", "x")));
            Assert.Equal(0, await _queue.AddAsync(SiteAlert.From(null)));
        }

        [Fact]
        public async Task ANetworkProblemIsRetriedAndThenGivenUp()
        {
            _settings.ChatIds = "1";
            _http.Answer = () => throw new HttpRequestException($"no route to bot{Token}");
            await _queue.AddAsync(Alert("order", "x"));
            for (var i = 0; i < 10; i++)
            {
                await _queue.SendAsync(default);
                _now = _now.AddHours(7);
            }

            Assert.Equal(AlertQueue.Delays.Length + 1, _http.Calls.Count);
            var row = Assert.Single(await Rows());
            Assert.Equal(MessageState.Failed, row.State);
            Assert.DoesNotContain(Token, row.Error + string.Concat(_warnings));

            _http.Answer = () => Reply(200, "{\"ok\":true}");
            await _queue.RetryAsync();
            await _queue.SendAsync(default);
            Assert.Equal(MessageState.Sent, (await Rows())[0].State);
        }

        [Fact]
        public async Task TelegramSaysHowLongToWait()
        {
            _settings.ChatIds = "1";
            _http.Answer = () => Reply(429, "{\"ok\":false,\"description\":\"Too Many Requests\",\"parameters\":{\"retry_after\":300}}");
            await _queue.AddAsync(Alert("order", "x"));
            await _queue.SendAsync(default);
            _now = _now.AddSeconds(299);
            await _queue.SendAsync(default);
            Assert.Single(_http.Calls);
            _now = _now.AddSeconds(2);
            await _queue.SendAsync(default);
            Assert.Equal(2, _http.Calls.Count);
        }

        [Fact]
        public async Task AWrongTokenIsNotRetried()
        {
            _settings.ChatIds = "1";
            _http.Answer = () => Reply(401, "{\"ok\":false,\"description\":\"Unauthorized\"}");
            await _queue.AddAsync(Alert("order", "x"));
            await _queue.SendAsync(default);
            Assert.Equal((MessageState.Failed, "Unauthorized"), ((await Rows())[0].State, (await Rows())[0].Error));
        }

        [Fact]
        public void LongMessagesFitWhatTelegramAllows()
        {
            var alert = Alert("order", new string('&', 9000), new string('x', 9000));
            var text = AlertQueue.Compose(new string('t', 900), alert, "open");
            Assert.True(WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "")).Length <= 4096);
            Assert.DoesNotContain("<a", AlertQueue.Compose("t", new SiteAlert { Url = "javascript:alert(1)" }, "open"));
        }

        [Theory]
        [InlineData("", "https://api.telegram.org")]
        [InlineData("https://tg.example.com/ ", "https://tg.example.com")]
        [InlineData("http://127.0.0.1:9", "http://127.0.0.1:9")]
        [InlineData("http://example.com", null)]
        [InlineData("nope", null)]
        public void TheTokenIsNeverSentUnencrypted(string address, string? expected) => Assert.Equal(expected, TelegramClient.Api(address));

        [Fact]
        public async Task ChatsAreFoundOnce()
        {
            _http.Answer = () => Reply(200, "{\"ok\":true,\"result\":[{\"message\":{\"chat\":{\"id\":5,\"first_name\":\"Sara\"}}},{\"message\":{\"chat\":{\"id\":5,\"first_name\":\"Sara\"}}},{\"my_chat_member\":{\"chat\":{\"id\":-1009,\"title\":\"Shop\"}}}]}");
            var (chats, error) = await new TelegramClient(new HttpClient(_http)).FindChatsAsync(_settings, default);
            Assert.Equal(string.Empty, error);
            Assert.Equal(new[] { new FoundChat("5", "Sara"), new FoundChat("-1009", "Shop") }, chats);
        }
    }
}
