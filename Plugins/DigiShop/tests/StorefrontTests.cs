using Xunit;

namespace DigiShop.Tests
{
    public class StorefrontTests
    {
        [Fact]
        public void SaleTimesAreSentAsUtc()
        {
            Assert.Equal("2026-12-08T23:44:31.0000000Z", Storefront.Iso(new DateTime(2026, 12, 8, 23, 44, 31, DateTimeKind.Unspecified)));
            Assert.EndsWith("Z", Storefront.Iso(DateTime.UtcNow));
        }

        [Fact]
        public void PageNumbersShowGapsAroundTheCurrentPage()
        {
            var numbers = Storefront.PageNumbers(6, 12, page => "/p" + page);

            Assert.Equal("1 … 4 5 6 7 8 … 12", string.Join(" ", numbers.Select(number => number.Gap ? "…" : number.Number.ToString())));
            Assert.True(numbers.Single(number => number.Number == 6).Current);
            Assert.Equal("/p4", numbers.First(number => number.Number == 4).Url);
            Assert.Single(Storefront.PageNumbers(1, 1, page => "/"));
            Assert.Equal(new[] { 1, 2, 3 }, Storefront.PageNumbers(2, 3, page => "/").Select(number => number.Number));
        }

        [Theory]
        [InlineData(OrderStatus.Pending, 1, 0)]
        [InlineData(OrderStatus.Failed, 1, 0)]
        [InlineData(OrderStatus.Paid, 2, 1)]
        [InlineData(OrderStatus.Processing, 2, 1)]
        [InlineData(OrderStatus.Shipped, 3, 2)]
        [InlineData(OrderStatus.Completed, 4, 3)]
        [InlineData(OrderStatus.Cancelled, 0, -1)]
        public void OrderProgressFollowsTheStatus(OrderStatus status, int done, int current)
        {
            var steps = Storefront.Progress(status);

            Assert.Equal(4, steps.Count);
            Assert.Equal(done, steps.Count(step => step.Done));
            Assert.Equal(current, steps.ToList().FindIndex(step => step.Current));
            Assert.Equal("digishop.progress.Pending", steps[0].Key);
        }

        [Theory]
        [InlineData("/media/a.jpg", "/media/a.jpg")]
        [InlineData("https://cdn.test/a.jpg", "https://cdn.test/a.jpg")]
        [InlineData("//evil.test/a.jpg", "")]
        [InlineData("javascript:alert(1)", "")]
        [InlineData("http://plain.test/a.jpg", "")]
        [InlineData(null, "")]
        public void OnlySafeImageAddressesAreUsed(string? url, string expected) => Assert.Equal(expected, Storefront.SafeUrl(url));

        [Fact]
        public void LinksAreEscaped()
        {
            Assert.Equal("/shop/product/a%20b", Storefront.ProductUrl(new Product { Slug = "a b" }));
            Assert.Equal("/shop/category/%D8%A8", Storefront.CategoryUrl(new ShopCategory { Slug = "ب" }));
            Assert.Equal("email", Storefront.ProblemFields["digishop.checkout.emailRequired"]);
        }

        [Fact]
        public void ToolbarShowsAccountLinkWhenSignedIn()
        {
            Assert.Equal("<a class=\"shop-account-link\" href=\"/fa/shop/account\">My account</a>", Storefront.AccountLink("/fa", true, "My account", "Sign in"));
            Assert.Equal("<a class=\"shop-account-link\" href=\"/fa/login?returnUrl=%2Ffa%2Fshop%2Faccount\">Sign in</a>", Storefront.AccountLink("/fa", false, "My account", "Sign in"));
            Assert.Equal("/login?returnUrl=%2Fshop%2Faccount", Storefront.LoginUrl(string.Empty));
        }
    }
}
