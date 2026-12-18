using System.Net;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
using Xunit;

namespace ZarinpalGateway.Tests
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
        public List<ZarinpalPending> Items { get; } = new();
        public Task AddAsync(ZarinpalPending pending) { Items.RemoveAll(item => item.OrderNumber == pending.OrderNumber); Items.Add(pending); return Task.CompletedTask; }
        public Task<ZarinpalPending?> FindAsync(string orderNumber) => Task.FromResult(Items.FirstOrDefault(item => item.OrderNumber == orderNumber));
        public Task<IReadOnlyList<ZarinpalPending>> AllAsync() => Task.FromResult<IReadOnlyList<ZarinpalPending>>(Items.ToList());
        public Task RemoveAsync(ZarinpalPending pending) { Items.Remove(pending); return Task.CompletedTask; }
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

    public class ZarinpalTests
    {
        private const string Merchant = "11111111-2222-3333-4444-555555555555";
        private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        private readonly MemoryStore _store = new();
        private readonly Shop _shop = new();
        private DateTime _now = Now;

        private (ZarinpalPayments Gateway, Server Server) Create(bool sandbox = false, string merchant = Merchant, bool fail = false)
        {
            var server = new Server { Fail = fail };
            var settings = new ZarinpalSettings { MerchantId = merchant, Sandbox = sandbox };
            return (new ZarinpalPayments(new Text(), () => settings, new HttpClient(server), _store, () => _shop, () => _now, _ => { }), server);
        }

        private void Started(string authority = "A123", DigiShop.OrderStatus status = DigiShop.OrderStatus.Pending, TimeSpan? ago = null)
        {
            _store.Items.Add(new ZarinpalPending { OrderNumber = "SP-1", Authority = authority, Rials = 15000, StartedAt = Now - (ago ?? TimeSpan.FromMinutes(10)) });
            _shop.Orders["SP-1"] = new DigiShop.ShopOrder { Number = "SP-1", Status = status };
        }

        [Fact]
        public async Task StartRemembersTheAuthority()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":{"code":100,"authority":"A0001"},"errors":[]}""");

            await gateway.StartAsync(Request(), CancellationToken.None);

            var pending = Assert.Single(_store.Items);
            Assert.Equal(("SP-1", "A0001", 15000L), (pending.OrderNumber, pending.Authority, pending.Rials));
        }

        [Fact]
        public async Task AReturnWithAnotherOrdersAuthorityIsRefused()
        {
            var (gateway, server) = Create();
            Started(authority: "A999");

            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
            Assert.Empty(server.Calls);
            Assert.Single(_store.Items);
        }

        [Fact]
        public async Task AnAlreadyVerifiedPaymentOfThisOrderIsPaidAndForgotten()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"data":{"code":101,"message":"Verified","ref_id":77},"errors":[]}""");

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("77", result.TransactionId);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task AnUnreachableReturnKeepsThePaymentForLater()
        {
            var (gateway, _) = Create(fail: true);
            Started();

            Assert.Equal(PaymentStatus.Pending, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
            Assert.Single(_store.Items);
        }

        [Fact]
        public async Task SettlingMarksAPaidOrderPaid()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue("""{"data":{"code":100,"ref_id":55},"errors":[]}""");

            await gateway.SettleAsync(CancellationToken.None);

            var (order, result) = Assert.Single(_shop.Applied);
            Assert.Equal(("SP-1", PaymentStatus.Paid, "55"), (order, result.Status, result.TransactionId));
            Assert.Empty(_store.Items);
            Assert.Contains("A123", server.Calls[0].Body);
        }

        [Fact]
        public async Task SettlingWaitsThenGivesUpOnAnUnpaidOrder()
        {
            var (gateway, server) = Create();
            Started(ago: TimeSpan.FromMinutes(30));
            server.Answers.Enqueue("""{"data":[],"errors":{"code":-51,"message":"not paid"}}""");

            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(_shop.Applied);
            Assert.Single(_store.Items);

            _now = Now.AddHours(2);
            server.Answers.Enqueue("""{"data":[],"errors":{"code":-51,"message":"not paid"}}""");
            await gateway.SettleAsync(CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, Assert.Single(_shop.Applied).Result.Status);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task SettlingSkipsNewPaymentsAndForgetsFinishedOrders()
        {
            var (gateway, server) = Create();
            Started(ago: TimeSpan.FromSeconds(30));

            await gateway.SettleAsync(CancellationToken.None);
            Assert.Single(_store.Items);

            _shop.Orders["SP-1"].Status = DigiShop.OrderStatus.Paid;
            _now = Now.AddMinutes(5);
            await gateway.SettleAsync(CancellationToken.None);

            Assert.Empty(_store.Items);
            Assert.Empty(server.Calls);
            Assert.Empty(_shop.Applied);
        }

        [Fact]
        public async Task SettlingKeepsWaitingWhenZarinpalIsDown()
        {
            var (gateway, _) = Create(fail: true);
            Started(ago: TimeSpan.FromHours(3));

            await gateway.SettleAsync(CancellationToken.None);

            Assert.Empty(_shop.Applied);
            Assert.Single(_store.Items);
        }

        private static PaymentRequest Request(decimal amount = 1500, string currency = "IRT")
            => new("SP-1", amount, currency, "Sara", "sara@example.com", "https://shop.test/shop/pay/zarinpal/return?order=SP-1&key=k", "https://shop.test/notify", "https://shop.test");

        private static PaymentCallback Callback(string? authority = "A123", string status = "OK", decimal amount = 1500, string currency = "IRT")
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Status"] = status };
            if (authority != null)
                values["Authority"] = authority;
            return new PaymentCallback("SP-1", amount, currency, false, values);
        }

        [Fact]
        public async Task StartSendsRialsAndRedirectsToStartPay()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":{"code":100,"message":"Success","authority":"A0001"},"errors":[]}""");

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal("https://payment.zarinpal.com/pg/StartPay/A0001", start.RedirectUrl);
            var (url, body) = Assert.Single(server.Calls);
            Assert.Equal("https://payment.zarinpal.com/pg/v4/payment/request.json", url);
            using var json = JsonDocument.Parse(body);
            Assert.Equal(15000, json.RootElement.GetProperty("amount").GetInt64());
            Assert.Equal("IRR", json.RootElement.GetProperty("currency").GetString());
            Assert.Equal(Merchant, json.RootElement.GetProperty("merchant_id").GetString());
            Assert.Equal("https://shop.test/shop/pay/zarinpal/return?order=SP-1&key=k", json.RootElement.GetProperty("callback_url").GetString());
            Assert.Equal("SP-1", json.RootElement.GetProperty("metadata").GetProperty("order_id").GetString());
        }

        [Fact]
        public async Task SandboxUsesTheSandboxHostAndAnyMerchant()
        {
            var (gateway, server) = Create(sandbox: true, merchant: "");
            server.Answers.Enqueue("""{"data":{"code":100,"authority":"S0001"},"errors":[]}""");

            var start = await gateway.StartAsync(Request(1000, "IRR"), CancellationToken.None);

            Assert.Equal("https://sandbox.zarinpal.com/pg/StartPay/S0001", start.RedirectUrl);
            Assert.StartsWith("https://sandbox.zarinpal.com/pg/v4/payment/request.json", server.Calls[0].Url);
            Assert.Contains(ZarinpalPayments.SandboxMerchantId, server.Calls[0].Body);
            Assert.Equal("zarinpal.nameSandbox", gateway.Name);
            Assert.True(gateway.IsAvailable(Request()));
        }

        [Fact]
        public async Task ARefusedRequestFails()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":[],"errors":{"code":-9,"message":"The input params invalid, validation error."}}""");

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Null(start.RedirectUrl);
            Assert.Equal(PaymentStatus.Failed, start.Result!.Status);
            Assert.Contains("-9", start.Result.Message);
        }

        [Fact]
        public async Task AnUnreachableServerFailsTheStartAndLeavesTheReturnPending()
        {
            var (gateway, _) = Create(fail: true);

            Assert.Equal(PaymentStatus.Failed, (await gateway.StartAsync(Request(), CancellationToken.None)).Result!.Status);
            Assert.Equal(PaymentStatus.Pending, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Fact]
        public void OnlyRialAndTomanWithAMerchantAreOffered()
        {
            Assert.False(Create().Gateway.IsAvailable(Request(10, "USD")));
            Assert.False(Create(merchant: "not-a-guid").Gateway.IsAvailable(Request()));
            Assert.True(Create().Gateway.IsAvailable(Request()));
            Assert.Equal("zarinpal.name", Create().Gateway.Name);
        }

        [Fact]
        public async Task AVerifiedPaymentIsPaidWithTheReference()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":{"code":100,"message":"Verified","ref_id":201,"card_pan":"5022****5995"},"errors":[]}""");

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("201", result.TransactionId);
            using var json = JsonDocument.Parse(server.Calls[0].Body);
            Assert.Equal(15000, json.RootElement.GetProperty("amount").GetInt64());
            Assert.Equal("A123", json.RootElement.GetProperty("authority").GetString());
            Assert.Equal("https://payment.zarinpal.com/pg/v4/payment/verify.json", server.Calls[0].Url);
        }

        [Fact]
        public async Task AnAlreadyVerifiedPaymentIsNotCountedAgain()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":{"code":101,"message":"Verified","ref_id":201},"errors":[]}""");

            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Fact]
        public async Task AFailedVerifyIsFailed()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"data":[],"errors":{"code":-50,"message":"Session is not valid, amounts values is not the same."}}""");

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, result.Status);
            Assert.Contains("-50", result.Message);
        }

        [Fact]
        public async Task ACancelledOrIncompleteReturnIsNotVerified()
        {
            var (gateway, server) = Create();

            Assert.Equal(PaymentStatus.Cancelled, (await gateway.CompleteAsync(Callback(status: "NOK"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(authority: null), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(currency: "USD"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.StartAsync(Request(1, "USD"), CancellationToken.None)).Result!.Status);
            Assert.Empty(server.Calls);
        }

        [Fact]
        public async Task AnUnexpectedAnswerFails()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue("""{"something":"else"}""");
            server.Answers.Enqueue("not json");

            Assert.Equal(PaymentStatus.Failed, (await gateway.StartAsync(Request(), CancellationToken.None)).Result!.Status);
            Assert.Equal(PaymentStatus.Pending, (await gateway.CompleteAsync(Callback(), CancellationToken.None)).Status);
        }

        [Theory]
        [InlineData(1500, "IRT", 15000L)]
        [InlineData(1500, "irr", 1500L)]
        [InlineData(10.5, "IRR", 11L)]
        public void AmountsAreSentInRials(decimal amount, string currency, long expected)
            => Assert.Equal(expected, ZarinpalPayments.Rials(amount, currency));
    }
}
