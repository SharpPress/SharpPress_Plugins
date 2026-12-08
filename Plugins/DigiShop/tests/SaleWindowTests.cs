using Xunit;

namespace DigiShop.Tests
{
    public class SaleWindowTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void SalePricesApplyOnlyInsideTheWindow()
        {
            var product = new Product { Price = 100, SalePrice = 75, SaleStartsAt = Now.AddDays(-1), SaleEndsAt = Now.AddDays(1) };

            Assert.True(product.IsOnSale(Now));
            Assert.Equal(75m, product.PriceAt(Now));
            Assert.Equal(25, product.DiscountPercent(Now));
            Assert.Equal(100m, product.PriceAt(Now.AddDays(-2)));
            Assert.Equal(100m, product.PriceAt(Now.AddDays(1)));
            Assert.Equal(0, product.DiscountPercent(Now.AddDays(2)));
        }

        [Fact]
        public void OpenWindowsAndBadSalePrices()
        {
            Assert.Equal(60m, new Product { Price = 80, SalePrice = 60 }.PriceAt(Now));
            Assert.Equal(60m, new Product { Price = 80, SalePrice = 60, SaleStartsAt = Now }.PriceAt(Now));
            Assert.Equal(80m, new Product { Price = 80, SalePrice = 90 }.PriceAt(Now));
            Assert.Equal(80m, new Product { Price = 80, SalePrice = -1 }.PriceAt(Now));
            Assert.Equal(80m, new Product { Price = 80 }.PriceAt(Now));
            Assert.Equal(0, new Product { Price = 0, SalePrice = 0 }.DiscountPercent(Now));
            Assert.Equal(33, new Product { Price = 3, SalePrice = 2 }.DiscountPercent(Now));
            Assert.Equal(new Product { Price = 5 }.PriceNow(), 5m);
        }

        [Fact]
        public void UnitPricesUseTheClockGiven()
        {
            var product = new Product { Price = 50, SalePrice = 40, SaleEndsAt = Now };

            Assert.Equal(40m, Pricing.UnitPrice(product, null, Now.AddMinutes(-1)));
            Assert.Equal(50m, Pricing.UnitPrice(product, null, Now));
            Assert.Equal(45m, Pricing.UnitPrice(product, new ProductVariant { Price = 45 }, Now.AddMinutes(-1)));
        }

        [Theory]
        [InlineData(OrderStatus.Paid, true)]
        [InlineData(OrderStatus.Processing, true)]
        [InlineData(OrderStatus.Shipped, true)]
        [InlineData(OrderStatus.Completed, true)]
        [InlineData(OrderStatus.Pending, false)]
        [InlineData(OrderStatus.Refunded, false)]
        [InlineData(OrderStatus.Cancelled, false)]
        [InlineData(OrderStatus.Failed, false)]
        public void SoldStatuses(OrderStatus status, bool expected) => Assert.Equal(expected, Pricing.CountsAsSold(status));
    }
}
