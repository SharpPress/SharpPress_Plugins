using System.Net;
using DigiShop;
using DigiShop.Payments;
using SharpPress.Localization;
using Xunit;

namespace SmsIrNotifications.Tests
{
    public sealed class Text : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }

    public sealed class Sender : ISmsSender
    {
        public List<(string Mobile, int Template, IReadOnlyDictionary<string, string> Values)> Sent { get; } = new();
        public string? Error { get; init; }

        public Task<string?> SendTemplateAsync(string apiKey, string mobile, int templateId, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
        {
            Sent.Add((mobile, templateId, parameters));
            return Task.FromResult(Error);
        }
    }

    public sealed class Shop : IShop
    {
        public Dictionary<string, ShopOrder> Orders { get; } = new();
        public string Currency => "IRT";
        public string FormatMoney(decimal amount) => amount.ToString();
        public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult(Orders.GetValueOrDefault(number));
        public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(Array.Empty<ShopOrderItem>());
        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) => Task.FromResult(true);
        public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status) => Task.FromResult(true);
    }

    public sealed class Server : HttpMessageHandler
    {
        public string Answer { get; init; } = "{\"status\":1,\"message\":\"ok\"}";
        public HttpRequestMessage? Last { get; private set; }
        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            Body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer) };
        }
    }

    public class SmsIrTests
    {
        private readonly Sender _sender = new();
        private readonly Shop _shop = new();
        private readonly List<string> _warnings = new();
        private readonly SmsIrSettings _settings = new() { ApiKey = "key", CustomerTemplateId = 11, OwnerTemplateId = 22, OwnerMobile = "0912 000 1111" };

        public SmsIrTests()
        {
            _shop.Orders["A1"] = new ShopOrder { Number = "A1", Phone = "+98 912 345 6789", CustomerName = "Sara", Total = 150000m, Currency = "IRT" };
        }

        private SmsNotifier Notifier(ISmsSender? sender = null) => new(new Text(), () => _settings, sender ?? _sender, () => _shop, _warnings.Add);

        [Theory]
        [InlineData("09123456789", "9123456789")]
        [InlineData("+989123456789", "9123456789")]
        [InlineData("00989123456789", "9123456789")]
        [InlineData("9123456789", "9123456789")]
        [InlineData("۰۹۱۲۳۴۵۶۷۸۹", "9123456789")]
        [InlineData("0912-345-6789", "9123456789")]
        [InlineData("02112345678", null)]
        [InlineData("12345", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void Mobile_accepts_only_iranian_mobiles(string? phone, string? expected) => Assert.Equal(expected, SmsNotifier.Mobile(phone));

        [Fact]
        public async Task Placed_texts_customer_and_owner()
        {
            await Notifier().PlacedAsync("A1");

            Assert.Equal(2, _sender.Sent.Count);
            Assert.Equal(("9123456789", 11), (_sender.Sent[0].Mobile, _sender.Sent[0].Template));
            Assert.Equal("A1", _sender.Sent[0].Values["ORDER"]);
            Assert.Equal("smsir.status.pending", _sender.Sent[0].Values["STATUS"]);
            Assert.Equal(("9120001111", 22), (_sender.Sent[1].Mobile, _sender.Sent[1].Template));
            Assert.Equal("150000", _sender.Sent[1].Values["AMOUNT"]);
        }

        [Fact]
        public async Task Placed_skips_turned_off_texts()
        {
            _settings.NotifyPlaced = false;
            _settings.OwnerTemplateId = 0;

            await Notifier().PlacedAsync("A1");

            Assert.Empty(_sender.Sent);
        }

        [Fact]
        public async Task Nothing_is_sent_without_api_key()
        {
            _settings.ApiKey = " ";

            await Notifier().PlacedAsync("A1");
            await Notifier().StatusAsync("A1", OrderStatus.Shipped);

            Assert.Empty(_sender.Sent);
        }

        [Fact]
        public async Task Status_texts_customer_with_status_name()
        {
            await Notifier().StatusAsync("A1", OrderStatus.Shipped);

            var sent = Assert.Single(_sender.Sent);
            Assert.Equal("smsir.status.shipped", sent.Values["STATUS"]);
        }

        [Fact]
        public async Task Status_is_skipped_when_off_or_order_unknown_or_phone_invalid()
        {
            await Notifier().StatusAsync("missing", OrderStatus.Paid);
            _shop.Orders["A1"].Phone = "021 1234";
            await Notifier().StatusAsync("A1", OrderStatus.Paid);
            _settings.NotifyStatus = false;
            _shop.Orders["A1"].Phone = "09123456789";
            await Notifier().StatusAsync("A1", OrderStatus.Paid);

            Assert.Empty(_sender.Sent);
        }

        [Fact]
        public async Task Refused_text_is_logged()
        {
            await Notifier(new Sender { Error = "102 no credit" }).StatusAsync("A1", OrderStatus.Paid);

            Assert.Contains(_warnings, warning => warning.Contains("A1") && warning.Contains("102 no credit"));
        }

        [Fact]
        public async Task Client_posts_template_with_key_and_cut_values()
        {
            var server = new Server();
            var client = new SmsIrClient(new HttpClient(server));

            var error = await client.SendTemplateAsync("secret", "9123456789", 5, new Dictionary<string, string> { ["NAME"] = new string('x', 40) }, CancellationToken.None);

            Assert.Null(error);
            Assert.Equal("https://api.sms.ir/v1/send/verify", server.Last!.RequestUri!.ToString());
            Assert.Equal("secret", server.Last.Headers.GetValues("X-API-KEY").Single());
            Assert.Contains("\"mobile\":\"9123456789\"", server.Body);
            Assert.Contains("\"templateId\":5", server.Body);
            Assert.Contains("\"value\":\"" + new string('x', 25) + "\"", server.Body);
        }

        [Fact]
        public async Task Client_returns_refusal()
        {
            var client = new SmsIrClient(new HttpClient(new Server { Answer = "{\"status\":113,\"message\":\"template not found\"}" }));

            Assert.Equal("113 template not found", await client.SendTemplateAsync("k", "9123456789", 1, new Dictionary<string, string>(), CancellationToken.None));
        }

        [Fact]
        public async Task Client_returns_error_for_bad_answer()
        {
            var client = new SmsIrClient(new HttpClient(new Server { Answer = "not json" }));

            Assert.NotNull(await client.SendTemplateAsync("k", "9123456789", 1, new Dictionary<string, string>(), CancellationToken.None));
        }
    }
}
