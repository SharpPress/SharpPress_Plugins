using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        public const string CartCookie = "digishop_cart";
        public const int SectionSize = 12;
        public const int RelatedSize = 8;

        private readonly IPluginContext _context;
        private readonly ShopService _shop;

        public Storefront(IPluginContext context, ShopService shop)
        {
            _context = context;
            _shop = shop;
        }

        private ITranslator T => _context.Translations;

        private static DateTime Now => DateTime.UtcNow;

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        public static string SafeUrl(string? url)
            => !string.IsNullOrWhiteSpace(url) && ((url.StartsWith('/') && !url.StartsWith("//")) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ? url : string.Empty;

        public static string Iso(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);

        public static string ProductUrl(Product product) => "/shop/product/" + Uri.EscapeDataString(product.Slug);

        public static string CategoryUrl(ShopCategory category) => "/shop/category/" + Uri.EscapeDataString(category.Slug);

        private static readonly byte[] ShopCss = EmbeddedBytes("DigiShop.shop.css");

        private static readonly byte[] ShopJs = EmbeddedBytes("DigiShop.shop.js");

        public static string AssetsHead { get; } = AssetLinks(ShopCss, ShopJs);

        public static string AssetLinks(byte[] css, byte[] js) => $"<link rel=\"stylesheet\" href=\"/digishop-assets/shop.css?v={AssetFingerprint.Of(css)}\" />\n<script src=\"/digishop-assets/shop.js?v={AssetFingerprint.Of(js)}\" defer></script>\n";

        private static byte[] EmbeddedBytes(string name)
        {
            using var stream = typeof(Storefront).Assembly.GetManifestResourceStream(name);
            if (stream == null)
                return Array.Empty<byte>();

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        public string Head => _shop.AssetsHead;

        public static void SetCartCookie(HttpContext http, string token)
            => http.Response.Cookies.Append(CartCookie, token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(30)
            });

        public void Map()
        {
            _context.MapGet("/shop", HomeAsync);
            _context.MapGet("/shop/all", AllAsync);
            _context.MapGet("/shop/search", SearchAsync);
            _context.MapGet("/shop/category/{slug}", CategoryAsync);
            _context.MapGet("/shop/product/{slug}", ProductAsync);
            _context.MapPost("/shop/product/{slug}/review", ReviewAsync);
            _context.MapPost("/shop/cart/add", AddAsync);
            _context.MapGet("/shop/cart", CartAsync);
            _context.MapGet("/shop/cart/summary", SummaryAsync);
            _context.MapPost("/shop/cart/update", UpdateCartAsync);
            _context.MapGet("/shop/checkout", CheckoutAsync);
            _context.MapPost("/shop/checkout", PlaceOrderAsync);
            _context.MapGet("/shop/pay/{gateway}/return", ReturnAsync);
            _context.MapPost("/shop/pay/{gateway}/return", ReturnAsync);
            _context.MapPost("/shop/pay/{gateway}/notify", NotifyAsync);
            _context.MapGet("/shop/order/{number}", OrderAsync);
            MapAccount();
            MapAssets();
            ShareData();
        }

        private void MapAssets()
        {
            static string Text(byte[] bytes) => new StreamReader(new MemoryStream(bytes)).ReadToEnd();

            var css = Text(ShopCss);
            var js = Text(ShopJs);

            async Task Serve(HttpContext http, string body, string type)
            {
                http.Response.ContentType = type;
                http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public, max-age=2592000" : "public, max-age=3600";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                await http.Response.WriteAsync(body);
            }

            _context.MapGet("/digishop-assets/shop.css", (HttpContext http) => Serve(http, css, "text/css; charset=utf-8"));
            _context.MapGet("/digishop-assets/shop.js", (HttpContext http) => Serve(http, js, "text/javascript; charset=utf-8"));
        }

        private void ShareData()
        {
            _context.Pages.Share("digishop.cart", async http => await CartMapAsync(http));
            _context.Pages.Share("digishop.categories", async _ =>
            {
                var index = await _shop.Catalog.IndexAsync();
                return CategoryRows(index, null);
            });
            _context.Pages.Share("digishop.sections", async _ => SectionsMap(await _shop.Catalog.IndexAsync()));
            _context.Pages.Share("digishop.head", _ => Task.FromResult<object?>(Head));
            _context.Pages.Share("digishop.byCategory",async _ => ByCategory(await _shop.Catalog.IndexAsync()));
        }

        private static string Field(HttpContext http)
        {
            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            return $"<input type=\"hidden\" name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\" />";
        }

        private static async Task<bool> ValidAsync(HttpContext http)
        {
            try
            {
                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                return true;
            }
            catch (AntiforgeryValidationException)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return false;
            }
        }

        private static bool WantsJson(HttpContext http)
            => http.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

        private async Task<ShopCart> CartFor(HttpContext http, bool create)
        {
            var cart = await _shop.CartAsync(http.Request.Cookies[CartCookie], create);
            if (create && http.Request.Cookies[CartCookie] != cart.Token)
                SetCartCookie(http, cart.Token);

            return cart;
        }

        private async Task<Dictionary<string, object?>> CartMapAsync(HttpContext http) => await CartMapAsync(await CartFor(http, false));

        private async Task<Dictionary<string, object?>> CartMapAsync(ShopCart cart)
        {
            var view = await _shop.PriceAsync(cart);
            return new Dictionary<string, object?>
            {
                ["count"] = view.Count,
                ["countText"] = T.Number(view.Count),
                ["subtotal"] = _shop.FormatMoney(view.Lines.Sum(line => line.Total)),
                ["url"] = "/shop/cart",
                ["summaryUrl"] = "/shop/cart/summary",
                ["checkoutUrl"] = "/shop/checkout"
            };
        }

        private string Notice(HttpContext http)
        {
            var key = http.Request.Query["notice"].ToString();
            if (string.IsNullOrEmpty(key) || !key.StartsWith("digishop.", StringComparison.Ordinal))
                return string.Empty;
            return $"<p class=\"shop-notice\" role=\"status\">{E(T[key])}</p>";
        }

        private async Task Render(HttpContext http, string[] templates, string title, string body, Dictionary<string, object?> data, int status = 200,
            string? robots = null, string? canonical = null, IReadOnlyList<PageLink>? crumbs = null, string? description = null, string? image = null, string? ogType = null, IReadOnlyList<object>? structuredData = null)
        {
            var html = $"<div class=\"digishop\">{body}</div>";
            data["html"] = html;
            data["currency"] = _shop.Currency;
            data["antiforgery"] = Field(http);
            data["notice"] = Notice(http);
            data["cart"] = await CartMapAsync(http);
            data["breadcrumbs"] = Rows(crumbs ?? Array.Empty<PageLink>(), link => new Dictionary<string, object?> { ["label"] = link.Label, ["url"] = link.Url });
            data["shopUrl"] = "/shop";
            data["searchUrl"] = "/shop/search";
            data["assetsHead"] = Head;
            data["accountUrl"] = AccountUrl(http.Request.PathBase.Value ?? string.Empty);
            data["signedIn"] = SignedInName(http).Length > 0;
            _shop.RememberSite(BaseUrl(http));

            await _context.Pages.WritePageAsync(http, new PluginPage
            {
                Title = title,
                Body = html,
                Templates = templates.Select(name => "shop/" + name).ToList(),
                Data = data,
                StatusCode = status,
                BodyClass = "digishop-page",
                Head = Head,
                Robots = robots,
                CanonicalPath = canonical,
                Breadcrumbs = crumbs ?? Array.Empty<PageLink>(),
                Description = description,
                Image = image,
                OgType = ogType,
                StructuredData = structuredData ?? Array.Empty<object>()
            });
        }

        private static List<IReadOnlyDictionary<string, object?>> Rows<TItem>(IEnumerable<TItem> items, Func<TItem, Dictionary<string, object?>> map)
            => items.Select(item => (IReadOnlyDictionary<string, object?>)map(item)).ToList();

        private async Task NotFound(HttpContext http, string titleKey)
        {
            var index = await _shop.Catalog.IndexAsync();
            var body = new StringBuilder();
            body.Append(Toolbar(http, string.Empty));
            body.Append($"<div class=\"shop-empty\"><h1>{E(T[titleKey])}</h1><p>{E(T["digishop.shop.notFoundHelp"])}</p><p><a class=\"shop-button\" href=\"/shop\">{E(T["digishop.shop.back"])}</a></p></div>");
            var newest = index.Newest(4);
            if (newest.Count > 0)
                body.Append(Section(T["digishop.home.newest"], "/shop/all", newest));
            await Render(http, new[] { "notfound" }, T[titleKey], body.ToString(), new Dictionary<string, object?>
            {
                ["title"] = T[titleKey],
                ["products"] = ProductRows(newest)
            }, 404);
        }

        private Dictionary<string, object?> ProductData(CatalogProduct item, bool full)
        {
            var product = item.Product;
            var now = Now;
            var inStock = item.InStock(_shop.Settings.AllowBackorders);
            var lowest = item.LowestPrice(now);
            var data = new Dictionary<string, object?>
            {
                ["id"] = product.Id,
                ["name"] = product.Name,
                ["url"] = ProductUrl(product),
                ["image"] = SafeUrl(item.Gallery.FirstOrDefault()),
                ["brand"] = product.Brand,
                ["brandUrl"] = product.Brand.Length > 0 ? "/shop/all?brand=" + Uri.EscapeDataString(product.Brand) : string.Empty,
                ["sku"] = product.Sku,
                ["summary"] = product.Summary,
                ["category"] = item.Category?.Name ?? string.Empty,
                ["categoryUrl"] = item.Category == null ? string.Empty : CategoryUrl(item.Category),
                ["price"] = _shop.FormatMoney(lowest),
                ["regularPrice"] = _shop.FormatMoney(product.Price),
                ["onSale"] = product.IsOnSale(now),
                ["discount"] = product.DiscountPercent(now),
                ["discountText"] = product.DiscountPercent(now) > 0 ? T.Get("digishop.product.percentOff", new { percent = T.Number(product.DiscountPercent(now)) }) : string.Empty,
                ["saleEnds"] = product.IsOnSale(now) && product.SaleEndsAt is { } ends ? Iso(ends) : string.Empty,
                ["inStock"] = inStock,
                ["lowStock"] = product.TrackStock && inStock && item.Stock > 0 && item.Stock <= _shop.Settings.LowStockThreshold,
                ["stock"] = item.Stock,
                ["hasVariants"] = item.Variants.Count > 0,
                ["featured"] = product.IsFeatured,
                ["sold"] = product.SoldCount,
                ["rating"] = item.Rating.Average,
                ["ratingCount"] = item.Rating.Count,
                ["amount"] = lowest,
                ["addUrl"] = "/shop/cart/add",
                ["actions"] = CardSections(item),
                ["card"] = Card(item),
                ["specs"] = Rows(item.Attributes, attribute => new Dictionary<string, object?> { ["name"] = attribute.Name, ["value"] = attribute.Value }),
                ["variants"] = Rows(item.Variants, variant => new Dictionary<string, object?>
                {
                    ["id"] = variant.Id,
                    ["name"] = variant.Name,
                    ["price"] = _shop.FormatMoney(Pricing.UnitPrice(product, variant, now)),
                    ["inStock"] = !product.TrackStock || _shop.Settings.AllowBackorders || variant.Stock > 0
                })
            };

            if (full)
            {
                data["description"] = product.Description;
                data["gallery"] = item.Gallery.Select(SafeUrl).Where(url => url.Length > 0).ToList();
                data["images"] = Rows(item.Gallery.Select(SafeUrl).Where(url => url.Length > 0), url => new Dictionary<string, object?> { ["url"] = url, ["alt"] = item.Images.FirstOrDefault(image => image.Url == url)?.Alt ?? product.Name });
            }

            return data;
        }

        public const int CategorySize = 24;

        private Dictionary<string, object?> ByCategory(CatalogIndex index)
        {
            var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var category in index.Categories)
            {
                var ids = index.WithDescendants(category.Id);
                map[category.Slug] = ProductRows(index.Products.Where(item => ids.Contains(item.Product.CategoryId)).OrderBy(item => item.LowestPrice(index.Now)).Take(CategorySize));
            }
            return map;
        }

        private List<IReadOnlyDictionary<string, object?>> ProductRows(IEnumerable<CatalogProduct> items) => Rows(items, item => ProductData(item, false));

        private List<IReadOnlyDictionary<string, object?>> CategoryRows(CatalogIndex index, int? currentId)
            => Rows(index.Categories.Where(category => category.ParentId == 0 || category.ParentId == category.Id || index.Categories.All(parent => parent.Id != category.ParentId)), category => CategoryRow(index, category, currentId, 0));

        private Dictionary<string, object?> CategoryRow(CatalogIndex index, ShopCategory category, int? currentId, int depth)
            => new()
            {
                ["id"] = category.Id,
                ["name"] = category.Name,
                ["slug"] = category.Slug,
                ["url"] = CategoryUrl(category),
                ["image"] = SafeUrl(category.ImageUrl),
                ["description"] = category.Description,
                ["count"] = index.CountIn(category.Id),
                ["current"] = category.Id == currentId,
                ["children"] = depth >= 3 ? new List<IReadOnlyDictionary<string, object?>>() : Rows(index.Children(category.Id), child => CategoryRow(index, child, currentId, depth + 1))
            };

        private Dictionary<string, object?> SectionsMap(CatalogIndex index)
        {
            var deals = index.Deals(SectionSize);
            return new Dictionary<string, object?>
            {
                ["deals"] = ProductRows(deals),
                ["dealsEnd"] = index.DealsEnd(SectionSize) is { } dealsEnd ? Iso(dealsEnd) : string.Empty,
                ["dealsUrl"] = "/shop/all?sale=1&sort=discount",
                ["newest"] = ProductRows(index.Newest(SectionSize)),
                ["newestUrl"] = "/shop/all?sort=newest",
                ["bestSellers"] = ProductRows(index.BestSellers(SectionSize)),
                ["bestSellersUrl"] = "/shop/all?sort=popular",
                ["featured"] = ProductRows(index.Featured(SectionSize)),
                ["allUrl"] = "/shop/all"
            };
        }
    }
}
