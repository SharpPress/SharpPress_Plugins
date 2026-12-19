using System.Net;
using DigiShop;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using SharpPress.Plugins;
using Xunit;

namespace RankRun.Tests
{
    public sealed class MemorySettings : IPluginSettings
    {
        public RankRunSettings Value { get; set; } = new();
        public int Saves { get; private set; }
        public T Get<T>() where T : class, new() => (Value as T)!;
        public void Save<T>(T value) where T : class { Value = (value as RankRunSettings)!; Saves++; }
        public void Expose<T>(string title) where T : class, new() { }
        public void Setup(params string[] properties) { }
        public void SetupPage(ISetupPage page) { }
    }

    public sealed class CatalogShop : IShop
    {
        public List<Product> Products { get; } = new();
        public List<ShopCategory> Categories { get; } = new() { new ShopCategory { Id = 1, Slug = "ranks", Name = "Ranks" }, new ShopCategory { Id = 2, Slug = "items", Name = "Items" } };
        public bool Refuse { get; set; }
        public string Currency { get; set; } = "IRT";
        public string FormatMoney(decimal amount) => amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult<ShopOrder?>(null);
        public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(new List<ShopOrderItem>());
        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) => Task.FromResult(true);
        public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status) => Task.FromResult(true);
        public Task<IReadOnlyList<Product>> ProductsAsync() => Task.FromResult<IReadOnlyList<Product>>(Products.ToList());
        public Task<IReadOnlyList<ShopCategory>> CategoriesAsync() => Task.FromResult<IReadOnlyList<ShopCategory>>(Categories);
        public Task<Product?> SaveProductAsync(Product product)
        {
            if (Refuse)
                return Task.FromResult<Product?>(null);
            if (product.Id == 0)
            {
                product.Id = Products.Count + 100;
                Products.Add(product);
            }
            return Task.FromResult<Product?>(product);
        }
    }

    public class SetupStepsTests
    {
        private readonly MemoryRows _rows = new();
        private readonly FakeServers _servers = new();
        private readonly CatalogShop _shop = new();
        private readonly MemorySettings _settings = new();
        private int _forgotten;

        private RankService Service() => new(_rows, _servers, () => _shop, new Text(), () => DateTime.UtcNow, _ => { }, _ => Task.CompletedTask);

        private static SetupPageRequest Request(params (string Key, string Value)[] values)
        {
            var form = values.Length == 0 ? null : new FormCollection(values.GroupBy(value => value.Key).ToDictionary(group => group.Key, group => new StringValues(group.Select(value => value.Value).ToArray())));
            return new SetupPageRequest(new DefaultHttpContext(), form, Array.Empty<string>());
        }

        private ConnectStep Connect(RankService service) => new(_settings, service, new Text(), () => _forgotten++);

        [Fact]
        public async Task ConnectStepChecksTheKeyAndPicksAServer()
        {
            var service = Service();
            var step = Connect(service);
            Assert.Equal("connect", step.Key);
            Assert.Equal("rankrun.setup.connect.title", step.Title);
            Assert.True(((ISetupPage)step).Needed);

            var html = await step.HtmlAsync(Request());
            Assert.Contains("name=\"rrKey\"", html);
            Assert.DoesNotContain("rrServer", html);
            Assert.Equal("rankrun.setup.connect.needKey", Assert.Single(await step.SaveAsync(Request(("rrKey", " ")))));

            Assert.Empty(await step.SaveAsync(Request(("rrKey", "ptlc_abc"), (ISetupPage.StayField, "1"))));
            Assert.Equal("ptlc_abc", _settings.Value.ApiKey);
            Assert.Equal(1, _forgotten);
            html = await step.HtmlAsync(Request());
            Assert.Contains("value=\"1a85a183\" checked", html);
            Assert.Contains("rankrun.setup.connect.keySaved", html);

            _servers.List.Add(new GameServer("bb22cc33", "Creative"));
            html = await step.HtmlAsync(Request(("rrServer", "bb22cc33")));
            Assert.Contains("value=\"bb22cc33\" checked", html);
            Assert.Equal("rankrun.setup.connect.pickOne", Assert.Single(await step.SaveAsync(Request(("rrServer", "nope")))));

            await service.ImportAsync(7, string.Empty, string.Empty, "say hi", string.Empty, 0, string.Empty);
            Assert.Empty(await step.SaveAsync(Request(("rrServer", "bb22cc33"))));
            Assert.Equal("bb22cc33", _settings.Value.DefaultServer);
            Assert.Equal("Creative", _settings.Value.DefaultServerName);
            Assert.Equal("bb22cc33", Assert.Single(_rows.Products).Server);

            _servers.List.Clear();
            Assert.Contains("rankrun.setup.connect.none", await step.HtmlAsync(Request()));
            Assert.Equal("rankrun.setup.connect.none", Assert.Single(await step.SaveAsync(Request())));

            _servers.Throw = true;
            Assert.Contains("rankrun.setup.connect.unreachable", await step.HtmlAsync(Request()));
            Assert.Equal("rankrun.setup.connect.unreachable", Assert.Single(await step.SaveAsync(Request())));
        }

        [Fact]
        public async Task KeyCheckTellsRejectedKeysApart()
        {
            var rejected = new RejectingServers(HttpStatusCode.Unauthorized);
            Assert.Equal(KeyCheck.Rejected, (await SetupHtml.CheckAsync(rejected, "k")).Result);
            Assert.Equal(KeyCheck.Unreachable, (await SetupHtml.CheckAsync(new RejectingServers(HttpStatusCode.BadGateway), "k")).Result);
            Assert.Equal(KeyCheck.NoKey, (await SetupHtml.CheckAsync(rejected, " ")).Result);

            _settings.Value.ApiKey = "bad";
            var step = new ConnectStep(_settings, new RankService(_rows, rejected, () => _shop, new Text(), () => DateTime.UtcNow, _ => { }, _ => Task.CompletedTask), new Text(), () => { });
            Assert.Contains("rankrun.setup.connect.rejected", await step.HtmlAsync(Request()));
            Assert.Equal("rankrun.setup.connect.rejected", Assert.Single(await step.SaveAsync(Request())));
        }

        private sealed class RejectingServers : IGameServers
        {
            private readonly HttpStatusCode _status;
            public RejectingServers(HttpStatusCode status) => _status = status;
            public Task<IReadOnlyList<GameServer>> ServersAsync(CancellationToken cancellationToken) => throw new HttpRequestException("no", null, _status);
            public Task<SendResult> SendAsync(string server, string command, CancellationToken cancellationToken) => Task.FromResult(new SendResult(SendOutcome.Fail));
        }

        [Fact]
        public async Task RanksStepOffersDefaultsAndCreatesProducts()
        {
            var service = Service();
            var step = new RanksStep(_settings, service, () => _shop, new Text());
            Assert.Equal("ranks", step.Key);
            var html = await step.HtmlAsync(Request());
            Assert.Contains("rankrun.setup.ranks.noServer", html);
            Assert.Contains("value=\"50000\"", html);
            Assert.Contains("rrName_2", html);
            Assert.Equal("500000", step.Defaults("IRR")[0].Price);
            Assert.Equal("5", step.Defaults("USD")[0].Price);

            Assert.Equal("rankrun.setup.ranks.needServer", Assert.Single(await step.SaveAsync(Request(("rrName_0", "VIP"), ("rrPrice_0", "10"), ("rrDays_0", "30"), ("rrCommands_0", "lp user {player} parent add vip"), ("rrKeep_0", "1")))));
            Assert.Empty(await step.SaveAsync(Request(("rrName_0", "Unticked"))));

            _settings.Value.DefaultServer = "1a85a183";
            _settings.Value.DefaultServerName = "Survival";
            var errors = await step.SaveAsync(Request(("rrName_0", ""), ("rrPrice_0", "x"), ("rrDays_0", "9999"), ("rrCommands_0", " "), ("rrKeep_0", "1")));
            Assert.Equal(new[] { "rankrun.setup.ranks.needName", "rankrun.setup.ranks.badPrice", "rankrun.setup.ranks.badDays", "rankrun.setup.ranks.needCommands" }, errors);
            html = await step.HtmlAsync(new SetupPageRequest(new DefaultHttpContext(), Request(("rrName_0", "Kept"), ("rrPrice_0", "x")).Form, errors));
            Assert.Contains("value=\"Kept\"", html);
            Assert.Contains("rankrun.setup.ranks.server", html);

            Assert.Empty(await step.SaveAsync(Request(("rrName_0", "VIP"), ("rrPrice_0", "10"), ("rrDays_0", "30"), ("rrCommands_0", "lp user {player} parent add vip"), ("rrKeep_0", "1"),
                ("rrName_1", "Skipped"), ("rrPrice_1", "1"), ("rrCommands_1", "x"))));
            var product = Assert.Single(_shop.Products);
            Assert.Equal("VIP", product.Name);
            Assert.True(product.IsActive);
            Assert.False(product.RequiresShipping);
            Assert.Equal(1, product.CategoryId);
            var rank = Assert.Single(_rows.Products);
            Assert.Equal("1a85a183", rank.Server);
            Assert.Equal("lp user {player} parent remove vip", rank.UndoCommands);
            Assert.Equal(rank.UndoCommands, rank.ExpireCommands);
            Assert.Equal(30, rank.Days);

            _shop.Refuse = true;
            Assert.Equal("rankrun.setup.ranks.saveFailed", Assert.Single(await step.SaveAsync(Request(("rrName_0", "MVP"), ("rrPrice_0", "1"), ("rrCommands_0", "x"), ("rrKeep_0", "1")))));
            Assert.Equal("rankrun.setup.ranks.noShop", Assert.Single(await new RanksStep(_settings, service, () => null, new Text()).SaveAsync(Request())));
            Assert.Contains("rankrun.setup.ranks.noShop", await new RanksStep(_settings, service, () => null, new Text()).HtmlAsync(Request()));
        }

        [Fact]
        public async Task RanksStepEditsTemplateDraftsAndPublishesKits()
        {
            var service = Service();
            _shop.Products.Add(new Product { Id = 1, Name = "VIP", Slug = "vip", CategoryId = 1, Price = 50000, IsActive = false });
            _shop.Products.Add(new Product { Id = 2, Name = "Kit", Slug = "kit", CategoryId = 2, Price = 9, IsActive = false });
            _shop.Products.Add(new Product { Id = 3, Name = "Plain", Slug = "plain", CategoryId = 2, Price = 9, IsActive = false });
            await service.ImportAsync(1, string.Empty, string.Empty, "lp user {player} parent add vip", string.Empty, 30, string.Empty);
            await service.ImportAsync(2, string.Empty, string.Empty, "give {player} minecraft:bread 1", string.Empty, 0, string.Empty);
            await service.ImportAsync(9, string.Empty, string.Empty, " ", string.Empty, 0, string.Empty);
            _settings.Value.DefaultServer = "1a85a183";

            var step = new RanksStep(_settings, service, () => _shop, new Text());
            var html = await step.HtmlAsync(Request());
            Assert.Contains("rrId_0\" value=\"1\"", html);
            Assert.DoesNotContain("rrName_1", html);
            Assert.Contains("name=\"rrKit\" value=\"2\" checked", html);
            Assert.DoesNotContain("value=\"3\"", html);

            Assert.Empty(await step.SaveAsync(Request(("rrId_0", "1"), ("rrName_0", "VIP+"), ("rrPrice_0", "60000"), ("rrDays_0", ""), ("rrCommands_0", "lp user {player} parent add vip"), ("rrKeep_0", "1"), ("rrKit", "2"), ("rrKit", "3"), ("rrKit", "x"))));
            Assert.Equal("VIP+", _shop.Products[0].Name);
            Assert.True(_shop.Products[0].IsActive);
            Assert.True(_shop.Products[1].IsActive);
            Assert.False(_shop.Products[2].IsActive);
            Assert.All(_rows.Products, row => Assert.Equal("1a85a183", row.Server));
            Assert.Equal(0, (await service.ProductAsync(1))!.Days);
        }

        [Theory]
        [InlineData("lp user {player} parent add vip", "lp user {player} parent remove vip")]
        [InlineData("lp user {player} parent set mvp\n# note\nsay hi", "lp user {player} parent remove mvp")]
        [InlineData("lp user {player} permission set fly.use true", "lp user {player} permission unset fly.use")]
        [InlineData("give {player} minecraft:diamond 1", "")]
        public void UndoIsMadeFromGiveCommands(string commands, string undo)
            => Assert.Equal(undo, RankService.UndoOf(commands));
    }
}
