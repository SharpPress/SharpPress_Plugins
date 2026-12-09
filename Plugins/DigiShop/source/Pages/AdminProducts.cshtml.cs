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
        public static readonly string[] ProductTabs = { "details", "stock", "variants", "gallery", "specs" };
        public string ActiveTab { get; private set; } = "details";
        public IReadOnlyList<ProductVariant> Variants { get; private set; } = Array.Empty<ProductVariant>();
        public IReadOnlyList<ProductImage> Images { get; private set; } = Array.Empty<ProductImage>();
        public IReadOnlyList<ProductAttribute> Attributes { get; private set; } = Array.Empty<ProductAttribute>();
        public bool LowStockOnly { get; private set; }
        public ILookup<int, ProductVariant> AllVariants { get; private set; } = Array.Empty<ProductVariant>().ToLookup(variant => variant.ProductId);

        public int StockOf(Product product) => ShopService.StockOf(product, AllVariants[product.Id]);

        public async Task<IActionResult> OnGetAsync(int? id, bool create = false, bool lowStock = false, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Categories = await Shop.CategoriesAsync();
            ActiveTab = AdminTabs.Pick(tab, "details", ProductTabs);
            if (create)
                Editing = new Product();
            else if (id is { } productId)
            {
                Editing = await Db.GetAsync<Product>(productId);
                if (Editing == null)
                    return RedirectToPage();
                Variants = await Shop.VariantsAsync(productId);
                Images = await Shop.ImagesAsync(productId);
                Attributes = await Shop.AttributesAsync(productId);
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

        public async Task<IActionResult> OnPostSaveAsync(int id, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var activeTab = AdminTabs.Pick(tab, "details", ProductTabs);
            var product = id > 0 ? await Db.GetAsync<Product>(id) : new Product();
            if (product == null)
                return RedirectToPage();

            var name = Text("name", 200);
            var image = Text("imageUrl", 500);
            if (name.Length == 0)
            {
                FlashError = T["digishop.products.nameRequired"];
                return RedirectToPage(new { id = id > 0 ? id : (int?)null, create = id == 0, tab = activeTab });
            }

            if (!IsSafeImage(image) || Request.Form["galleryUrl"].Any(url => !IsSafeImage(url?.Trim() ?? string.Empty)))
            {
                FlashError = T["digishop.products.badImage"];
                return RedirectToPage(new { id = id > 0 ? id : (int?)null, create = id == 0, tab = activeTab });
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
            product.Brand = Text("brand", 120);
            product.IsFeatured = Bool("isFeatured");
            product.SaleStartsAt = Date("saleStartsAt");
            product.SaleEndsAt = Date("saleEndsAt");
            if (product.SaleStartsAt is { } starts && product.SaleEndsAt is { } ends && ends <= starts)
            {
                FlashError = T["digishop.products.badSaleDates"];
                return RedirectToPage(new { id = id > 0 ? id : (int?)null, create = id == 0, tab = activeTab });
            }
            await Db.SaveAsync(product);

            await SaveVariantsAsync(product.Id);
            await SaveImagesAsync(product.Id);
            await SaveAttributesAsync(product.Id);
            Flash = T["digishop.products.saved"];
            return RedirectToPage(new { id = product.Id, tab = activeTab });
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

        private async Task SaveImagesAsync(int productId)
        {
            var existing = await Shop.ImagesAsync(productId);
            var count = Request.Form["galleryUrl"].Count;
            var saved = 0;
            for (var i = 0; i < count; i++)
            {
                var url = Item("galleryUrl", i, 500);
                if (url.Length == 0)
                    continue;
                var image = existing.ElementAtOrDefault(saved) ?? new ProductImage { ProductId = productId };
                image.Url = url;
                image.Alt = Item("galleryAlt", i, 200);
                image.SortOrder = saved++;
                await Db.SaveAsync(image);
            }

            foreach (var image in existing.Skip(saved))
                await Db.DeleteAsync<ProductImage>(image.Id);
        }

        private async Task SaveAttributesAsync(int productId)
        {
            var existing = await Shop.AttributesAsync(productId);
            var count = Request.Form["specName"].Count;
            var saved = 0;
            for (var i = 0; i < count; i++)
            {
                var name = Item("specName", i, 120);
                var value = Item("specValue", i, 200);
                if (name.Length == 0 || value.Length == 0)
                    continue;
                var attribute = existing.ElementAtOrDefault(saved) ?? new ProductAttribute { ProductId = productId };
                attribute.Name = name;
                attribute.Value = value;
                attribute.SortOrder = saved++;
                await Db.SaveAsync(attribute);
            }

            foreach (var attribute in existing.Skip(saved))
                await Db.DeleteAsync<ProductAttribute>(attribute.Id);
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            foreach (var variant in await Shop.VariantsAsync(id))
                await Db.DeleteAsync<ProductVariant>(variant.Id);
            foreach (var image in await Shop.ImagesAsync(id))
                await Db.DeleteAsync<ProductImage>(image.Id);
            foreach (var attribute in await Shop.AttributesAsync(id))
                await Db.DeleteAsync<ProductAttribute>(attribute.Id);
            await Db.DeleteAsync<Product>(id);
            Flash = T["digishop.products.deleted"];
            return RedirectToPage();
        }
    }
}
