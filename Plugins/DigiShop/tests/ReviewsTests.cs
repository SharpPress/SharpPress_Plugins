using Xunit;

namespace DigiShop.Tests
{
    public sealed class ReviewsTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private static ProductReview Review(int rating, int productId = 1, bool verified = false) => new()
        {
            ProductId = productId,
            Rating = rating,
            Body = "A decent review body.",
            Status = ReviewStatus.Approved,
            VerifiedBuyer = verified,
            CreatedAt = Now
        };

        private static ReviewInput Input(int rating = 5, string body = "This is a fine product.", string name = "Ana", string email = "ana@example.test") => new(rating, "Title", body, name, email);

        [Fact]
        public void SummaryAveragesAndDistributes()
        {
            var summary = Reviews.Summary(new[] { Review(5), Review(4), Review(4), Review(3) });

            Assert.Equal(4, summary.Count);
            Assert.Equal(4.0m, summary.Average);
            Assert.Equal(new[] { 0, 0, 1, 2, 1 }, summary.Stars);

            var rounded = Reviews.Summary(new[] { Review(5), Review(4), Review(4) });
            Assert.Equal(4.3m, rounded.Average);
            Assert.Equal(ReviewSummary.None, Reviews.Summary(Array.Empty<ProductReview>()));
            Assert.Equal(1, Reviews.ByProduct(new[] { Review(5, 7), Review(1, 8) })[8].Count);
        }

