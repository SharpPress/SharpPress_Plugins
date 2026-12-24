using DigiShop;
using DigiShop.Payments;
using DigiShop.Tests;
using Xunit;

namespace CashOnDelivery.Tests
{
    public class DeliveryPaymentsTests
    {
        private readonly DeliveryPaymentSettings _settings = new();
        private readonly DeliveryPayments _gateway;

        public DeliveryPaymentsTests() => _gateway = new DeliveryPayments(new KeyText(), () => _settings);

        private PaymentOffer Offer(decimal total, decimal? due = null, bool shipped = true)
            => _gateway.Offer(new PaymentTerms(total, due ?? total, "USD", shipped));

        [Fact]
        public void TheFeeIsFixedPlusAShareOfWhatIsDue()
        {
            Assert.Equal(0m, Offer(100m).Fee);
            _settings.Fee = 5m;
            _settings.FeePercent = 10m;
            Assert.Equal(11m, Offer(100m, 60m).Fee);
        }

        [Theory]
        [InlineData(49, false)]
        [InlineData(50, true)]
        [InlineData(500, true)]
        [InlineData(501, false)]
        public void LimitsLookAtTheOrderTotal(int total, bool available)
        {
            _settings.Minimum = 50m;
            _settings.Maximum = 500m;
            var offer = Offer(total, 10m);
            Assert.Equal(available, offer.Available);
            Assert.Equal(available, offer.Note.Length == 0);
        }

        [Fact]
        public void DigitalProductsCannotBePaidForLater()
        {
            var offer = Offer(100m, shipped: false);
            Assert.False(offer.Available);
            Assert.Equal("cashondelivery.limit.shipped", offer.Note);
        }

        [Fact]
        public async Task NothingEverMarksTheOrderPaidFromOutside()
        {
            var start = await _gateway.StartAsync(new PaymentRequest("N1", 10m, "USD", "", "", "", "", ""), default);
            Assert.Equal(PaymentStatus.Pending, start.Result!.Status);
            Assert.Equal(PaymentStatus.Pending, (await _gateway.CompleteAsync(new PaymentCallback("N1", 10m, "USD", true, new Dictionary<string, string>()), default)).Status);
        }

        [Fact]
        public async Task TheAmountIsShownUntilTheMoneyIsIn()
        {
            var order = new ShopOrder { GatewayId = "cod", Status = OrderStatus.Shipped, Total = 100m, Credit = 30m, Currency = "USD" };
            Assert.Contains("$70.00", await _gateway.HtmlAsync(order, Array.Empty<ShopOrderItem>()));
            Assert.Contains("$70.00", await _gateway.MailHtmlAsync(order, OrderStatus.Shipped));

            order.Status = OrderStatus.Cancelled;
            Assert.Empty(await _gateway.HtmlAsync(order, Array.Empty<ShopOrderItem>()));
            order.Status = OrderStatus.Shipped;
            order.PaidAt = DateTime.UtcNow;
            Assert.Empty(await _gateway.HtmlAsync(order, Array.Empty<ShopOrderItem>()));
            order.PaidAt = null;
            order.GatewayId = "test";
            Assert.Empty(await _gateway.HtmlAsync(order, Array.Empty<ShopOrderItem>()));
        }
    }
}
