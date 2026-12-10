using SharpPress.Plugins;

namespace DigiShop
{
    public sealed class ProductTrash
    {
        public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

        private readonly IPluginDatabase _db;
        private readonly Func<DateTime> _now;

        public ProductTrash(IPluginDatabase db, Func<DateTime> now)
        {
            _db = db;
            _now = now;
        }

        public async Task<bool> TrashAsync(int id)
        {
            var product = await _db.GetAsync<Product>(id);
            if (product == null || product.TrashedAt != null)
                return false;

            product.TrashedAt = _now();
            await _db.SaveAsync(product);
            return true;
        }

        public async Task<bool> RestoreAsync(int id)
        {
            var product = await _db.GetAsync<Product>(id);
            if (product?.TrashedAt == null)
                return false;

            product.TrashedAt = null;
            await _db.SaveAsync(product);
            return true;
        }

        public async Task<bool> DeletePermanentlyAsync(int id)
        {
            var product = await _db.GetAsync<Product>(id);
            if (product?.TrashedAt == null)
                return false;

            await DeleteRowsAsync(id);
            return true;
        }

        public async Task<int> EmptyAsync(bool expiredOnly)
        {
            var cutoff = _now() - Retention;
            var done = 0;
            foreach (var product in await _db.WhereAsync<Product>(item => item.TrashedAt != null))
            {
                if (expiredOnly && product.TrashedAt > cutoff)
                    continue;

                await DeleteRowsAsync(product.Id);
                done++;
            }

            return done;
        }

        private async Task DeleteRowsAsync(int id)
        {
            foreach (var variant in await _db.WhereAsync<ProductVariant>(item => item.ProductId == id))
                await _db.DeleteAsync<ProductVariant>(variant.Id);
            foreach (var image in await _db.WhereAsync<ProductImage>(item => item.ProductId == id))
                await _db.DeleteAsync<ProductImage>(image.Id);
            foreach (var attribute in await _db.WhereAsync<ProductAttribute>(item => item.ProductId == id))
                await _db.DeleteAsync<ProductAttribute>(attribute.Id);
            await _db.DeleteAsync<Product>(id);
        }
    }
}