        [Fact]
        public void ValidateEachRule()
        {
            var settings = new ShopSettings();
            Assert.Empty(Reviews.Validate(Input(), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.needRating", Reviews.Validate(Input(0), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.needRating", Reviews.Validate(Input(6), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.bodyLength", Reviews.Validate(Input(body: "short"), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.bodyLength", Reviews.Validate(Input(body: new string('x', Reviews.MaxBody + 1)), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.needName", Reviews.Validate(Input(name: " "), settings, string.Empty, true));
            Assert.Contains("digishop.reviews.needEmail", Reviews.Validate(Input(email: "not-an-email"), settings, string.Empty, true));
            Assert.Empty(Reviews.Validate(Input(name: " ", email: "bad"), settings, "ana", true));

            settings.ReviewsRequireSignIn = true;
            Assert.Equal(new[] { "digishop.reviews.signInToReview" }, Reviews.Validate(Input(), settings, string.Empty, true));
            Assert.Empty(Reviews.Validate(Input(), settings, "ana", true));

            settings.ReviewsRequireSignIn = false;
            Assert.Equal(new[] { "digishop.reviews.buyersOnly" }, Reviews.Validate(Input(), settings, "ana", false));
            Assert.Equal(new[] { "digishop.reviews.buyersOnly" }, Reviews.Validate(Input(), settings, string.Empty, false));
            Assert.Empty(Reviews.Validate(Input(), settings, "ana", true));
        }

        [Fact]
        public async Task AddOncePerProductAndVerifiedBuyer()
        {
            var db = new MemoryDatabase();
            var store = new ReviewStore(db);
            var settings = new ShopSettings { ReviewsNeedApproval = false };
            var product = new Product { Id = 3, Name = "Tea", Slug = "tea" };
            await db.SaveAsync(new ShopOrder { Number = "1", Email = "buyer@example.test", Username = string.Empty, Status = OrderStatus.Completed });
            var order = (await db.GetAllAsync<ShopOrder>()).Single();
            await db.SaveAsync(new ShopOrderItem { OrderId = order.Id, ProductId = product.Id, Quantity = 1 });

            var first = await store.AddAsync(product.Id, Input(email: "buyer@example.test"), settings, string.Empty, Now);
            Assert.True(first.Review!.VerifiedBuyer);
            Assert.Equal(ReviewStatus.Approved, first.Review.Status);

            var second = await store.AddAsync(product.Id, Input(email: "BUYER@example.test"), settings, string.Empty, Now);
            Assert.Equal(new[] { "digishop.reviews.already" }, second.Problems);

            var stranger = await store.AddAsync(product.Id, Input(email: "other@example.test"), settings, string.Empty, Now);
            Assert.Equal(new[] { "digishop.reviews.buyersOnly" }, stranger.Problems);
            Assert.Null(stranger.Review);

            await db.SaveAsync(new ShopOrder { Number = "3", Email = "paid@example.test", Username = string.Empty, Status = OrderStatus.Paid });
            var unfinished = (await db.GetAllAsync<ShopOrder>()).Single(o => o.Number == "3");
            await db.SaveAsync(new ShopOrderItem { OrderId = unfinished.Id, ProductId = 11, Quantity = 1 });
            var notYet = await store.AddAsync(11, Input(email: "paid@example.test"), settings, string.Empty, Now);
            Assert.Equal(new[] { "digishop.reviews.buyersOnly" }, notYet.Problems);

            await db.SaveAsync(new ShopOrder { Number = "2", Email = "ana@example.test", Username = "ana", Status = OrderStatus.Completed });
            var anaOrder = (await db.GetAllAsync<ShopOrder>()).Single(o => o.Number == "2");
            await db.SaveAsync(new ShopOrderItem { OrderId = anaOrder.Id, ProductId = 9, Quantity = 1 });
            var pending = await store.AddAsync(9, Input(), new ShopSettings(), "ana", Now);
            Assert.Equal(ReviewStatus.Pending, pending.Review!.Status);
            var repeat = await store.AddAsync(9, Input(), new ShopSettings(), "ana", Now);
            Assert.Equal(new[] { "digishop.reviews.already" }, repeat.Problems);
            Assert.Equal(1, await store.PendingCountAsync());
            Assert.Empty(await store.ApprovedAsync(9));
        }

        [Fact]
        public void HoneypotRejectsSilently()
        {
            Assert.True(Reviews.IsHoneypotFilled("https://spam.test"));
            Assert.False(Reviews.IsHoneypotFilled(string.Empty));
            Assert.False(Reviews.IsHoneypotFilled("   "));
        }

        [Fact]
        public void ProductJsonLdHasOffersAndOptionalParts()
        {
            var reviews = new[] { new ProductReview { AuthorName = "Ana", Rating = 5, Body = "Great", CreatedAt = Now } };
            var rated = ProductSchema.Build("Tea", new[] { "https://shop.test/a.png" }, "Green tea", "T-1", "Green", "https://shop.test/shop/product/tea", "USD", 12.5m, new DateTime(2026, 12, 31), true, new ReviewSummary(1, 5m, new[] { 0, 0, 0, 0, 1 }), reviews);

            Assert.Equal("https://schema.org", rated["@context"]);
            Assert.Equal("Product", rated["@type"]);
            var offer = Assert.IsType<Dictionary<string, object?>>(rated["offers"]);
            Assert.Equal("12.50", offer["price"]);
            Assert.Equal("USD", offer["priceCurrency"]);
            Assert.Equal("https://schema.org/InStock", offer["availability"]);
            Assert.Equal("2026-12-31", offer["priceValidUntil"]);
            Assert.Equal("5.0", Assert.IsType<Dictionary<string, object?>>(rated["aggregateRating"])["ratingValue"]);
            Assert.Single(Assert.IsType<List<object>>(rated["review"]));
            Assert.True(rated.ContainsKey("brand"));

            var plain = ProductSchema.Build("Tea", Array.Empty<string>(), string.Empty, string.Empty, string.Empty, "https://shop.test/x", "IRT", 12000m, null, false, ReviewSummary.None, Array.Empty<ProductReview>());
            Assert.False(plain.ContainsKey("brand"));
            Assert.False(plain.ContainsKey("sku"));
            Assert.False(plain.ContainsKey("aggregateRating"));
            Assert.False(plain.ContainsKey("review"));
            var plainOffer = Assert.IsType<Dictionary<string, object?>>(plain["offers"]);
            Assert.False(plainOffer.ContainsKey("priceValidUntil"));
            Assert.Equal("IRR", plainOffer["priceCurrency"]);
            Assert.Equal("120000", plainOffer["price"]);
            Assert.Equal("https://schema.org/OutOfStock", plainOffer["availability"]);
            Assert.Equal(("IRR", 120000m), ProductSchema.IsoOffer("IRT", 12000m));
            Assert.Equal(("USD", 12.5m), ProductSchema.IsoOffer("USD", 12.5m));
        }

        [Fact]
        public void SitemapFilterAddsShopUrls()
        {
            var category = new ShopCategory { Id = 1, Name = "Tea", Slug = "tea" };
            var product = new Product { Id = 2, Name = "Green", Slug = "green", IsActive = true };
            var index = new CatalogIndex(new[] { product }, Array.Empty<ProductVariant>(), Array.Empty<ProductImage>(), Array.Empty<ProductAttribute>(), new[] { category }, Now, false);

            var paths = ShopService.SitemapPathsFor(index);

            Assert.Equal(new[] { "/shop", "/shop/category/tea", "/shop/product/green" }, paths);
        }

        [Fact]
        public async Task ReviewsAdminBulkActions()
        {
            var db = new MemoryDatabase();
            var store = new ReviewStore(db);
            var one = Review(5);
            var two = Review(2);
            var three = Review(1);
            await db.SaveAsync(one);
            await db.SaveAsync(two);
            await db.SaveAsync(three);

            Assert.Equal(2, await store.BulkAsync("approve", new[] { one.Id, two.Id, one.Id, 999 }));
            Assert.Equal(ReviewStatus.Approved, (await db.GetAsync<ProductReview>(two.Id))!.Status);
            Assert.Equal(1, await store.BulkAsync("reject", new[] { three.Id }));
            Assert.Equal(ReviewStatus.Rejected, (await db.GetAsync<ProductReview>(three.Id))!.Status);
            Assert.Equal(0, await store.BulkAsync("unknown", new[] { one.Id }));
            Assert.Equal(1, await store.BulkAsync("delete", new[] { one.Id }));
            Assert.Null(await db.GetAsync<ProductReview>(one.Id));
        }
    }
}
