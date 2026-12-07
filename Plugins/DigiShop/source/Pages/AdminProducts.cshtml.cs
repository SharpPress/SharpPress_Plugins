using Microsoft.AspNetCore.Mvc;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public class AdminProductsModel : ShopPageModel
    {
        public AdminProductsModel(IUserService users) : base(users)
        {
        }

        public IReadOnlyList<Product> Products { get; private set; } = Array.Empty<Product>();
        public IReadOnlyList<ShopCategory> Categories { get; private set; } = Array.Empty<ShopCategory>();
        public Product? Editing { get; private set; }
        public IReadOnlyList<ProductVariant> Variants { get; private set; } = Array.Empty<ProductVariant>();
        public bool LowStockOnly { get; private set; }
        public ILookup<int, ProductVariant> AllVariants { get; private set; } = Array.Empty<ProductVariant>().ToLookup(variant => variant.ProductId);

        public int StockOf(Product product) => ShopService.StockOf(product, AllVariants[product.Id]);

        public async Task<IActionResult> OnGetAsync(int? id, bool create = false, bool lowStock = false)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Categories = await Shop.CategoriesAsync();
            if (create)
                Editing = new Product();
            else if (id is { } productId)
            {
                Editing = await Db.GetAsync<Product>(productId);
                if (Editing == null)
                    return RedirectToPage();
                Variants = await Shop.VariantsAsync(productId);
            }

            LowStockOnly = lowStock;
            var threshold = Shop.Settings.LowStockThreshold;
            AllVariants = await Shop.AllVariantsAsync();
            Products = (await Db.GetAllAsync<Product>())
                .Where(product => !lowStock || (product.TrackStock && StockOf(product) <= threshold))
                .OrderBy(product => product.Name)
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var product = id > 0 ? await Db.GetAsync<Product>(id) : new Product();
            if (product == null)
                return RedirectToPage();

            var name = Text("name", 200);
            var image = Text("imageUrl", 500);
            if (name.Length == 0)
            {
                FlashError = T["digishop.products.nameRequired"];
                return RedirectToPage(new { id = id > 0 ? id : (int?)null, create = id == 0 });
            }

            if (!IsSafeImage(image))
            {
                FlashError = T["digishop.products.badImage"];
                return RedirectToPage(new { id = id > 0 ? id : (int?)null, create = id == 0 });
            }

            var slug = Slugify(Text("slug", 200) is { Length: > 0 } custom ? custom : name);
            var taken = await Db.FindAsync<Product>(item => item.Slug == slug);
            if (taken != null && taken.Id != product.Id)
                slug = $"{slug}-{ShopService.NewToken(2)}";

            product.Name = name;
            product.Slug = slug;
            product.Sku = Text("sku", 100);
            product.Summary = Text("summary", 1000);
            product.Description = Text("description", 100000);
            product.ImageUrl = image;
            product.CategoryId = Int("categoryId");
            product.Price = Math.Max(0, Decimal("price"));
            product.SalePrice = OptionalDecimal("salePrice") is { } sale && sale >= 0 ? sale : null;
            product.TrackStock = Bool("trackStock");
            product.Stock = Int("stock");
            product.Weight = Math.Max(0, Decimal("weight"));
            product.RequiresShipping = Bool("requiresShipping");
            product.IsActive = Bool("isActive");
            await Db.SaveAsync(product);

            await SaveVariantsAsync(product.Id);
            Flash = T["digishop.products.saved"];
            return RedirectToPage(new { id = product.Id });
        }

        private async Task SaveVariantsAsync(int productId)
        {
            var ids = Request.Form["variantId"];
            var names = Request.Form["variantName"];
            var skus = Request.Form["variantSku"];
            var prices = Request.Form["variantPrice"];
            var stocks = Request.Form["variantStock"];
            var existing = await Shop.VariantsAsync(productId);
            var kept = new HashSet<int>();

            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i]?.Trim() ?? string.Empty;
                if (name.Length == 0)
                    continue;

                var variantId = int.TryParse(ids.ElementAtOrDefault(i), out var parsed) ? parsed : 0;
                var variant = existing.FirstOrDefault(item => item.Id == variantId) ?? new ProductVariant { ProductId = productId };
                variant.Name = name.Length > 120 ? name[..120] : name;
                variant.Sku = skus.ElementAtOrDefault(i)?.Trim() ?? string.Empty;
                variant.Price = decimal.TryParse(prices.ElementAtOrDefault(i), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var price) && price >= 0 ? price : null;
                variant.Stock = int.TryParse(stocks.ElementAtOrDefault(i), out var stock) ? stock : 0;
                variant.SortOrder = i;
                await Db.SaveAsync(variant);
                kept.Add(variant.Id);
            }

            foreach (var variant in existing.Where(item => !kept.Contains(item.Id)))
                await Db.DeleteAsync<ProductVariant>(variant.Id);
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            foreach (var variant in await Shop.VariantsAsync(id))
                await Db.DeleteAsync<ProductVariant>(variant.Id);
            await Db.DeleteAsync<Product>(id);
            Flash = T["digishop.products.deleted"];
            return RedirectToPage();
        }
    }
}
