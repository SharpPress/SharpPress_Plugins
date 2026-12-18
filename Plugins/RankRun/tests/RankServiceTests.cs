using System.Net;
using DigiShop;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using SharpPress.Localization;
using Xunit;

namespace RankRun.Tests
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

    public sealed class MemoryRows : IRankRows
    {
        private int _next = 1;
        public List<RankProduct> Products { get; } = new();
        public List<RankDelivery> Deliveries { get; } = new();

        public Task<IReadOnlyList<RankProduct>> ProductsAsync() => Task.FromResult<IReadOnlyList<RankProduct>>(Products.ToList());
        public Task SaveAsync(RankProduct product) { if (product.Id == 0) product.Id = _next++; if (!Products.Contains(product)) Products.Add(product); return Task.CompletedTask; }
        public Task DeleteProductAsync(int id) { Products.RemoveAll(item => item.Id == id); return Task.CompletedTask; }
        public Task<IReadOnlyList<RankDelivery>> DeliveriesAsync() => Task.FromResult<IReadOnlyList<RankDelivery>>(Deliveries.ToList());
        public Task<IReadOnlyList<RankDelivery>> DeliveriesAsync(string orderNumber) => Task.FromResult<IReadOnlyList<RankDelivery>>(Deliveries.Where(item => item.OrderNumber == orderNumber).ToList());
        public Task<RankDelivery?> DeliveryAsync(int id) => Task.FromResult(Deliveries.FirstOrDefault(item => item.Id == id));
        public Task SaveAsync(RankDelivery delivery) { if (delivery.Id == 0) delivery.Id = _next++; if (!Deliveries.Contains(delivery)) Deliveries.Add(delivery); return Task.CompletedTask; }
    }

    public sealed class FakeServers : IGameServers
    {
        public List<(string Server, string Command)> Sent { get; } = new();
        public Queue<SendResult> Answers { get; } = new();
        public List<GameServer> List { get; } = new() { new GameServer("1a85a183", "Survival") };
        public bool Throw { get; set; }

        public Task<IReadOnlyList<GameServer>> ServersAsync(CancellationToken cancellationToken)
            => Throw ? throw new HttpRequestException("down") : Task.FromResult<IReadOnlyList<GameServer>>(List);

        public Task<SendResult> SendAsync(string server, string command, CancellationToken cancellationToken)
        {
            var answer = Answers.Count > 0 ? Answers.Dequeue() : new SendResult(SendOutcome.Sent);
            if (answer.Outcome == SendOutcome.Sent)
                Sent.Add((server, command));
            return Task.FromResult(answer);
        }
    }

    public sealed class Shop : IShop
    {
        public Dictionary<string, ShopOrder> Orders { get; } = new();
        public Dictionary<int, List<ShopOrderItem>> Items { get; } = new();
        public Dictionary<string, Dictionary<string, string>> Fields { get; } = new();
        public string Currency => "IRT";
        public string FormatMoney(decimal amount) => amount.ToString();
        public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult(Orders.GetValueOrDefault(number));
        public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(Items.GetValueOrDefault(orderId) ?? new List<ShopOrderItem>());
        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) => Task.FromResult(true);
        public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, string>> OrderFieldsAsync(string orderNumber) => Task.FromResult<IReadOnlyDictionary<string, string>>(Fields.GetValueOrDefault(orderNumber) ?? new Dictionary<string, string>());
    }

    public class RankServiceTests
    {
        private readonly MemoryRows _rows = new();
        private readonly FakeServers _servers = new();
        private readonly Shop _shop = new();
        private readonly List<IReadOnlyList<int>> _synced = new();
        private readonly List<string> _log = new();
        private DateTime _now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        public RankServiceTests()
        {
            _shop.Orders["A1"] = new ShopOrder { Id = 10, Number = "A1", Status = OrderStatus.Paid };
            _shop.Items[10] = new List<ShopOrderItem> { new() { OrderId = 10, ProductId = 5, Name = "VIP", Quantity = 1 }, new() { OrderId = 10, ProductId = 6, Name = "Mug", Quantity = 1 } };
            _shop.Fields["A1"] = new Dictionary<string, string> { ["player"] = "Steve_1" };
        }

        private RankService Service() => new(_rows, _servers, () => _shop, new Text(), () => _now, _log.Add, ids => { _synced.Add(ids); return Task.CompletedTask; });

        private async Task<RankService> WithVip(int days = 0)
        {
            var service = Service();
            Assert.Null(await service.SaveProductAsync(5, "1a85a183", "Survival", "/lp user {player} parent add vip\n# note\n\nsay thanks {player} for {order}", "lp user {player} parent remove vip", days, "lp user {player} parent remove vip"));
            return service;
        }

        [Theory]
        [InlineData("Steve_1", true)]
        [InlineData("a.b-c", true)]
        [InlineData("", false)]
        [InlineData("Steve; op me", false)]
        [InlineData("x\nop me", false)]
        [InlineData("ThisNameIsWayTooLongForAnyGameServer", false)]
        [InlineData(null, false)]
        public void Only_safe_player_names_are_used(string? name, bool safe) => Assert.Equal(safe, RankService.IsSafePlayer(name));

        private static async Task Change(RankService service, string number, OrderStatus status)
        {
            await service.StatusChangedAsync(number, status);
            if (service.Background is { } background)
                await background;
        }

        [Fact]
        public void Commands_are_rendered()
        {
            var lines = RankService.Render(" /give {PLAYER} diamond {quantity}\r\n#skip\n\n say {product} {order} ", "Alex", "A1", "Big\nPack", 3);

            Assert.Equal(new[] { "give Alex diamond 3", "say Big Pack A1" }, lines);
            Assert.Equal(6, RankService.Repeat(lines, 3).Count);
            Assert.Equal(RankService.MaxLinesPerDelivery, RankService.Repeat(Enumerable.Repeat("x", 150).ToList(), 5).Count);
        }

        [Fact]
        public async Task Saving_validates_and_syncs_the_player_field()
        {
            var service = Service();

            Assert.Equal("rankrun.error.server", await service.SaveProductAsync(5, "", "", "say hi", "", 0, ""));
            Assert.Equal("rankrun.error.server", await service.SaveProductAsync(5, "bad id!", "", "say hi", "", 0, ""));
            Assert.Equal("rankrun.error.commands", await service.SaveProductAsync(5, "1a85a183", "", "", "remove", 0, ""));
            Assert.Null(await service.SaveProductAsync(5, "1a85a183", "Survival", "say hi", "", 99999, ""));
            Assert.Equal(3650, _rows.Products.Single().Days);
            Assert.Equal(new[] { 5 }, _synced.Last());

            Assert.Null(await service.SaveProductAsync(5, "", "", "", "", 0, ""));
            Assert.Empty(_rows.Products);
            Assert.Empty(_synced.Last());
        }

        [Fact]
        public async Task Paid_order_runs_commands_for_rank_products_only()
        {
            var service = await WithVip();

            await Change(service,"A1", OrderStatus.Paid);

            Assert.Equal(new[] { ("1a85a183", "lp user Steve_1 parent add vip"), ("1a85a183", "say thanks Steve_1 for A1") }, _servers.Sent);
            var grant = Assert.Single(_rows.Deliveries);
            Assert.Equal((DeliveryStatus.Done, 2, DeliveryKind.Grant), (grant.Status, grant.Done, grant.Kind));
            Assert.Null(grant.ExpiresAt);
        }

        [Fact]
        public async Task Grants_are_made_once_even_when_status_moves_on()
        {
            var service = await WithVip();

            await Change(service,"A1", OrderStatus.Paid);
            await Change(service,"A1", OrderStatus.Completed);

            Assert.Single(_rows.Deliveries);
            Assert.Equal(2, _servers.Sent.Count);
        }

        [Fact]
        public async Task Quantity_repeats_the_commands()
        {
            _shop.Items[10][0].Quantity = 2;
            var service = await WithVip();

            await Change(service,"A1", OrderStatus.Paid);

            Assert.Equal(4, _servers.Sent.Count);
            Assert.Equal(2, _rows.Deliveries.Single().Quantity);
        }

        [Fact]
        public async Task Unsafe_player_fails_without_sending()
        {
            _shop.Fields["A1"]["player"] = "Steve; op Steve";
            var service = await WithVip();

            await Change(service,"A1", OrderStatus.Paid);

            Assert.Empty(_servers.Sent);
            var grant = Assert.Single(_rows.Deliveries);
            Assert.Equal(DeliveryStatus.Failed, grant.Status);
            Assert.Equal(string.Empty, grant.Commands);
            Assert.False(await service.RunAgainAsync(grant.Id));
        }

        [Fact]
        public async Task Offline_server_is_retried_and_resumes_where_it_stopped()
        {
            var service = await WithVip();
            _servers.Answers.Enqueue(new SendResult(SendOutcome.Sent));
            _servers.Answers.Enqueue(new SendResult(SendOutcome.Retry, "400 Server must be running"));

            await Change(service,"A1", OrderStatus.Paid);
            var grant = _rows.Deliveries.Single();
            Assert.Equal((DeliveryStatus.Pending, 1), (grant.Status, grant.Done));
            Assert.Equal(_now + RankService.RetryEvery, grant.NextAt);

            await service.RunDueAsync(CancellationToken.None);
            Assert.Single(_servers.Sent);

            _now += TimeSpan.FromMinutes(2);
            await service.RunDueAsync(CancellationToken.None);
            Assert.Equal(DeliveryStatus.Done, grant.Status);
            Assert.Equal(new[] { "lp user Steve_1 parent add vip", "say thanks Steve_1 for A1" }, _servers.Sent.Select(item => item.Command));
        }

        [Fact]
        public async Task Retries_give_up_after_a_day_and_bad_answers_fail_at_once()
        {
            var service = await WithVip();
            _servers.Answers.Enqueue(new SendResult(SendOutcome.Retry, "offline"));
            await Change(service,"A1", OrderStatus.Paid);

            _now += RankService.GiveUpAfter;
            _servers.Answers.Enqueue(new SendResult(SendOutcome.Retry, "offline"));
            await service.RunDueAsync(CancellationToken.None);
            Assert.Equal(DeliveryStatus.Failed, _rows.Deliveries.Single().Status);

            _servers.Answers.Enqueue(new SendResult(SendOutcome.Fail, "403 forbidden"));
            Assert.True(await service.RunAgainAsync(_rows.Deliveries.Single().Id));
            Assert.Equal(("403 forbidden", DeliveryStatus.Failed), (_rows.Deliveries.Single().LastError, _rows.Deliveries.Single().Status));

            Assert.True(await service.RunAgainAsync(_rows.Deliveries.Single().Id));
            Assert.Equal(DeliveryStatus.Done, _rows.Deliveries.Single().Status);
            Assert.False(await service.RunAgainAsync(_rows.Deliveries.Single().Id));
        }

        [Fact]
        public async Task Refund_runs_undo_commands_for_delivered_ranks()
        {
            var service = await WithVip(30);
            await Change(service,"A1", OrderStatus.Paid);
            _servers.Sent.Clear();

            await Change(service,"A1", OrderStatus.Refunded);

            Assert.Equal(new[] { "lp user Steve_1 parent remove vip" }, _servers.Sent.Select(item => item.Command));
            Assert.True(_rows.Deliveries.First().Closed);
            Assert.Equal(DeliveryKind.Undo, _rows.Deliveries.Last().Kind);

            _now += TimeSpan.FromDays(31);
            _servers.Sent.Clear();
            await service.RunDueAsync(CancellationToken.None);
            Assert.Empty(_servers.Sent);

            await Change(service,"A1", OrderStatus.Cancelled);
            Assert.Equal(2, _rows.Deliveries.Count);
        }

        [Fact]
        public async Task Cancel_before_delivery_just_stops_it()
        {
            var service = await WithVip();
            _servers.Answers.Enqueue(new SendResult(SendOutcome.Retry, "offline"));
            await Change(service,"A1", OrderStatus.Paid);

            await Change(service,"A1", OrderStatus.Cancelled);

            var grant = Assert.Single(_rows.Deliveries);
            Assert.Equal(DeliveryStatus.Cancelled, grant.Status);
            Assert.Empty(_servers.Sent);
        }

        [Fact]
        public async Task Timed_ranks_run_expire_commands()
        {
            var service = await WithVip(30);
            await Change(service,"A1", OrderStatus.Paid);
            var grant = _rows.Deliveries.Single();
            Assert.Equal(_now.AddDays(30), grant.ExpiresAt);
            _servers.Sent.Clear();

            _now = _now.AddDays(29);
            await service.RunDueAsync(CancellationToken.None);
            Assert.Empty(_servers.Sent);

            _now = _now.AddDays(2);
            await service.RunDueAsync(CancellationToken.None);
            await service.RunDueAsync(CancellationToken.None);

            Assert.Equal(new[] { "lp user Steve_1 parent remove vip" }, _servers.Sent.Select(item => item.Command));
            Assert.True(grant.Closed);
            Assert.Equal(DeliveryKind.Expire, _rows.Deliveries.Last().Kind);
        }

        [Fact]
        public async Task Admin_cancel_and_order_page()
        {
            var service = await WithVip(30);
            Assert.Equal(string.Empty, await service.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]));

            _servers.Answers.Enqueue(new SendResult(SendOutcome.Retry, "offline"));
            await Change(service,"A1", OrderStatus.Paid);
            Assert.Contains("rankrun.order.waiting", await service.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]));

            var id = _rows.Deliveries.Single().Id;
            Assert.True(await service.CancelAsync(id));
            Assert.False(await service.CancelAsync(id));
            Assert.False(await service.CancelAsync(999));
            Assert.Contains("rankrun.order.cancelled", await service.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]));

            Assert.True(await service.RunAgainAsync(id));
            var html = await service.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]);
            Assert.Contains("rankrun.order.done.grant", html);
            Assert.Contains("rankrun.order.until", html);
        }

        [Fact]
        public async Task Unknown_orders_and_plain_products_do_nothing()
        {
            var service = await WithVip();
            await Change(service,"nope", OrderStatus.Paid);
            _shop.Items[10].RemoveAt(0);
            await Change(service,"A1", OrderStatus.Paid);

            Assert.Empty(_rows.Deliveries);
        }

        [Fact]
        public async Task Editor_lists_servers_and_saves_the_form()
        {
            var service = Service();
            var editor = new RankEditor(service, new Text(), () => _now);

            var html = await editor.HtmlAsync(new Product { Id = 5 });
            Assert.Contains("value=\"1a85a183\"", html);
            Assert.Equal("rankrun", editor.Key);

            Assert.Null(await editor.SaveAsync(new Product { Id = 5 }, new FormCollection(new Dictionary<string, StringValues>())));
            Assert.Empty(_rows.Products);

            var form = new FormCollection(new Dictionary<string, StringValues>
            {
                ["rankrunServer"] = "1a85a183",
                ["rankrunCommands"] = "say hi {player}",
                ["rankrunUndo"] = "",
                ["rankrunDays"] = "7",
                ["rankrunExpire"] = "say bye"
            });
            Assert.Null(await editor.SaveAsync(new Product { Id = 5 }, form));
            Assert.Equal(("Survival", 7), (_rows.Products.Single().ServerName, _rows.Products.Single().Days));
            Assert.Contains("selected", await editor.HtmlAsync(new Product { Id = 5 }));
        }

        [Fact]
        public async Task Editor_falls_back_to_a_text_box_when_pufferland_is_down()
        {
            _servers.Throw = true;
            var editor = new RankEditor(Service(), new Text(), () => _now);

            var html = await editor.HtmlAsync(new Product());

            Assert.Contains("<input id=\"rr-server\"", html);
            Assert.Contains("rankrun.editor.serversFailed", html);
        }
    }

    public sealed class FakeHttp : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> Bodies { get; } = new();
        public Queue<HttpResponseMessage> Responses { get; } = new();
        public bool Fail { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Fail)
                throw new HttpRequestException("no route");
            Requests.Add(request);
            Bodies.Add(request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return Responses.Dequeue();
        }
    }

    public class PufferlandClientTests
    {
        private readonly FakeHttp _http = new();
        private readonly RankRunSettings _settings = new() { ApiKey = "ptlc_test" };

        private PufferlandClient Client() => new(new HttpClient(_http), () => _settings);

        private static HttpResponseMessage Answer(HttpStatusCode code, string body = "") => new(code) { Content = new StringContent(body) };

        [Fact]
        public async Task Sends_the_command_with_the_key()
        {
            _http.Responses.Enqueue(Answer(HttpStatusCode.NoContent));

            var result = await Client().SendAsync("1a85a183", "say hi", CancellationToken.None);

            Assert.Equal(SendOutcome.Sent, result.Outcome);
            Assert.Equal("https://pufferland.ir/api/client/servers/1a85a183/command", _http.Requests[0].RequestUri!.ToString());
            Assert.Equal("Bearer ptlc_test", _http.Requests[0].Headers.Authorization!.ToString());
            Assert.Equal("{\"command\":\"say hi\"}", _http.Bodies[0]);
            Assert.Equal(20, _http.Requests[0].Content!.Headers.ContentLength);
        }

        [Theory]
        [InlineData(HttpStatusCode.BadRequest, SendOutcome.Retry)]
        [InlineData(HttpStatusCode.Conflict, SendOutcome.Retry)]
        [InlineData(HttpStatusCode.BadGateway, SendOutcome.Retry)]
        [InlineData(HttpStatusCode.Unauthorized, SendOutcome.Fail)]
        [InlineData(HttpStatusCode.Forbidden, SendOutcome.Fail)]
        [InlineData(HttpStatusCode.NotFound, SendOutcome.Fail)]
        [InlineData(HttpStatusCode.UnprocessableEntity, SendOutcome.Fail)]
        public async Task Answers_are_sorted_into_retry_and_fail(HttpStatusCode code, SendOutcome outcome)
        {
            _http.Responses.Enqueue(Answer(code, "{\"errors\":[{\"code\":\"X\",\"status\":\"400\",\"detail\":\"Server must be running to send commands.\"}]}"));

            var result = await Client().SendAsync("1a85a183", "say hi", CancellationToken.None);

            Assert.Equal(outcome, result.Outcome);
            Assert.Contains("Server must be running", result.Message);
        }

        [Fact]
        public async Task Network_errors_are_retried()
        {
            _http.Fail = true;

            Assert.Equal(SendOutcome.Retry, (await Client().SendAsync("1a85a183", "say hi", CancellationToken.None)).Outcome);
        }

        [Fact]
        public async Task Lists_servers_across_pages_and_uses_a_custom_address()
        {
            _settings.ApiAddress = "http://127.0.0.1:5999/api/client/";
            _http.Responses.Enqueue(Answer(HttpStatusCode.OK, "{\"object\":\"list\",\"data\":[{\"object\":\"server\",\"attributes\":{\"identifier\":\"aaaa1111\",\"name\":\"Lobby\"}}],\"meta\":{\"pagination\":{\"total_pages\":2}}}"));
            _http.Responses.Enqueue(Answer(HttpStatusCode.OK, "{\"object\":\"list\",\"data\":[{\"object\":\"server\",\"attributes\":{\"identifier\":\"bbbb2222\"}}],\"meta\":{\"pagination\":{\"total_pages\":2}}}"));

            var servers = await Client().ServersAsync(CancellationToken.None);

            Assert.Equal(new[] { new GameServer("aaaa1111", "Lobby"), new GameServer("bbbb2222", "bbbb2222") }, servers);
            Assert.StartsWith("http://127.0.0.1:5999/api/client?per_page=100&page=1", _http.Requests[0].RequestUri!.ToString());
        }

        [Fact]
        public async Task No_key_lists_nothing_and_a_bad_address_falls_back()
        {
            _settings.ApiKey = " ";
            Assert.Empty(await Client().ServersAsync(CancellationToken.None));

            _settings.ApiKey = "k";
            _settings.ApiAddress = "ftp://nope";
            _http.Responses.Enqueue(Answer(HttpStatusCode.NoContent));
            await Client().SendAsync("s", "c", CancellationToken.None);
            Assert.StartsWith(PufferlandClient.DefaultAddress, _http.Requests[0].RequestUri!.ToString());
        }

        [Fact]
        public void Detail_reads_errors_or_cuts_text()
        {
            Assert.Equal("oops", PufferlandClient.Detail("{\"errors\":[{\"detail\":\"oops\"}]}"));
            Assert.Equal(200, PufferlandClient.Detail(new string('x', 300)).Length);
        }
    }
}
