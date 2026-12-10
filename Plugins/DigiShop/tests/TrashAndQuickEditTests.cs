using DigiShop.Pages;
using SharpPress.Models;
using Xunit;

namespace DigiShop.Tests
{
    public sealed class TrashAndQuickEditTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task ProductTrashMovesRestoresAndEmpties()
        {
            var db = new MemoryDatabase();
            var trash = new ProductTrash(db, () => Now);
            var kept = new Product { Name = "Kept", Slug = "kept" };
            var recent = new Product { Name = "Recent", Slug = "recent", TrashedAt = Now.AddDays(-29) };
            var expired = new Product { Name = "Expired", Slug = "expired", TrashedAt = Now.AddDays(-31) };
            await db.SaveAsync(kept);
            await db.SaveAsync(recent);
            await db.SaveAsync(expired);
            await db.SaveAsync(new ProductVariant { ProductId = expired.Id, Name = "Old" });
            await db.SaveAsync(new ProductImage { ProductId = expired.Id, Url = "/old.png" });
            await db.SaveAsync(new ProductAttribute { ProductId = expired.Id, Name = "Size", Value = "S" });
            await db.SaveAsync(new ProductVariant { ProductId = recent.Id, Name = "Kept variant" });

            Assert.False(await trash.TrashAsync(999));
            Assert.True(await trash.TrashAsync(kept.Id));
            Assert.False(await trash.TrashAsync(kept.Id));
            Assert.Equal(Now, kept.TrashedAt);

            Assert.True(await trash.RestoreAsync(kept.Id));
            Assert.Null(kept.TrashedAt);
            Assert.False(await trash.RestoreAsync(kept.Id));
            Assert.True(await trash.TrashAsync(kept.Id));

            Assert.Equal(1, await trash.EmptyAsync(expiredOnly: true));
            Assert.Null(await db.GetAsync<Product>(expired.Id));
            Assert.Empty(await db.WhereAsync<ProductVariant>(item => item.ProductId == expired.Id));
            Assert.Empty(await db.WhereAsync<ProductImage>(item => item.ProductId == expired.Id));
            Assert.Empty(await db.WhereAsync<ProductAttribute>(item => item.ProductId == expired.Id));
            Assert.NotNull(await db.GetAsync<Product>(recent.Id));
            Assert.NotNull(await db.GetAsync<Product>(kept.Id));
            Assert.Single(await db.WhereAsync<ProductVariant>(item => item.ProductId == recent.Id));

            Assert.Equal(2, await trash.EmptyAsync(expiredOnly: false));
            Assert.Null(await db.GetAsync<Product>(recent.Id));
            Assert.Null(await db.GetAsync<Product>(kept.Id));
        }

        [Fact]
        public async Task PermanentDeleteOnlyTouchesTrashedProducts()
        {
            var db = new MemoryDatabase();
            var trash = new ProductTrash(db, () => Now);
            var product = new Product { Name = "Shop", Slug = "shop" };
            await db.SaveAsync(product);

            Assert.False(await trash.DeletePermanentlyAsync(product.Id));
            Assert.NotNull(await db.GetAsync<Product>(product.Id));

            Assert.True(await trash.TrashAsync(product.Id));
            Assert.True(await trash.DeletePermanentlyAsync(product.Id));
            Assert.Null(await db.GetAsync<Product>(product.Id));
        }

        [Fact]
        public void CatalogHidesTrashedProducts()
        {
            var live = new Product { Id = 1, Name = "Live", Slug = "live", IsActive = true };
            var trashed = new Product { Id = 2, Name = "Gone", Slug = "gone", IsActive = true, TrashedAt = Now };
            var hidden = new Product { Id = 3, Name = "Hidden", Slug = "hidden", IsActive = false };

            var index = new CatalogIndex(new[] { live, trashed, hidden }, Array.Empty<ProductVariant>(), Array.Empty<ProductImage>(), Array.Empty<ProductAttribute>(), Array.Empty<ShopCategory>(), Now, false);

            Assert.Equal(new[] { 1 }, index.Products.Select(item => item.Id));
            Assert.Null(index.BySlug("gone"));
            Assert.Single(index.Browse(new CatalogQuery()).Items);
        }

        [Theory]
        [InlineData("", 10, false, 0, false, 0, true, "digishop.products.nameRequired")]
        [InlineData("Tea", null, false, 0, false, 0, true, "digishop.products.badNumber")]
        [InlineData("Tea", -1, false, 0, false, 0, true, "digishop.products.badNumber")]
        [InlineData("Tea", 10, true, 10, false, 0, true, "digishop.products.salePriceHigh")]
        [InlineData("Tea", 10, true, -2, false, 0, true, "digishop.products.badNumber")]
        [InlineData("Tea", 10, false, 0, true, -1, true, "digishop.products.badNumber")]
        [InlineData("Tea", 10, false, 0, true, null, true, "digishop.products.badNumber")]
        [InlineData("Tea", 10, false, 0, false, 0, false, "digishop.products.badCategory")]
        public void QuickEditValidationNamesTheProblem(string name, int? price, bool salePresent, int sale, bool trackStock, int? stock, bool categoryExists, string expected)
            => Assert.Equal(expected, AdminProductsModel.QuickProblem(name, price, salePresent, sale, trackStock, stock, categoryExists));

        [Fact]
        public void QuickEditAcceptsAValidProduct()
        {
            Assert.Null(AdminProductsModel.QuickProblem("Tea", 10m, false, null, false, null, true));
            Assert.Null(AdminProductsModel.QuickProblem("Tea", 10m, true, 8m, true, 0, true));
            Assert.Null(AdminProductsModel.QuickProblem("Tea", 0m, false, null, false, null, true));
        }

        [Fact]
        public void ProductQuickSaveValidatesAndSaves()
        {
            Assert.Null(AdminProductsModel.QuickProblem("Tea", 10m, false, null, false, null, true));
            Assert.Equal("digishop.products.nameRequired", AdminProductsModel.QuickProblem(string.Empty, 10m, false, null, false, null, true));
            Assert.Equal("digishop.products.badNumber", AdminProductsModel.QuickProblem("Tea", null, false, null, false, null, true));
            Assert.Equal("digishop.products.badCategory", AdminProductsModel.QuickProblem("Tea", 10m, false, null, false, null, false));
            Assert.Equal(new[] { 4, 9 }, AdminProductsModel.ParseIds("4,x,9"));
        }

        [Fact]
        public void UndoIdsKeepOnlyPositiveNumbers()
        {
            Assert.Equal(new[] { 1, 2 }, AdminProductsModel.ParseIds("1,x,0,2"));
            Assert.Empty(AdminProductsModel.ParseIds(null));
        }
    }
}
