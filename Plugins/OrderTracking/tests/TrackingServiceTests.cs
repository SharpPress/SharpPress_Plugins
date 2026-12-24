using DigiShop;
using DigiShop.Tests;
using Xunit;

namespace OrderTracking.Tests
{
    public class TrackingServiceTests
    {
        private readonly FakeShop _shop = new();
        private readonly TrackingSettings _settings = new();
        private readonly TrackingService _tracking;

        public TrackingServiceTests()
            => _tracking = new TrackingService(new MemoryDatabase(), new KeyText(), () => _settings, () => _shop, _ => "", () => DateTime.UtcNow);

        private ShopOrder Order(OrderStatus status = OrderStatus.Paid) => _shop.Order("N1", "", status, 0m, (1, 1, 10m));

        [Fact]
        public async Task OneEmailIsSentWhenTheShippedEmailCarriesTheCode()
        {
            _shop.MailedStatuses.Add(OrderStatus.Shipped);
            var order = Order();
            Assert.Equal("sent", await _tracking.AddAsync("N1", "ordertracking.carrier.post", " ۱۲۳ ", true, true));

            Assert.Equal(OrderStatus.Shipped, order.Status);
            Assert.Empty(_shop.CustomerMails);
            Assert.Contains("https://tracking.post.ir/?id=123", await _tracking.MailHtmlAsync(order, OrderStatus.Shipped));
            Assert.Empty(await _tracking.MailHtmlAsync(order, OrderStatus.Completed));
        }

        [Fact]
        public async Task ASeparateEmailIsSentWhenTheShopDoesNotSendOne()
        {
            Order(OrderStatus.Shipped);
            Assert.Equal("sent", await _tracking.AddAsync("N1", "Bike", "7", true, true));
            Assert.Empty(_shop.Changes);
            Assert.Single(_shop.CustomerMails);
            Assert.Equal("added", await _tracking.AddAsync("N1", "Bike", "8", true, false));
            Assert.Single(_shop.CustomerMails);
        }

        [Fact]
        public async Task ACancelledOrderIsNotMarkedShipped()
        {
            Order(OrderStatus.Cancelled);
            await _tracking.AddAsync("N1", "Bike", "7", true, false);
            Assert.Empty(_shop.Changes);
        }

        [Fact]
        public async Task TheSameCodeIsStoredOnceAndBadInputIsRefused()
        {
            Order();
            await _tracking.AddAsync("N1", "Bike", "7", false, false);
            await _tracking.AddAsync("N1", "Bike", "7", false, false);
            var shipment = Assert.Single(await _tracking.ForOrderAsync("N1"));

            Assert.Equal("noCode", await _tracking.AddAsync("N1", "Bike", " ", false, false));
            Assert.Equal("noCarrier", await _tracking.AddAsync("N1", " ", "9", false, false));
            Assert.Equal("missing", await _tracking.AddAsync("N9", "Bike", "9", false, false));
            Assert.Equal("missing", await _tracking.RemoveAsync("N9", shipment.Id));
            Assert.Equal("removed", await _tracking.RemoveAsync("N1", shipment.Id));
            Assert.Empty(await _tracking.ForOrderAsync("N1"));
        }

        [Fact]
        public void OwnCarriersReplaceTheBuiltInOnes()
        {
            Assert.Equal(TrackingService.BuiltIn.Length, _tracking.Carriers().Count);
            _settings.Carriers = "One | https://x.test/{code}\r\n\r\nTwo\none | https://y.test\n| https://z.test";
            Assert.Equal(new[] { new Carrier("One", "https://x.test/{code}"), new Carrier("Two", "") }, _tracking.Carriers());
        }

        [Theory]
        [InlineData("https://x.test/?id={code}", "a b&c", "https://x.test/?id=a%20b%26c")]
        [InlineData("javascript:alert({code})", "1", "")]
        [InlineData("", "1", "")]
        [InlineData("x.test/{code}", "1", "")]
        public void LinksAreEscapedAndOnlyWebAddresses(string template, string code, string expected)
            => Assert.Equal(expected, TrackingService.LinkFor(template, code));

        [Fact]
        public async Task TheOrderPageEscapesWhatWasTyped()
        {
            var order = Order();
            await _tracking.AddAsync("N1", "<b>Bike</b>", "<i>", false, false);
            var html = await _tracking.HtmlAsync(order, Array.Empty<ShopOrderItem>());
            Assert.DoesNotContain("<b>", html);
            Assert.DoesNotContain("<i>", html);
            order.Status = OrderStatus.Refunded;
            Assert.Empty(await _tracking.HtmlAsync(order, Array.Empty<ShopOrderItem>()));
        }
    }
}
