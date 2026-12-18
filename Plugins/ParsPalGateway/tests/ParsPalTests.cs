using System.Net;
using System.Text.Json;
using DigiShop.Payments;
using SharpPress.Localization;
using Xunit;

namespace ParsPalGateway.Tests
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
        public List<(string Url, string Body, string ApiKey)> Calls { get; } = new();
        public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();
        public bool Fail { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("down");
            var key = request.Headers.TryGetValues("ApiKey", out var values) ? values.Single() : string.Empty;
            Calls.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken), key));
            var (status, body) = Answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    public sealed class MemoryStore : IPendingStore
    {
        public List<ParsPalPending> Items { get; } = new();
        public Task AddAsync(ParsPalPending pending) { Items.RemoveAll(item => item.OrderNumber == pending.OrderNumber); Items.Add(pending); return Task.CompletedTask; }
        public Task<ParsPalPending?> FindAsync(string orderNumber) => Task.FromResult(Items.FirstOrDefault(item => item.OrderNumber == orderNumber));
        public Task<IReadOnlyList<ParsPalPending>> AllAsync() => Task.FromResult<IReadOnlyList<ParsPalPending>>(Items.ToList());
        public Task RemoveAsync(ParsPalPending pending) { Items.Remove(pending); return Task.CompletedTask; }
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

    public class ParsPalTests
    {
        private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        private readonly MemoryStore _store = new();
        private readonly Shop _shop = new();
        private DateTime _now = Now;

        private (ParsPalPayments Gateway, Server Server) Create(bool sandbox = false, string key = "live-key", bool fail = false)
        {
            var server = new Server { Fail = fail };
            var settings = new ParsPalSettings { ApiKey = key, Sandbox = sandbox };
            return (new ParsPalPayments(new Text(), () => settings, new HttpClient(server), _store, () => _shop, () => _now, _ => { }), server);
        }

        private void Started(long paymentId = 42, TimeSpan? ago = null)
        {
            _store.Items.Add(new ParsPalPending { OrderNumber = "SP-1", PaymentId = paymentId, Rials = 150000, StartedAt = Now - (ago ?? TimeSpan.FromMinutes(10)) });
            _shop.Orders["SP-1"] = new DigiShop.ShopOrder { Number = "SP-1", Status = DigiShop.OrderStatus.Pending };
        }

        [Fact]
        public async Task StartRemembersThePaymentId()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"ACCEPTED","payment_id":42,"link":"https://pay.parspal.com/p/42"}"""));

            await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal(42, Assert.Single(_store.Items).PaymentId);
        }

        [Fact]
        public async Task AReceiptFromAnotherPaymentIsRefused()
        {
            var (gateway, server) = Create();
            Started(paymentId: 7);
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"SUCCESSFUL","paid_amount":150000,"currency":"IRR","id":42}"""));

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, result.Status);
            Assert.Contains("wrongPayment", result.Message);
        }

        [Fact]
        public async Task AnAlreadyVerifiedReceiptOfThisOrderIsCheckedAndPaid()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"VERIFIED"}"""));
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"ACCEPTED","is_paymented":true,"is_verified":true,"amount":150000,"receipt_number":"R-55"}"""));

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("https://api.parspal.com/v1/payment/inquiry", server.Calls[1].Url);
            Assert.Contains("\"payment_id\":42", server.Calls[1].Body);
            Assert.Empty(_store.Items);
        }

        [Fact]
        public async Task SettlingVerifiesAPaidButUnverifiedPayment()
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"ACCEPTED","is_paymented":true,"is_verified":false,"amount":150000,"receipt_number":"R-9"}"""));
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"SUCCESSFUL","paid_amount":150000,"currency":"IRR","id":42}"""));

            await gateway.SettleAsync(CancellationToken.None);

            var (_, result) = Assert.Single(_shop.Applied);
            Assert.Equal((PaymentStatus.Paid, "R-9"), (result.Status, result.TransactionId));
            Assert.Contains("R-9", server.Calls[1].Body);
            Assert.Empty(_store.Items);
        }

        [Theory]
        [InlineData("""{"status":"ACCEPTED","is_paymented":false,"is_verified":false,"amount":150000,"receipt_number":""}""")]
        [InlineData("""{"status":"FAILED","error_type":"INVALID_DATA"}""")]
        public async Task SettlingWaitsThenGivesUpOnAnUnpaidOrder(string answer)
        {
            var (gateway, server) = Create();
            Started();
            server.Answers.Enqueue((HttpStatusCode.OK, answer));
            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(_shop.Applied);

            _now = Now.AddHours(2);
            server.Answers.Enqueue((HttpStatusCode.OK, answer));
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

            _shop.Orders["SP-1"].Status = DigiShop.OrderStatus.Paid;
            _now = Now.AddMinutes(5);
            await gateway.SettleAsync(CancellationToken.None);
            Assert.Empty(_store.Items);

            var (down, _) = Create(fail: true);
            Started(ago: TimeSpan.FromHours(5));
            await down.SettleAsync(CancellationToken.None);
            Assert.Single(_store.Items);
            Assert.Empty(_shop.Applied);
        }

        private static PaymentRequest Request(decimal amount = 15000, string currency = "IRT", string name = "Sara")
            => new("SP-1", amount, currency, name, "sara@example.com", "https://shop.test/shop/pay/parspal/return?order=SP-1&key=k", "https://shop.test/notify", "https://shop.test");

        private static PaymentCallback Callback(string status = "100", string? receipt = "R-55", decimal amount = 15000, string currency = "IRT")
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["status"] = status, ["payment_id"] = "42", ["order_id"] = "SP-1" };
            if (receipt != null)
                values["receipt_number"] = receipt;
            return new PaymentCallback("SP-1", amount, currency, false, values);
        }

        [Fact]
        public async Task StartSendsRialsWithTheKeyAndRedirectsToTheLink()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"ACCEPTED","payment_id":42,"link":"https://pay.parspal.com/p/42"}"""));

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Equal("https://pay.parspal.com/p/42", start.RedirectUrl);
            var (url, body, key) = Assert.Single(server.Calls);
            Assert.Equal("https://api.parspal.com/v1/payment/request", url);
            Assert.Equal("live-key", key);
            using var json = JsonDocument.Parse(body);
            Assert.Equal(150000, json.RootElement.GetProperty("amount").GetInt64());
            Assert.Equal("IRR", json.RootElement.GetProperty("currency").GetString());
            Assert.Equal("SP-1", json.RootElement.GetProperty("order_id").GetString());
            Assert.Equal("Sara", json.RootElement.GetProperty("payer").GetProperty("name").GetString());
            Assert.Equal("https://shop.test/shop/pay/parspal/return?order=SP-1&key=k", json.RootElement.GetProperty("return_url").GetString());
        }

        [Fact]
        public async Task SandboxUsesTheSandboxHostAndTestKey()
        {
            var (gateway, server) = Create(sandbox: true, key: "");
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"ACCEPTED","payment_id":1,"link":"https://sandbox.parspal.com/p/1"}"""));

            await gateway.StartAsync(Request(name: " "), CancellationToken.None);

            Assert.Equal("https://sandbox.api.parspal.com/v1/payment/request", server.Calls[0].Url);
            Assert.Equal(ParsPalPayments.SandboxApiKey, server.Calls[0].ApiKey);
            Assert.Contains("\"name\":null", server.Calls[0].Body);
            Assert.Equal("parspal.nameSandbox", gateway.Name);
            Assert.True(gateway.IsAvailable(Request()));
        }

        [Fact]
        public void TheGatewayIsOfferedOnlyWhenItCanBeUsed()
        {
            Assert.True(Create().Gateway.IsAvailable(Request()));
            Assert.False(Create().Gateway.IsAvailable(Request(10, "USD")));
            Assert.False(Create().Gateway.IsAvailable(Request(9999, "IRT")));
            Assert.True(Create().Gateway.IsAvailable(Request(100000, "IRR")));
            Assert.False(Create(key: "").Gateway.IsAvailable(Request()));
            Assert.Equal("parspal.name", Create().Gateway.Name);
        }

        [Theory]
        [InlineData("""{"status":"FAILED","error_type":"INVALID_APIKEY","error_code":"-1","message":"bad key"}""", "INVALID_APIKEY")]
        [InlineData("""{"status":"ACCEPTED","payment_id":1,"link":"http://not-secure.test/p"}""", "ACCEPTED")]
        public async Task ARefusedOrUnsafeRequestFails(string answer, string expected)
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue((HttpStatusCode.BadRequest, answer));

            var start = await gateway.StartAsync(Request(), CancellationToken.None);

            Assert.Null(start.RedirectUrl);
            Assert.Equal(PaymentStatus.Failed, start.Result!.Status);
            Assert.Contains(expected, start.Result.Message);
        }

        [Fact]
        public async Task ASuccessfulVerifyIsPaidWithTheReceipt()
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue((HttpStatusCode.OK, """{"status":"SUCCESSFUL","paid_amount":150000,"currency":"IRR","id":42}"""));

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Paid, result.Status);
            Assert.Equal("R-55", result.TransactionId);
            Assert.Equal("https://api.parspal.com/v1/payment/verify", server.Calls[0].Url);
            using var json = JsonDocument.Parse(server.Calls[0].Body);
            Assert.Equal(150000, json.RootElement.GetProperty("amount").GetInt64());
            Assert.Equal("R-55", json.RootElement.GetProperty("receipt_number").GetString());
        }

        [Theory]
        [InlineData("""{"status":"VERIFIED"}""", "alreadyVerified")]
        [InlineData("""{"status":"AMOUNT_NOT_MATCH"}""", "mismatch")]
        [InlineData("""{"status":"FAILED","error_type":"INVALID_RECEIPT_NUMBER"}""", "INVALID_RECEIPT_NUMBER")]
        public async Task AnythingButSuccessfulFails(string answer, string expected)
        {
            var (gateway, server) = Create();
            server.Answers.Enqueue((HttpStatusCode.OK, answer));

            var result = await gateway.CompleteAsync(Callback(), CancellationToken.None);

            Assert.Equal(PaymentStatus.Failed, result.Status);
            Assert.Contains(expected, result.Message);
        }

        [Fact]
        public async Task ACancelledOrIncompleteReturnIsNotVerified()
        {
            var (gateway, server) = Create();

            Assert.Equal(PaymentStatus.Cancelled, (await gateway.CompleteAsync(Callback(status: "99"), CancellationToken.None)).Status);
            Assert.Equal(PaymentStatus.Failed, (await gateway.CompleteAsync(Callback(receipt: null), CancellationToken.None)).Status);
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
    }
}
