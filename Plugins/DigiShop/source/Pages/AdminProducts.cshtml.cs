using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Pages;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public sealed record ProductRowView(Product Product, ListView List, int Stock, int LowStockThreshold, ShopService Shop, SharpPress.Localization.ITranslator T);

    public sealed record QuickEditForm(int Id, string Name, string Slug, string Sku, string Price, string SalePrice, string Stock, bool Active, int CategoryId, bool Featured, bool TrackStock, IReadOnlyList<ShopCategory> Categories, string? Error, SharpPress.Localization.ITranslator T);

    public class AdminProductsModel : ShopPageModel
    {
        public AdminProductsModel(IUserService users) : base(users)
        {
        }

        public const string UndoKey = "DigiShopUndo";

        public IReadOnlyList<Product> Products { get; private set; } = Array.Empty<Product>();
        public IReadOnlyList<ShopCategory> Categories { get; private set; } = Array.Empty<ShopCategory>();
        public Product? Editing { get; private set; }
        public static readonly string[] ProductTabs = { "details", "stock", "variants", "gallery", "specs" };
        public string ActiveTab { get; private set; } = "details";
        public IReadOnlyList<ProductVariant> Variants { get; private set; } = Array.Empty<ProductVariant>();
        public IReadOnlyList<ProductImage> Images { get; private set; } = Array.Empty<ProductImage>();
        public IReadOnlyList<ProductAttribute> Attributes { get; private set; } = Array.Empty<ProductAttribute>();
        public bool LowStockOnly { get; private set; }
        public bool InTrash { get; private set; }
        public IReadOnlyList<int> UndoIds { get; private set; } = Array.Empty<int>();
        public ILookup<int, ProductVariant> AllVariants { get; private set; } = Array.Empty<ProductVariant>().ToLookup(variant => variant.ProductId);
        public IReadOnlyList<(string Tab, string Title, string Html)> Sections { get; private set; } = Array.Empty<(string, string, string)>();
        public const string SectionTabPrefix = "x-";

        private IEnumerable<string> AllTabs() => ProductTabs.Concat(Shop.EditorSections().Select(section => SectionTabPrefix + section.Key));

        private async Task<IReadOnlyList<(string Tab, string Title, string Html)>> SectionsAsync(Product product)
        {
            var list = new List<(string, string, string)>();
            foreach (var section in Shop.EditorSections())
            {
                try
                {
                    list.Add((SectionTabPrefix + section.Key, section.Title, await section.HtmlAsync(product)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    DigiShopPlugin.Context?.Logger.LogError($"DigiShop: the product editor section '{section.Key}' failed: {ex.Message}");
                }
            }
            return list;
        }

        public int StockOf(Product product) => ShopService.StockOf(product, AllVariants[product.Id]);

        public ProductRowView RowView(Product product, ListView list)
            => new(product, list, StockOf(product), Shop.Settings.LowStockThreshold, Shop, T);

        public static IReadOnlyList<int> ParseIds(string? raw)
            => (raw ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0)
                .ToList();

        public static bool TryInt(string? raw, out int value)
            => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        public static string? QuickProblem(string name, decimal? price, bool salePresent, decimal? salePrice, bool trackStock, int? stock, bool categoryExists)
        {
            if (name.Length == 0)
                return "digishop.products.nameRequired";
            if (price is null or < 0)
                return "digishop.products.badNumber";
            if (salePresent)
            {
                if (salePrice is null or < 0)
                    return "digishop.products.badNumber";
                if (salePrice >= price)
                    return "digishop.products.salePriceHigh";
            }
            if (trackStock && stock is null or < 0)
                return "digishop.products.badNumber";
            if (!categoryExists)
                return "digishop.products.badCategory";
            return null;
        }

        public async Task<IActionResult> OnGetAsync(int? id, bool create = false, bool lowStock = false, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Categories = await Shop.CategoriesAsync();
            ActiveTab = AdminTabs.Pick(tab, "details", AllTabs().ToArray());
            if (create)
                Editing = new Product();
            else if (id is { } productId)
            {
                Editing = await Db.GetAsync<Product>(productId);
                if (Editing == null)
                    return RedirectToPage();
                if (Editing.TrashedAt != null)
                {
                    FlashError = T["digishop.products.inTrash"];
                    return RedirectToPage(new { status = "trash" });
                }
                Variants = await Shop.VariantsAsync(productId);
                Images = await Shop.ImagesAsync(productId);
                Attributes = await Shop.AttributesAsync(productId);
            }

            if (Editing != null)
                Sections = await SectionsAsync(Editing);

            LowStockOnly = lowStock;
            var threshold = Shop.Settings.LowStockThreshold;
            AllVariants = await Shop.AllVariantsAsync();
            var query = ListQuery.From(Request.Query);
            if (lowStock && query.Status.Length == 0)
                query = query with { Status = "lowstock" };
            InTrash = query.Status == "trash";
            UndoIds = ParseIds(TempData[UndoKey] as string);
            var options = HttpContext.RequestServices.GetService<IScreenOptionsStore>()?.Get(User.Identity?.Name, Screen) ?? ScreenOptions.Default;
            var result = ListTable.Apply(await Db.GetAllAsync<Product>(), query, Definition(T, this, threshold), Request.PathBase + "/admin/shop/products", options);
            Products = result.Rows;
            List = result.View.With(InTrash
                ? new[]
                {
                    new ListBulkAction("restore", T["digishop.products.restore"]),
                    new ListBulkAction("delete", T["digishop.products.deletePermanently"], T["digishop.products.confirmBulkDelete"])
                }
                : new[]
                {
                    new ListBulkAction("show", T["digishop.products.bulkShow"]),
                    new ListBulkAction("hide", T["digishop.products.bulkHide"]),
                    new ListBulkAction("trash", T["digishop.products.moveToTrash"])
                }, T["digishop.products.search"], T["digishop.products.notFound"]);
            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int id, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var activeTab = AdminTabs.Pick(tab, "details", AllTabs().ToArray());
            var product = id > 0 ? await Db.GetAsync<Product>(id) : new Product();
            if (product == null)
                return RedirectToPage();
            if (product.TrashedAt != null)
            {
                FlashError = T["digishop.products.inTrash"];
                return RedirectToPage(new { status = "trash" });
            }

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
            var problems = new List<string>();
            foreach (var section in Shop.EditorSections())
            {
                try
                {
                    if (await section.SaveAsync(product, Request.Form) is { Length: > 0 } problem)
                        problems.Add(problem);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    DigiShopPlugin.Context?.Logger.LogError($"DigiShop: the product editor section '{section.Key}' failed to save: {ex.Message}");
                    problems.Add(T.Get("digishop.products.sectionFailed", new { section = section.Title }));
                }
            }

            Flash = T["digishop.products.saved"];
            if (problems.Count > 0)
                FlashError = string.Join(' ', problems);
            return RedirectToPage(new { id = product.Id, tab = activeTab });
        }

        public async Task<IActionResult> OnGetQuickEditAsync(int id)
        {
            if (!await IsAdminAsync())
                return Forbid();

            var product = await Db.GetAsync<Product>(id);
            if (product == null)
                return NotFound();
            if (product.TrashedAt != null)
                return StatusCode(StatusCodes.Status409Conflict, T["digishop.products.inTrash"]);

            return Fragment("_ProductQuickEdit", await QuickFormAsync(product.Id, product.Name, product.Slug, product.Sku, Plain(product.Price), product.SalePrice is { } sale ? Plain(sale) : string.Empty, product.Stock.ToString(CultureInfo.InvariantCulture), product.IsActive, product.CategoryId, product.IsFeatured, product.TrackStock, null));
        }

        public async Task<IActionResult> OnPostQuickSaveAsync(int id, string? name, string? slug, string? sku, string? price, string? salePrice, string? stock, bool active, int categoryId, bool featured)
        {
            if (!await IsAdminAsync())
                return Forbid();

            var product = await Db.GetAsync<Product>(id);
            if (product == null)
                return NotFound();
            if (product.TrashedAt != null)
                return StatusCode(StatusCodes.Status409Conflict, T["digishop.products.inTrash"]);

            var cleanName = Clip(name, 200);
            var cleanSku = Clip(sku, 100);
            decimal? amount = TryMoney(price, out var parsedPrice) ? parsedPrice : null;

            var salePresent = !string.IsNullOrWhiteSpace(salePrice);
            decimal? sale = salePresent && TryMoney(salePrice, out var parsedSale) ? parsedSale : null;
            int? count = product.TrackStock && TryInt(stock, out var parsedStock) ? parsedStock : null;
            var categories = await Shop.CategoriesAsync();
            var categoryExists = categoryId == 0 || categories.Any(category => category.Id == categoryId);

            var problem = QuickProblem(cleanName, amount, salePresent, sale, product.TrackStock, count, categoryExists);
            if (problem != null)
                return Fragment("_ProductQuickEdit", await QuickFormAsync(id, cleanName, Clip(slug, 200), cleanSku, price ?? string.Empty, salePrice ?? string.Empty, stock ?? string.Empty, active, categoryId, featured, product.TrackStock, T[problem]), StatusCodes.Status422UnprocessableEntity);

            var wanted = Slugify(string.IsNullOrWhiteSpace(slug) ? cleanName : Clip(slug, 200));
            var taken = await Db.FindAsync<Product>(item => item.Slug == wanted);
            if (taken != null && taken.Id != product.Id)
                wanted = $"{wanted}-{ShopService.NewToken(2)}";

            product.Name = cleanName;
            product.Slug = wanted;
            product.Sku = cleanSku;
            product.Price = amount.GetValueOrDefault();
            product.SalePrice = sale;
            if (product.TrackStock)
                product.Stock = count.GetValueOrDefault();
            product.IsActive = active;
            product.CategoryId = categoryId;
            product.IsFeatured = featured;
            await Db.SaveAsync(product);

            return Fragment("_ProductRow", RowView(product, await RowListAsync()));
        }

        private static string Clip(string? value, int max)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        private async Task<QuickEditForm> QuickFormAsync(int id, string name, string slug, string sku, string price, string salePrice, string stock, bool active, int categoryId, bool featured, bool trackStock, string? error)
            => new(id, name, slug, sku, price, salePrice, stock, active, categoryId, featured, trackStock, await Shop.CategoriesAsync(), error, T);

        private async Task<ListView> RowListAsync()
        {
            AllVariants = await Shop.AllVariantsAsync();
            var options = HttpContext.RequestServices.GetService<IScreenOptionsStore>()?.Get(User.Identity?.Name, Screen) ?? ScreenOptions.Default;
            return ListTable.Apply(Array.Empty<Product>(), ListQuery.From(Request.Query), Definition(T, this, Shop.Settings.LowStockThreshold), Request.PathBase + "/admin/shop/products", options).View;
        }

        private PartialViewResult Fragment<TView>(string view, TView model, int status = StatusCodes.Status200OK)
            => new()
            {
                ViewName = view,
                StatusCode = status,
                ViewData = new ViewDataDictionary<TView>(new EmptyModelMetadataProvider(), ModelState) { Model = model }
            };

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

        public const string Screen = "digishop-products";

        public ListView List { get; private set; } = null!;

        public static ListDefinition<Product> Definition(SharpPress.Localization.ITranslator t, AdminProductsModel page, int threshold)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<Product>("name", t["digishop.products.name"], product => product.Name.ToLowerInvariant(), Primary: true),
                    new ListColumn<Product>("sku", t["digishop.products.sku"], product => product.Sku.ToLowerInvariant()),
                    new ListColumn<Product>("price", t["digishop.products.price"], product => product.PriceNow()),
                    new ListColumn<Product>("stock", t["digishop.products.stock"], product => product.TrackStock ? page.StockOf(product) : int.MaxValue),
                    new ListColumn<Product>("status", t["digishop.common.status"])
                },
                Statuses = new[]
                {
                    new ListStatus<Product>("all", t["digishop.products.all"], product => product.TrashedAt == null),
                    new ListStatus<Product>("onsale", t["digishop.products.onSale"], product => product.IsActive && product.TrashedAt == null),
                    new ListStatus<Product>("hidden", t["digishop.products.hidden"], product => !product.IsActive && product.TrashedAt == null),
                    new ListStatus<Product>("lowstock", t["digishop.products.lowStock"], product => product.TrackStock && product.TrashedAt == null && page.StockOf(product) <= threshold),
                    new ListStatus<Product>("trash", t["digishop.products.trash"], product => product.TrashedAt != null)
                },
                Search = (product, text) => ListTable.Contains(product.Name, text) || ListTable.Contains(product.Sku, text) || ListTable.Contains(product.Summary, text),
                DefaultOrderBy = "name"
            };

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, int[]? ids)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var done = 0;
            var trashed = new List<int>();
            foreach (var id in (ids ?? Array.Empty<int>()).Distinct())
            {
                switch (bulkAction)
                {
                    case "trash":
                        if (await Trash.TrashAsync(id))
                        {
                            trashed.Add(id);
                            done++;
                        }
                        break;
                    case "restore":
                        if (await Trash.RestoreAsync(id))
                            done++;
                        break;
                    case "delete":
                        if (await Trash.DeletePermanentlyAsync(id))
                            done++;
                        break;
                    case "show":
                        if (await SetVisibleAsync(id, true))
                            done++;
                        break;
                    case "hide":
                        if (await SetVisibleAsync(id, false))
                            done++;
                        break;
                }
            }

            if (done > 0 && bulkAction == "trash")
            {
                Flash = T.Plural("digishop.products.bulkTrash", done);
                TempData[UndoKey] = string.Join(",", trashed);
            }
            else if (done > 0 && bulkAction == "restore")
                Flash = T.Plural("digishop.products.bulkRestore", done);
            else if (done > 0 && bulkAction is "delete" or "show" or "hide")
                Flash = T.Plural("digishop.products.bulk." + bulkAction, done);
            return RedirectToPage();
        }

        private async Task<bool> SetVisibleAsync(int id, bool visible)
        {
            var product = await Db.GetAsync<Product>(id);
            if (product == null || product.TrashedAt != null || product.IsActive == visible)
                return false;

            product.IsActive = visible;
            await Db.SaveAsync(product);
            return true;
        }

        public async Task<IActionResult> OnPostTrashAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (await Trash.TrashAsync(id))
            {
                Flash = T.Plural("digishop.products.bulkTrash", 1);
                TempData[UndoKey] = id.ToString(CultureInfo.InvariantCulture);
            }
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRestoreAsync(int[]? ids)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var done = 0;
            foreach (var id in (ids ?? Array.Empty<int>()).Distinct())
            {
                if (await Trash.RestoreAsync(id))
                    done++;
            }
            if (done > 0)
                Flash = T.Plural("digishop.products.bulkRestore", done);
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (await Trash.DeletePermanentlyAsync(id))
                Flash = T["digishop.products.deleted"];
            return RedirectToPage(new { status = "trash" });
        }

        public async Task<IActionResult> OnPostEmptyTrashAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var done = await Trash.EmptyAsync(expiredOnly: false);
            if (done > 0)
                Flash = T.Plural("digishop.products.bulk.delete", done);
            return RedirectToPage(new { status = "trash" });
        }
    }
}
