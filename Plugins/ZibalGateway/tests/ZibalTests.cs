using System.Net;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
using Xunit;

namespace ZibalGateway.Tests
{
    public sealed class Text : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => args == null ? key : key + " " + JsonSerializer.Serialize(args);
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }

    public sealed class Server : HttpMessageHandler
    {
        public List<(string Url, string Body)> Calls { get; } = new();
        public Queue<string> Answers { get; } = new();
        public bool Fail { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("down");
            Calls.Add((request.RequestUri!.ToString(), request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers.Dequeue()) };
        }
    }

    public sealed class MemoryStore : IPendingStore
    {
        public List<ZibalPending> Items { get; } = new();
        public Task AddAsync(ZibalPending pending) { Items.RemoveAll(item => item.OrderNumber == pending.OrderNumber); Items.Add(pending); return Task.CompletedTask; }
        public Task<ZibalPending?> FindAsync(string orderNumber) => Task.FromResult(Items.FirstOrDefault(item => item.OrderNumber == orderNumber));
        public Task<IReadOnlyList<ZibalPending>> AllAsync() => Task.FromResult<IReadOnlyList<ZibalPending>>(Items.ToList());
        public Task RemoveAsync(ZibalPending pending) { Items.Remove(pending); return Task.CompletedTask; }
    }

    public sealed class Shop : DigiShop.Payments.IShop
    {
        public Dictionary<string, DigiShop.ShopOrder> Orders { get; } = new();
        public List<(string Order, PaymentResult Result)> Applied { get; } = new();
        public string Currency => "IRT";
        public string FormatMoney(decimal amount) => amount.ToString();
        public Task<DigiShop.ShopOrder?> FindOrderAsync(string number) => Task.FromResult(Orders.GetValueOrDefault(number));
        public Task<IReadOnlyList<DigiShop.ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<DigiShop.ShopOrderItem>>(Array.Empty<DigiShop.ShopOrderItem>());
        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) { Applied.Add((orderNumber, result)); return Task.FromResult(true); }
        public Task<bool> SetStatusAsync(string orderNumber, DigiShop.OrderStatus status) => Task.FromResult(true);
    }

    public class ZibalTests
    {
        private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        private readonly MemoryStore _store = new();
        private readonly Shop _shop = new();
        private DateTime _now = Now;

        private (ZibalPayments Gateway, Server Server) Create(bool sandbox = false, string merchant = "my-merchant", bool fail = false)
        {
            var server = new Server { Fail = fail };
            var settings = new ZibalSettings { Merchant = merchant, Sandbox = sandbox };
            return (new ZibalPayments(new Text(), () => settings, new HttpClient(server), _store, () => _shop, () => _now, _ => { }), server);
        }

        private void Started(long trackId = 9900, TimeSpan? ago = null)
        {
            _store.Items.Add(new ZibalPending { OrderNumber = "SP-1", TrackId = trackId, Rials = 15000, StartedAt = Now - (ago ?? TimeSpan.FromMinutes(10)) });
            _shop.Orders["SP-1"] = new DigiShop.ShopOrder { Number = "SP-1", Status = DigiShop.OrderStatus.Pending };
        }

        [Fact]
        public async Task StartRemembersTheTrackId()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"trackId":42,"result":100}""");

            await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal(42, Assert.Single(_store.Items).TrackId);
        }

        [Fact]
        public async Task AReturnWithAnotherOrdersTrackIdIsRefused()
        {
            var (gateway, server) = Create();
            Started(trackId: 1);

            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
            Assert.Empty(server.Calls);
        }

        [Fact]
        public async Task AnAlreadyVerifiedPaymentOfThisOrderIsCheckedAndPaid()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"result":201,"message":"already verified"}""");
            server.Answers.Enqueue("""{"result":100,"status":1,"amount":15000,"orderId":"SP-1","refNumber":88}""");

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("88", result.TransactionId);
            Assert.Equal("https://gateway.zibal.ir/v1/inquiry", server.Calls[1].Url);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task AnAlreadyVerifiedPaymentThatInquiryDoesNotConfirmFails()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"result":201}""");
            server.Answers.Enqueue("""{"result":100,"status":3}""");

            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Fact]
        public async Task SettlingMarksAPaidOrderPaid()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"result":100,"amount":15000,"orderId":"SP-1","refNumber":5}""");

            await gateway.SettleAsync(CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, Assert.Single(_shop.Applied).Result.Status);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task SettlingWaitsThenGivesUpOnAnUnpaidOrder()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"result":202}""");
            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(_shop.Applied);

            _now = Now.AddHours(2);
            server.Answers.Enqueue("""{"result":202}""");
            await gateway.SettleAsync(CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, Assert.Single(_shop.Applied).Result.Status);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task SettlingSkipsNewPaymentsAndForgetsFinishedOrdersAndWaitsWhenDown()
        {
            var (gateway, server) = Create();
            Started(ago: TimeSpan.FromSeconds(10));
            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(server.Calls);

            _shop.Orders["SP-1"].Status = DigiShop.OrderStatus.Cancelled;
            _now = Now.AddMinutes(5);
            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(_store.Items);

            var (down, _) = Create(fail: true);
            Started(ago: TimeSpan.FromHours(5));
            await down.SettleAsync(CancellationToken.None);
            Assert.Single(_store.Items);
            Assert.Empty(_shop.Applied);
        }

        [Fact]
        public async Task NothingIsSettledWithoutTheShop()
        {
            var server = new Server();
            var gateway = new ZibalPayments(new Text(), () => new ZibalSettings(), new HttpClient(server), _store, () => null, () => _now, _ => { });
            Started();

            await gateway.SettleAsync(CancellationToken.None);

            Assert.Empty(server.Calls);
        }

        private static PaymentRequest Request(decimal amount = 1500, string currency = "IRT")
            => new("SP-1", amount, currency, "Sara", "sara@example.com", "https://shop.test/shop/pay/zibal/return?order=SP-1&key=k", "https://shop.test/notify", "https://shop.test");

        private static PaymentCallback Callback(string? trackId = "9900", string success = "1", decimal amount = 1500, string currency = "IRT")
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["success"] = success, ["status"] = "2", ["orderId"] = "SP-1" };
            if (trackId != null)
                values["trackId"] = trackId;
            return new PaymentCallback("SP-1", amount, currency, false, values);
        }

        [Fact]
        public async Task StartSendsRialsAndRedirectsToTheStartPage()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"trackId":15966442233311,"result":100,"message":"success"}""");

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal("https://gateway.zibal.ir/start/15966442233311", start.RedirectUrl);
            var (url, body) = Assert.Single(server.Calls);
            Assert.Equal("https://gateway.zibal.ir/v1/request", url);
            using var json = JsonDocument.Parse(body);
            Assert.Equal("my-merchant", json.RootElement.GetProperty("merchant").GetString());
            Assert.Equal(15000, json.RootElement.GetProperty("amount").GetInt64());
            Assert.Equal("SP-1", json.RootElement.GetProperty("orderId").GetString());
            Assert.Equal("https://shop.test/shop/pay/zibal/return?order=SP-1&key=k", json.RootElement.GetProperty("callbackUrl").GetString());
        }

        [Fact]
        public async Task SandboxUsesTheTestMerchant()
        {
            var (gateway, server) = Create(sandbox: true, merchant: "");
            server.Answers.Enqueue("""{"trackId":1,"result":100}""");

            await gateway.StartAsync(Request(), CancellationToken.None);

            using var json = JsonDocument.Parse(server.Calls[0].Body);
            Assert.Equal("zibal", json.RootElement.GetProperty("merchant").GetString());
            Assert.Equal("zibal.nameSandbox", gateway.Name);
            Assert.True(gateway.IsAvailable(Request()));
        }

        [Fact]
        public void TheGatewayIsOfferedOnlyWhenItCanBeUsed()
        {
            Assert.True(Create().Gateway.IsAvailable(Request()));
            Assert.False(Create().Gateway.IsAvailable(Request(99, "IRT")));
            Assert.False(Create().Gateway.IsAvailable(Request(10, "USD")));
            Assert.False(Create(merchant: " ").Gateway.IsAvailable(Request()));
            Assert.Equal("zibal.name", Create().Gateway.Name);
        }

        [Fact]
        public async Task ARefusedRequestFails()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"result":102,"message":"merchant not found"}""");

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, start.Result!.Status);
            Assert.Contains("102", start.Result.Message);
        }

        [Fact]
        public async Task AVerifiedMatchingPaymentIsPaid()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"paidAt":"2018-03-25T23:43:01.053000","amount":15000,"result":100,"status":1,"refNumber":12312,"orderId":"SP-1","message":"success"}""");

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("12312", result.TransactionId);
            Assert.Equal("https://gateway.zibal.ir/v1/verify", server.Calls[0].Url);
            using var json = JsonDocument.Parse(server.Calls[0].Body);
            Assert.Equal(9900, json.RootElement.GetProperty("trackId").GetInt64());
        }

        [Theory]
        [InlineData("""{"amount":1500,"result":100,"refNumber":1,"orderId":"SP-1"}""")]
        [InlineData("""{"amount":15000,"result":100,"refNumber":1,"orderId":"SP-2"}""")]
        [InlineData("""{"result":201,"message":"already verified"}""")]
        [InlineData("""{"result":202,"message":"not paid"}""")]
        [InlineData("""[]""")]
        public async Task AnythingButAMatchingFirstVerifyFails(string answer)
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue(answer);

            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Fact]
        public async Task ACancelledOrIncompleteReturnIsNotVerified()
        {
            var (gateway, server) = Create();

            Assert.Equal(PaymentStatus.Cancelled, (await gateway.CompleteAsync(Callback(success: "0"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(trackId: null), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(trackId: "abc"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(currency: "USD"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.StartAsync(Request(1, "USD"), CancellationToken.None)).Result!.Status);
            Assert.Empty(server.Calls);
        }

        [Fact]
        public async Task AnUnreachableServerFailsTheStartAndLeavesTheReturnPending()
        {
            var (gateway, _) = Create(fail: true);

            Assert.Equal(PaymentStatus.Failed, (await gateway.StartAsync(Request(), CancellationToken.None)).Result!.Status);
            Assert.Equal(PaymentStatus.Pending, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Fact]
        public async Task ATrackIdSentAsTextIsRead()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"trackId":"777","result":100}""");

            Assert.Equal("https://gateway.zibal.ir/start/777", (await gateway.StartAsync(Request(), CancellationToken.None)).RedirectUrl);
        }
    }
}
