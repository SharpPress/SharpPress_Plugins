using Xunit;

namespace DigiShop.Tests
{
    public class CatalogTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private static CatalogIndex Index(bool backorders = false)
        {
            var categories = new[]
            {
                new ShopCategory { Id = 1, Name = "Phones", Slug = "phones", SortOrder = 1 },
                new ShopCategory { Id = 2, Name = "Android", Slug = "android", ParentId = 1 },
                new ShopCategory { Id = 3, Name = "Books", Slug = "books", SortOrder = 2 },
                new ShopCategory { Id = 4, Name = "Loop", Slug = "loop", ParentId = 4 }
            };
            var products = new[]
            {
                new Product { Id = 1, Name = "Galaxy Phone", Slug = "galaxy", CategoryId = 2, Price = 500, SalePrice = 400, SaleEndsAt = Now.AddHours(5), Brand = "Nova", SoldCount = 10, CreatedAt = Now.AddDays(-3), ImageUrl = "/a.jpg" },
                new Product { Id = 2, Name = "Pixel Phone", Slug = "pixel", CategoryId = 2, Price = 600, Brand = "Pine", SoldCount = 30, CreatedAt = Now.AddDays(-2), IsFeatured = true },
                new Product { Id = 3, Name = "Basic Phone", Slug = "basic", CategoryId = 1, Price = 100, Brand = "Nova", TrackStock = true, Stock = 0, CreatedAt = Now.AddDays(-1) },
                new Product { Id = 4, Name = "Cook Book", Slug = "cook", CategoryId = 3, Price = 20, SalePrice = 15, Summary = "recipes for phone users", CreatedAt = Now },
                new Product { Id = 5, Name = "Hidden", Slug = "hidden", CategoryId = 3, Price = 1, IsActive = false },
                new Product { Id = 6, Name = "Ended Deal", Slug = "ended", CategoryId = 3, Price = 50, SalePrice = 10, SaleEndsAt = Now.AddHours(-1), CreatedAt = Now.AddDays(-9) }
            };
            var variants = new[]
            {
                new ProductVariant { Id = 10, ProductId = 2, Name = "128", Price = 550, Stock = 2, SortOrder = 1 },
                new ProductVariant { Id = 11, ProductId = 2, Name = "256", Price = 650, Stock = 0, SortOrder = 2 }
            };
            var images = new[] { new ProductImage { Id = 1, ProductId = 1, Url = "/b.jpg", SortOrder = 2 }, new ProductImage { Id = 2, ProductId = 1, Url = "/a.jpg", SortOrder = 1 }, new ProductImage { Id = 3, ProductId = 1, Url = " ", SortOrder = 3 } };
            var attributes = new[]
            {
                new ProductAttribute { ProductId = 1, Name = "Color", Value = "Black" },
                new ProductAttribute { ProductId = 2, Name = "Color", Value = "White" },
                new ProductAttribute { ProductId = 3, Name = "Color", Value = "Black" },
                new ProductAttribute { ProductId = 1, Name = "Screen", Value = "6 inch" }
            };
            return new CatalogIndex(products, variants, images, attributes, categories, Now, backorders);
        }

        private static CatalogQuery Query(params (string Key, string Value)[] pairs)
            => CatalogQuery.Parse(pairs.GroupBy(pair => pair.Key).Select(group => new KeyValuePair<string, string[]>(group.Key, group.Select(pair => pair.Value).ToArray())));

        [Fact]
        public void IndexKeepsActiveProductsNewestFirst()
        {
            var index = Index();

            Assert.Equal(new[] { 4, 3, 2, 1, 6 }, index.Products.Select(item => item.Id));
            Assert.Null(index.BySlug("hidden"));
            Assert.Null(index.BySlug(null));
            Assert.Equal(2, index.BySlug("PIXEL")!.Id);
            Assert.Equal(1, index.ById(1)!.Id);
            Assert.Null(index.ById(99));
            Assert.Equal(new[] { "/a.jpg", "/b.jpg" }, index.ById(1)!.Gallery);
            Assert.Equal(550m, index.ById(2)!.LowestPrice(Now));
            Assert.Equal(2, index.ById(2)!.Stock);
            Assert.False(index.ById(3)!.InStock(false));
            Assert.True(index.ById(3)!.InStock(true));
        }

