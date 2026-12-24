using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Wishlist
{
    public sealed class WishPages : IShopAssets, IProductCardSection, IProductSection, IAccountTab
    {
        public const string GuestCookie = "digishop_wishlist";
        public const string PageUrl = "/shop/wishlist";
        private const string Heart = "<svg viewBox=\"0 0 24 24\" width=\"18\" height=\"18\" aria-hidden=\"true\" focusable=\"false\"><path d=\"M12 20.5 4.6 13a4.9 4.9 0 0 1 7-6.9l.4.5.4-.5a4.9 4.9 0 0 1 7 6.9z\"/></svg>";

        private static readonly string Css = Asset("Wishlist.wishlist.css");
        private static readonly string Js = Asset("Wishlist.wishlist.js");

        private readonly IPluginContext _context;
        private readonly WishStore _store;

        public WishPages(IPluginContext context, WishStore store)
        {
            _context = context;
            _store = store;
        }

        private ITranslator T => _context.Translations;

        private IShopPages Pages => _context.Plugins.Get<IShopPages>() ?? throw new InvalidOperationException("DigiShop is not running.");

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        private static string Asset(string name)
        {
            using var stream = typeof(WishPages).Assembly.GetManifestResourceStream(name);
            return stream == null ? string.Empty : new StreamReader(stream).ReadToEnd();
        }

        public string Head { get; } =
            $"<link rel=\"stylesheet\" href=\"/wishlist-assets/wishlist.css?v={AssetFingerprint.Of(Encoding.UTF8.GetBytes(Css))}\" />\n<script src=\"/wishlist-assets/wishlist.js?v={AssetFingerprint.Of(Encoding.UTF8.GetBytes(Js))}\" defer></script>\n";

        public string Key => "wishlist";
        public string Label => T["wishlist.title"];
        public string Url => PageUrl;
        public ProductPlace Place => ProductPlace.BuyBox;

        public void Map()
        {
            _context.MapGet(PageUrl, PageAsync);
            _context.MapGet(PageUrl + "/state", StateAsync);
            _context.MapPost(PageUrl + "/toggle", ToggleAsync);
            _context.MapPost(PageUrl + "/share", ShareAsync);
            _context.MapGet(PageUrl + "/shared/{key}", SharedAsync);
            _context.MapGet("/wishlist-assets/wishlist.css", (HttpContext http) => ServeAsync(http, Css, "text/css; charset=utf-8"));
            _context.MapGet("/wishlist-assets/wishlist.js", (HttpContext http) => ServeAsync(http, Js, "text/javascript; charset=utf-8"));
        }

        private static Task ServeAsync(HttpContext http, string body, string type)
        {
            http.Response.ContentType = type;
            http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public, max-age=2592000" : "public, max-age=3600";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return http.Response.WriteAsync(body);
        }

        private static string UserName(HttpContext http) => http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;

        private async Task<string> OwnerAsync(HttpContext http, bool create)
        {
            var token = http.Request.Cookies[GuestCookie];
            var guest = WishStore.IsToken(token) ? WishStore.GuestOwner(token!) : string.Empty;
            var user = UserName(http);
            if (user.Length > 0)
            {
                var owner = WishStore.UserOwner(user);
                if (guest.Length > 0)
                {
                    await _store.MergeAsync(guest, owner);
                    http.Response.Cookies.Delete(GuestCookie);
                }
                return owner;
            }

            if (guest.Length > 0 || !create)
                return guest;

            var fresh = WishStore.NewToken();
            http.Response.Cookies.Append(GuestCookie, fresh, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(WishStore.GuestDays)
            });
            return WishStore.GuestOwner(fresh);
        }

        private string Button(int productId, string name, bool saved, bool hidden, string type)
            => $"<button type=\"{type}\" class=\"shop-button-quiet wishlist-button\" data-wishlist=\"{productId.ToString(CultureInfo.InvariantCulture)}\" aria-pressed=\"{(saved ? "true" : "false")}\"{(hidden ? " hidden" : "")}>{Heart}<span>{E(T["wishlist.save"])}</span><span class=\"shop-sr\"> {E(name)}</span></button>";

        public string Html(ProductInfo product) => Button(product.Id, product.Name, false, true, "button");

        public async Task<string> HtmlAsync(HttpContext http, ProductInfo product)
        {
            var saved = (await _store.ProductsAsync(await OwnerAsync(http, false))).Contains(product.Id);
            return $"<form method=\"post\" action=\"{PageUrl}/toggle\" hx-boost=\"false\">{Pages.AntiforgeryField(http)}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><input type=\"hidden\" name=\"back\" value=\"product\" />{Button(product.Id, product.Name, saved, false, "submit")}</form><p class=\"shop-help wishlist-status\" role=\"status\" aria-live=\"polite\" data-wishlist-status></p>";
        }

        private async Task StateAsync(HttpContext http)
        {
            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            http.Response.Headers.CacheControl = "no-store";
            await http.Response.WriteAsJsonAsync(new Dictionary<string, object?>
            {
                ["ids"] = await _store.ProductsAsync(await OwnerAsync(http, false)),
                ["field"] = tokens.FormFieldName,
                ["token"] = tokens.RequestToken
            });
        }

        private async Task ToggleAsync(HttpContext http)
        {
            if (!await Pages.ValidateAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var json = http.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
            var id = int.TryParse(form["productId"], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            var product = _context.Plugins.Get<IShop>() is { } shop ? (await shop.ProductInfoAsync(new[] { id })).FirstOrDefault() : null;
            var owner = await OwnerAsync(http, true);
            var known = product != null || (await _store.ProductsAsync(owner)).Contains(id);
            var saved = known ? await _store.ToggleAsync(owner, id) : null;
            if (json)
            {
                http.Response.Headers.CacheControl = "no-store";
                http.Response.StatusCode = !known ? StatusCodes.Status404NotFound : saved == null ? StatusCodes.Status409Conflict : StatusCodes.Status200OK;
                await http.Response.WriteAsJsonAsync(new Dictionary<string, object?>
                {
                    ["saved"] = saved == true,
                    ["message"] = T[!known ? "wishlist.missing" : saved == null ? "wishlist.full" : saved == true ? "wishlist.added" : "wishlist.removed"]
                });
                return;
            }

            http.Response.Redirect(form["back"] == "product" && product != null ? product.Url : PageUrl);
        }

        private async Task ShareAsync(HttpContext http)
        {
            if (!await Pages.ValidateAsync(http))
                return;

            var owner = await OwnerAsync(http, false);
            if (owner.Length > 0)
            {
                if ((await http.Request.ReadFormAsync())["stop"] == "1")
                    await _store.StopSharingAsync(owner);
                else
                    await _store.ShareAsync(owner);
            }

            http.Response.Redirect(PageUrl);
        }

        private async Task PageAsync(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await OwnerAsync(http, false);
            var products = await ProductsAsync(owner);
            var body = new StringBuilder($"<header class=\"shop-head\"><h1>{E(T["wishlist.title"])}</h1></header>");
            if (products.Count == 0)
            {
                body.Append(Empty("wishlist.empty"));
            }
            else
            {
                body.Append(List(http, products, true));
                var key = await _store.ShareKeyAsync(owner);
                var field = Pages.AntiforgeryField(http);
                body.Append($"<section class=\"wishlist-share\"><h2>{E(T["wishlist.share"])}</h2>");
                if (key.Length == 0)
                {
                    body.Append($"<p class=\"shop-help\">{E(T["wishlist.shareHelp"])}</p><form method=\"post\" action=\"{PageUrl}/share\">{field}<button type=\"submit\" class=\"shop-button-quiet\">{E(T["wishlist.makeLink"])}</button></form>");
                }
                else
                {
                    var link = _context.Pages.SiteUrl(http).TrimEnd('/') + PageUrl + "/shared/" + key;
                    body.Append($"<div class=\"shop-field\"><label for=\"wishlist-link\">{E(T["wishlist.link"])}</label><input id=\"wishlist-link\" type=\"text\" readonly dir=\"ltr\" value=\"{E(link)}\" /></div>");
                    body.Append($"<div class=\"wishlist-share-actions\"><button type=\"button\" data-wishlist-copy=\"wishlist-link\" data-copied=\"{E(T["wishlist.copied"])}\" hidden>{E(T["wishlist.copy"])}</button><form method=\"post\" action=\"{PageUrl}/share\">{field}<input type=\"hidden\" name=\"stop\" value=\"1\" /><button type=\"submit\" class=\"shop-button-quiet\">{E(T["wishlist.stop"])}</button></form></div>");
                }
                body.Append("</section>");
            }

            await Pages.WriteAsync(http, T["wishlist.title"], body.ToString(), "wishlist");
        }

        private async Task SharedAsync(HttpContext http, string key)
        {
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers["X-Robots-Tag"] = "noindex";
            var owner = await _store.OwnerOfAsync(key);
            var products = await ProductsAsync(owner);
            var body = $"<header class=\"shop-head\"><h1>{E(T["wishlist.sharedTitle"])}</h1></header>";
            body += products.Count == 0 ? Empty(owner.Length == 0 ? "wishlist.sharedGone" : "wishlist.sharedEmpty") : List(http, products, false);
            await Pages.WriteAsync(http, T["wishlist.sharedTitle"], body, status: owner.Length == 0 ? StatusCodes.Status404NotFound : StatusCodes.Status200OK);
        }

        private async Task<IReadOnlyList<ProductInfo>> ProductsAsync(string owner)
            => _context.Plugins.Get<IShop>() is { } shop ? await shop.ProductInfoAsync((await _store.ProductsAsync(owner)).ToList()) : Array.Empty<ProductInfo>();

        private string Empty(string key)
            => $"<div class=\"shop-empty\"><p>{E(T[key])}</p><p><a class=\"shop-button\" href=\"/shop/all\">{E(T["wishlist.browse"])}</a></p></div>";

        private string List(HttpContext http, IReadOnlyList<ProductInfo> products, bool own)
        {
            var field = Pages.AntiforgeryField(http);
            var html = new StringBuilder("<ul class=\"wishlist-items\">");
            foreach (var product in products)
            {
                html.Append("<li class=\"wishlist-item\">");
                html.Append($"<a class=\"wishlist-media\" href=\"{E(product.Url)}\" tabindex=\"-1\" aria-hidden=\"true\">{(product.Image.Length > 0 ? $"<img src=\"{E(product.Image)}\" alt=\"\" width=\"96\" height=\"96\" loading=\"lazy\" decoding=\"async\" />" : "<span class=\"shop-card-placeholder\"></span>")}</a>");
                html.Append($"<div class=\"wishlist-info\"><a href=\"{E(product.Url)}\" dir=\"auto\">{E(product.Name)}</a><span class=\"shop-price\"><span class=\"shop-price-now\">{E(product.Price)}</span>{(product.OnSale ? $" <del class=\"shop-price-was\">{E(product.RegularPrice)}</del>" : "")}</span>");
                html.Append($"<span class=\"shop-stock {(product.InStock ? "shop-stock-in" : "shop-stock-out")}\">{E(T[product.InStock ? "wishlist.inStock" : "wishlist.outOfStock"])}</span></div>");
                html.Append("<div class=\"wishlist-actions\">");
                if (product.InStock && product.Variants.Count == 0)
                    html.Append($"<form method=\"post\" action=\"/shop/cart/add\" hx-boost=\"false\">{field}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><input type=\"hidden\" name=\"quantity\" value=\"1\" /><button type=\"submit\">{E(T["wishlist.addToCart"])}</button></form>");
                else
                    html.Append($"<a class=\"shop-button\" href=\"{E(product.Url)}\">{E(T[product.InStock ? "wishlist.choose" : "wishlist.view"])}</a>");
                if (own)
                    html.Append($"<form method=\"post\" action=\"{PageUrl}/toggle\" hx-boost=\"false\">{field}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><button type=\"submit\" class=\"shop-button-quiet\">{E(T["wishlist.remove"])}<span class=\"shop-sr\"> {E(product.Name)}</span></button></form>");
                html.Append("</div></li>");
            }

            return html.Append("</ul>").ToString();
        }
    }
}
