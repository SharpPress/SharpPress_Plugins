using System.Linq.Expressions;
using System.Text.Json;
using DigiShop;
using SharpPress.Models;
using SharpPress.Plugins;
using Xunit;

namespace DigiShop.Tests
{
    public sealed class ShopImporterTests
    {
        private sealed class MemoryDatabase : IPluginDatabase
        {
            private readonly Dictionary<Type, List<FeatherData>> _tables = new();
            private int _nextId = 1;

            private List<FeatherData> Table<T>()
            {
                if (!_tables.TryGetValue(typeof(T), out var rows))
                {
                    rows = new List<FeatherData>();
                    _tables[typeof(T)] = rows;
                }

                return rows;
            }

            public Task CreateTableAsync<T>() where T : FeatherData, new()
            {
                Table<T>();
                return Task.CompletedTask;
            }

            public Task CreateIndexAsync<T>(string columnName, bool unique = false) where T : FeatherData, new() => Task.CompletedTask;

            public Task<List<T>> GetAllAsync<T>() where T : FeatherData, new() => Task.FromResult(Table<T>().Cast<T>().ToList());

            public Task<T?> GetAsync<T>(int id) where T : FeatherData, new() => Task.FromResult(Table<T>().Cast<T>().FirstOrDefault(row => row.Id == id));

            public Task<T?> FindAsync<T>(Expression<Func<T, bool>> predicate) where T : FeatherData, new()
                => Task.FromResult(Table<T>().Cast<T>().FirstOrDefault(predicate.Compile()));

            public Task<List<T>> WhereAsync<T>(Expression<Func<T, bool>> predicate) where T : FeatherData, new()
                => Task.FromResult(Table<T>().Cast<T>().Where(predicate.Compile()).ToList());

            public Task<long> CountAsync<T>() where T : FeatherData, new() => Task.FromResult((long)Table<T>().Count);

            public Task SaveAsync<T>(T item) where T : FeatherData, new()
            {
                if (item.Id == 0)
                    item.Id = _nextId++;
                var rows = Table<T>();
                rows.RemoveAll(row => row.Id == item.Id);
                rows.Add(item);
                return Task.CompletedTask;
            }

            public Task DeleteAsync<T>(int id) where T : FeatherData, new()
            {
                Table<T>().RemoveAll(row => row.Id == id);
                return Task.CompletedTask;
            }

            public IQueryable<T> Query<T>() where T : FeatherData, new() => Table<T>().Cast<T>().AsQueryable();

            public Task MigrateAsync(int version, Func<Task> migration) => migration();
        }

        private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

        private const string Starter = """
        {
          "categories": [
            { "name": "Garden diary", "slug": "garden-diary", "parent": "garden-notes", "image": "/media/diary.png" },
            { "name": "Garden notes" }
          ],
          "shippingMethods": [ { "name": "Post", "kind": "perKilogram", "cost": "12.5", "freeOver": 500 } ],
          "coupons": [ { "code": "welcome", "kind": "percent", "amount": 10, "expiresAt": "2030-01-01T00:00:00Z" } ],
          "products": [
            {
              "name": "Tomato seeds", "category": "garden-diary", "price": "25000", "salePrice": 20000,
              "brand": "Green", "featured": true, "trackStock": true, "stock": 3,
              "gallery": [ "/media/a.png", { "url": "/media/b.png", "alt": "Back" } ],
              "specifications": { "Weight": "5 g" },
              "variants": [ { "name": "Pack of 2", "sku": "TS-2", "price": 45000, "stock": 4 } ]
            }
          ]
        }
        """;

