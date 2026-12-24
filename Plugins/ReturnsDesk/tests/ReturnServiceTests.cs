using DigiShop;
using DigiShop.Tests;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ReturnsDesk.Tests
{
    public class ReturnServiceTests
    {
        private const string Reason = "returnsdesk.reason.damaged";

        private readonly FakeShop _shop = new();
        private readonly ReturnSettings _settings = new();
        private readonly ReturnService _returns;
        private DateTime _now = DateTime.UtcNow;

        public ReturnServiceTests()
            => _returns = new ReturnService(new MemoryDatabase(), new KeyText(), () => _settings, () => _shop, _ => "", () => _now);

        private ShopOrder Order(OrderStatus status = OrderStatus.Completed, decimal discount = 0m) => _shop.Order("N1", "sara", status, discount, (1, 2, 100m), (2, 1, 50m));

        private static Dictionary<int, int> Pick(params (int Id, int Quantity)[] items) => items.ToDictionary(item => item.Id, item => item.Quantity);

        private async Task<int> Ask(ShopOrder order, params (int, int)[] items)
        {
            Assert.Equal("sent", await _returns.RequestAsync(order, Pick(items), Reason, "note"));
            return (await _returns.ForOrderAsync(order.Number))[0].Id;
        }

        [Fact]
        public async Task ItemsCannotBeReturnedTwice()
        {
            var order = Order();
            await Ask(order, (1, 1));
            Assert.Equal("tooMany", await _returns.RequestAsync(order, Pick((1, 2)), Reason, ""));
            var second = await Ask(order, (1, 1), (2, 1));
            Assert.Equal("closed", await _returns.RequestAsync(order, Pick((1, 1)), Reason, ""));

            Assert.Equal("cancelled", await _returns.CancelAsync(order, second));
            Assert.Equal(2, (await _returns.ReturnableAsync(order, _shop.Items)).Count);
        }

        [Fact]
        public async Task ManyRequestsAtOnceCannotTakeMoreThanWasBought()
        {
            var order = Order();
            var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => _returns.RequestAsync(order, Pick((1, 1)), Reason, ""))));
            Assert.Equal(2, results.Count(result => result == "sent"));
        }

        [Theory]
        [InlineData(OrderStatus.Pending)]
        [InlineData(OrderStatus.Paid)]
        [InlineData(OrderStatus.Cancelled)]
        [InlineData(OrderStatus.Refunded)]
        public async Task OnlySentOrdersCanBeReturned(OrderStatus status)
            => Assert.Equal("closed", await _returns.RequestAsync(Order(status), Pick((1, 1)), Reason, ""));

        [Fact]
        public async Task BadInputIsRefused()
        {
            var order = Order();
            Assert.Equal("nothing", await _returns.RequestAsync(order, Pick(), Reason, ""));
            Assert.Equal("noReason", await _returns.RequestAsync(order, Pick((1, 1)), "made up", ""));
            Assert.Equal("tooMany", await _returns.RequestAsync(order, Pick((99, 1)), Reason, ""));
            Assert.Empty(_shop.OwnerMails);
        }

        [Fact]
        public async Task TheTimeLimitStartsWhenTheOrderIsSent()
        {
            var order = Order();
            order.PaidAt = _now.AddDays(-30);
            Assert.Empty(await _returns.ReturnableAsync(order, _shop.Items));
            await _returns.StatusChangedAsync("N1", OrderStatus.Shipped);
            Assert.NotEmpty(await _returns.ReturnableAsync(order, _shop.Items));
            _now = _now.AddDays(13);
            await _returns.StatusChangedAsync("N1", OrderStatus.Completed);
            _now = _now.AddDays(13);
            Assert.NotEmpty(await _returns.ReturnableAsync(order, _shop.Items));
            _now = _now.AddDays(2);
            Assert.Empty(await _returns.ReturnableAsync(order, _shop.Items));
            _settings.DaysToReturn = 0;
            Assert.NotEmpty(await _returns.ReturnableAsync(order, _shop.Items));
        }

        [Fact]
        public async Task DigitalProductsAreLeftOut()
        {
            _shop.Catalog.Add(new Product { Id = 2, RequiresShipping = false });
            Assert.Equal(1, Assert.Single(await _returns.ReturnableAsync(Order(), _shop.Items)).Item.ProductId);
        }

        [Fact]
        public async Task AFullReturnCanRefundTheOrder()
        {
            var order = Order(discount: 25m);
            var id = await Ask(order, (1, 2), (2, 1));
            Assert.Equal(225m, (await _returns.LinesAsync(id)).Sum(line => line.Worth));
            Assert.Equal("missing", await _returns.MoveAsync(id, ReturnState.Refunded, "", true, "admin"));
            Assert.Null(await _returns.MoveAsync(id, ReturnState.Approved, "", false, "admin"));
            Assert.Null(await _returns.MoveAsync(id, ReturnState.Received, "", false, "admin"));
            Assert.Empty(_shop.Changes);
            Assert.Null(await _returns.MoveAsync(id, ReturnState.Refunded, "", true, "admin"));

            Assert.Equal(("N1", OrderStatus.Refunded), Assert.Single(_shop.Changes));
            Assert.Equal(3, _shop.CustomerMails.Count);
            Assert.Empty(ReturnService.NextStates(ReturnState.Refunded));
        }

        [Fact]
        public async Task APartReturnNeverRefundsTheWholeOrder()
        {
            var id = await Ask(Order(), (1, 1));
            await _returns.MoveAsync(id, ReturnState.Approved, "", false, "admin");
            await _returns.MoveAsync(id, ReturnState.Received, "", false, "admin");
            Assert.Equal("refund", await _returns.MoveAsync(id, ReturnState.Refunded, "", true, "admin"));
            Assert.Null(await _returns.MoveAsync(id, ReturnState.Refunded, "", false, "admin"));
            Assert.Empty(_shop.Changes);
        }

        [Fact]
        public async Task ARejectedReturnCannotComeBackWhenItsItemsWereUsed()
        {
            var order = Order();
            var first = await Ask(order, (2, 1));
            await _returns.MoveAsync(first, ReturnState.Rejected, "no", false, "admin");
            await Ask(order, (2, 1));
            Assert.Equal("taken", await _returns.MoveAsync(first, ReturnState.Approved, "", false, "admin"));
        }

        [Fact]
        public async Task ACustomerCannotCancelAnotherOrdersReturn()
        {
            var id = await Ask(Order(), (1, 1));
            Assert.Equal("missing", await _returns.CancelAsync(new ShopOrder { Number = "N2" }, id));
            await _returns.MoveAsync(id, ReturnState.Approved, "", false, "admin");
            Assert.Equal("missing", await _returns.CancelAsync(_shop.Orders["N1"], id));
        }

        [Fact]
        public async Task TheAddressIsOnlyShownAfterApproval()
        {
            _settings.Instructions = "Street 5 <x>";
            var order = Order();
            var http = new DefaultHttpContext();
            var id = await Ask(order, (1, 1));
            Assert.DoesNotContain("Street 5", await _returns.PageHtmlAsync(http, order, _shop.Items));
            await _returns.MoveAsync(id, ReturnState.Approved, "", false, "admin");
            Assert.Contains("Street 5 &lt;x&gt;", await _returns.PageHtmlAsync(http, order, _shop.Items));
            Assert.Contains("Street 5", _shop.CustomerMails[0].Html);
        }
    }
}
