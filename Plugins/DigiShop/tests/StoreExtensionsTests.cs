using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DigiShop.Tests
{
    public class StoreExtensionsTests
    {
        private sealed record Tab(string Key, string Label, string Url) : IAccountTab;

        private sealed class OldShop : IShop
        {
            public string Currency => "USD";
            public string FormatMoney(decimal amount) => amount.ToString();
            public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult<ShopOrder?>(null);
            public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(Array.Empty<ShopOrderItem>());
            public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) => Task.FromResult(false);
            public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status) => Task.FromResult(false);
        }

        [Fact]
        public void AccountTabsKeepTheShopsOwnTabsAndSafeAddresses()
        {
            var tabs = Storefront.ExtraTabs(new IAccountTab[]
            {
                new Tab("orders", "Fake orders", "/x"),
                new Tab("wishlist", "Wishlist", "/shop/wishlist"),
                new Tab("wishlist", "Again", "/shop/other"),
                new Tab("away", "Away", "https://evil.test"),
                new Tab("away2", "Away", "//evil.test")
            });

            Assert.Equal("Wishlist", Assert.Single(tabs).Label);
        }

        [Fact]
        public void ACartSnapshotHoldsLinesAndTheSubtotal()
        {
            var product = new Product { Id = 4, Name = "Mug", Slug = "mug", ImageUrl = "javascript:x", Price = 10 };
            var variant = new ProductVariant { Id = 9, ProductId = 4, Name = "Blue" };
            var snapshot = ShopService.Snapshot(new ShopCart { Token = "t" }, new CartView(new[] { new PricedLine(product, variant, 3, 10m) }, string.Empty));

            Assert.Equal(30m, snapshot.Subtotal);
            var item = Assert.Single(snapshot.Items);
            Assert.Equal((4, 9, "Mug (Blue)", "/shop/product/mug", string.Empty, 3), (item.ProductId, item.VariantId, item.Name, item.Url, item.Image, item.Quantity));
        }

        [Fact]
        public async Task ShopsWrittenForOlderVersionsStillWork()
        {
            IShop shop = new OldShop();

            Assert.Empty(await shop.ProductInfoAsync(new[] { 1 }));
            Assert.Null(await shop.FindCartAsync("t"));
            Assert.False(await shop.OpenCartAsync(new DefaultHttpContext(), "t"));
            Assert.Equal(string.Empty, shop.CartToken(new DefaultHttpContext()));
        }

        [Fact]
        public void TheCartCookieIsHiddenFromScripts()
        {
            var http = new DefaultHttpContext();
            Storefront.SetCartCookie(http, "abc");

            var cookie = http.Response.Headers.SetCookie.ToString();
            Assert.Contains("digishop_cart=abc", cookie);
            Assert.Contains("httponly", cookie);
        }
    }
}