        [Fact]
        public void CategoriesFormATree()
        {
            var index = Index();
            var android = index.Category("Android")!;

            Assert.Equal(new[] { "phones", "android" }, index.Trail(android).Select(category => category.Slug));
            Assert.Single(index.Trail(index.Category("loop")));
            Assert.Equal(new[] { 1, 2 }, index.WithDescendants(1).OrderBy(id => id));
            Assert.Equal(3, index.CountIn(1));
            Assert.Equal("android", index.Children(1).Single().Slug);
            Assert.Null(index.Category("none"));
            Assert.Empty(index.Trail(null));
        }

        [Fact]
        public void BrowsingFiltersAndCounts()
        {
            var index = Index();

            var phones = index.Browse(Query(), 1);
            Assert.Equal(new[] { 3, 2, 1 }, phones.Items.Select(item => item.Id));
            Assert.Equal(CatalogSort.Newest, phones.Sort);
            Assert.Equal(100m, phones.PriceFloor);
            Assert.Equal(550m, phones.PriceCeiling);
            var brands = phones.Facets.Single(facet => facet.Key == "brand");
            Assert.Equal(new[] { ("Nova", 2), ("Pine", 1) }, brands.Values.Select(value => (value.Value, value.Count)));
            Assert.Equal(new[] { ("Black", 2), ("White", 1) }, phones.Facets.Single(facet => facet.Key == "Color").Values.Select(value => (value.Value, value.Count)));
            Assert.DoesNotContain(phones.Facets, facet => facet.Key == "Screen");

            var nova = index.Browse(Query(("brand", "nova"), ("a.Color", "Black")), 1);
            Assert.Equal(new[] { 3, 1 }, nova.Items.Select(item => item.Id));
            Assert.True(nova.Facets.Single(facet => facet.Key == "brand").Values.First().Selected);
            Assert.Equal(0, nova.Facets.Single(facet => facet.Key == "brand").Values.Single(value => value.Value == "Pine").Count);
            Assert.Equal(1, index.Browse(Query(("brand", "nova")), 1).Facets.Single(facet => facet.Key == "brand").Values.Single(value => value.Value == "Pine").Count);

            Assert.Equal(new[] { 1 }, index.Browse(Query(("stock", "1"), ("sale", "true")), 1).Items.Select(item => item.Id));
            Assert.Equal(new[] { 2, 1 }, index.Browse(Query(("min", "300"), ("max", "999")), 1).Items.Select(item => item.Id));
            Assert.Equal(new[] { 2, 1 }, index.Browse(Query(("min", "999"), ("max", "300")), 1).Items.Select(item => item.Id));
            Assert.Empty(index.Browse(Query(("a.Color", "Red")), 1).Items);
        }

        [Theory]
        [InlineData("price", new[] { 4, 6, 3, 1, 2 })]
        [InlineData("price-desc", new[] { 2, 1, 3, 6, 4 })]
        [InlineData("popular", new[] { 2, 1, 4, 3, 6 })]
        [InlineData("discount", new[] { 4, 1, 6, 3, 2 })]
        [InlineData("newest", new[] { 4, 3, 2, 1, 6 })]
        [InlineData("bogus", new[] { 4, 3, 2, 1, 6 })]
        public void SortingOrders(string sort, int[] expected)
            => Assert.Equal(expected, Index().Browse(Query(("sort", sort))).Items.Select(item => item.Id));