        [Fact]
        public async Task ImportsEverythingOnceAndApplyingAgainAddsNothing()
        {
            var db = new MemoryDatabase();
            var importer = new ShopImporter(db);

            Assert.Empty(await importer.ImportAsync(Json(Starter)));

            var categories = await db.GetAllAsync<ShopCategory>();
            Assert.Equal(2, categories.Count);
            var parent = categories.Single(category => category.Slug == "garden-notes");
            var diary = categories.Single(category => category.Slug == "garden-diary");
            Assert.Equal(parent.Id, diary.ParentId);
            Assert.Equal("/media/diary.png", diary.ImageUrl);

            var product = Assert.Single(await db.GetAllAsync<Product>());
            Assert.Equal("tomato-seeds", product.Slug);
            Assert.Equal(diary.Id, product.CategoryId);
            Assert.Equal(20000m, product.SalePrice);
            Assert.True(product.IsFeatured);
            Assert.True(product.RequiresShipping);
            Assert.Equal(new[] { "/media/a.png", "/media/b.png" }, (await db.GetAllAsync<ProductImage>()).OrderBy(image => image.SortOrder).Select(image => image.Url));
            Assert.Equal("Back", (await db.GetAllAsync<ProductImage>()).Single(image => image.Url == "/media/b.png").Alt);
            Assert.Equal("5 g", Assert.Single(await db.GetAllAsync<ProductAttribute>()).Value);
            Assert.Equal(4, Assert.Single(await db.GetAllAsync<ProductVariant>()).Stock);

            var shipping = Assert.Single(await db.GetAllAsync<ShippingMethod>());
            Assert.Equal(ShippingKind.PerKilogram, shipping.Kind);
            Assert.Equal(12.5m, shipping.Cost);

            var coupon = Assert.Single(await db.GetAllAsync<Coupon>());
            Assert.Equal("WELCOME", coupon.Code);
            Assert.Equal(CouponKind.Percent, coupon.Kind);
            Assert.Equal(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), coupon.ExpiresAt);

            Assert.Empty(await importer.ImportAsync(Json(Starter)));
            Assert.Equal(2, (await db.GetAllAsync<ShopCategory>()).Count);
            Assert.Single(await db.GetAllAsync<Product>());
            Assert.Single(await db.GetAllAsync<Coupon>());
            Assert.Single(await db.GetAllAsync<ShippingMethod>());
            Assert.Single(await db.GetAllAsync<ProductVariant>());
            Assert.Equal(2, (await db.GetAllAsync<ProductImage>()).Count);
        }

        [Fact]
        public async Task ProblemsAreReportedAndTheRestIsImported()
        {
            var db = new MemoryDatabase();
            var problems = await new ShopImporter(db).ImportAsync(Json("""
            {
              "categories": [ { "name": "A", "parent": "b" }, { "name": "B", "parent": "a" }, { "name": "Shoes", "image": "http://example.test/shoes.png" } ],
              "products": [
                { "name": "No category", "category": "missing" },
                { "name": "Bad image", "image": "http://example.test/x.png", "gallery": [ "javascript:alert(1)", { "url": "" } ], "variants": [ { "price": 1 } ] },
                { "price": 5 },
                { "name": "  " }
              ],
              "shippingMethods": [ { "kind": "flat" } ],
              "coupons": [ { "kind": "fixed", "amount": 5 } ]
            }
            """));

            Assert.Contains(problems, problem => problem.Contains("parent", StringComparison.Ordinal) && problem.Contains("loop", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("missing", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("Shoes", StringComparison.Ordinal) && problem.Contains("not allowed", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("gallery", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("variant", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("shipping", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("coupon", StringComparison.Ordinal));
            Assert.Equal(2, (await db.GetAllAsync<Product>()).Count);
            Assert.Equal(1, (await db.GetAllAsync<ShopCategory>()).Count(category => category.Slug == "shoes"));
        }

        [Fact]
        public async Task StarterContentThatIsNotAnObjectIsRejected()
        {
            var problems = await new ShopImporter(new MemoryDatabase()).ImportAsync(Json("[]"));
            Assert.Equal("The starter content must be an object.", Assert.Single(problems));
        }
    }
}