        [Fact]
        public void SearchRanksNamesFirst()
        {
            var index = Index();

            var result = index.Browse(Query(("q", "phone")));
            Assert.Equal(CatalogSort.Relevance, result.Sort);
            Assert.Equal(4, result.Items.Count);
            Assert.Equal(4, result.Items.Last().Id);
            Assert.Equal(new[] { 1 }, index.Browse(Query(("q", "nova black galaxy"))).Items.Select(item => item.Id));
            Assert.Empty(index.Browse(Query(("q", "nothing here"))).Items);
            Assert.Equal(new[] { 1, 3 }, index.Browse(Query(("q", "nova"), ("sort", "price-desc"))).Items.Select(item => item.Id));
            Assert.Equal("یک", CatalogIndex.Normalize("يك"));
            Assert.Empty(CatalogIndex.Words(null));
        }

        [Fact]
        public void SectionsAndRelated()
        {
            var index = Index();

            Assert.Equal(new[] { 1, 4 }, index.Deals(5).Select(item => item.Id));
            Assert.Equal(Now.AddHours(5), index.DealsEnd(5));
            Assert.Null(Index().DealsEnd(0));
            Assert.Equal(new[] { 4, 3 }, index.Newest(2).Select(item => item.Id));
            Assert.Equal(new[] { 2, 1 }, index.BestSellers(5).Select(item => item.Id));
            Assert.Equal(new[] { 2 }, index.Featured(5).Select(item => item.Id));
            Assert.Equal(new[] { 2, 3 }, index.Related(index.ById(1)!, 5).Select(item => item.Id));
            Assert.Empty(index.Related(index.ById(4)!, 0));
        }

        [Fact]
        public void QueriesRoundTripAndToggle()
        {
            var query = Query(("q", " shoes "), ("min", "10"), ("max", "x"), ("sale", "1"), ("stock", "0"), ("brand", "B"), ("brand", "b"), ("a.Size", "M"), ("a.", "x"), ("sort", "price"), ("page", "3"));

            Assert.Equal("shoes", query.Search);
            Assert.Equal(10m, query.Min);
            Assert.Null(query.Max);
            Assert.True(query.OnSale);
            Assert.False(query.InStock);
            Assert.Single(query.Brands);
            Assert.Equal("M", query.Attributes["size"][0]);
            Assert.Equal(CatalogSort.PriceLow, query.Sort);
            Assert.Equal(3, query.Page);
            Assert.True(query.IsFiltered);
            Assert.Equal("q=shoes&min=10&sale=1&brand=B&a.Size=M&sort=price&page=3", query.QueryString(withPage: true));
            Assert.Equal("/shop/all?q=shoes&min=10&sale=1&brand=B&a.Size=M", query.Url("/shop/all").Replace("&sort=price", ""));

            var toggled = query.Toggle("brand", "B").Toggle("brand", "C").Toggle("Size", "M").Toggle("Color", "Red");
            Assert.Equal(new[] { "C" }, toggled.Brands);
            Assert.False(toggled.Attributes.ContainsKey("Size"));
            Assert.Equal("Red", toggled.Attributes["Color"][0]);
            Assert.Equal(1, toggled.Page);

            var cleared = query.Cleared();
            Assert.False(cleared.IsFiltered);
            Assert.Equal("q=shoes&sort=price", cleared.QueryString());
            Assert.Equal("/shop/all", new CatalogQuery().Url("/shop/all"));
            Assert.Null(query.With(clearSort: true).Sort);
            Assert.Equal(CatalogSort.Discount, query.With(sort: CatalogSort.Discount).Sort);
            Assert.Equal("popular", CatalogQuery.NameOf(CatalogSort.BestSelling));
            Assert.Equal(100, Query(("q", new string('x', 300))).Search.Length);
        }

        [Fact]
        public async Task CacheReloadsAfterExpiryOrChange()
        {
            var loads = 0;
            var now = Now;
            var cache = new CatalogCache(() => { loads++; return Task.FromResult(Index()); }, () => now);

            var first = await cache.IndexAsync();
            Assert.Same(first, await cache.IndexAsync());
            now = now.AddSeconds(61);
            await cache.IndexAsync();
            cache.Invalidate();
            await cache.IndexAsync();
            Assert.Equal(3, loads);
        }
    }
}
