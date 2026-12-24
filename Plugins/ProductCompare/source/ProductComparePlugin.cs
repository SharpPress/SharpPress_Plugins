using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace ProductCompare
{
    public class ProductComparePlugin : IPlugin
    {
        public string Name => "Product Compare";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ProductComparePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "productcompare.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            var pages = new ComparePages(context);
            pages.Map();
            context.Plugins.Provide<IShopAssets>(pages);
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public sealed class ComparePages : IShopAssets, IProductCardSection, IProductSection
    {
        public const string Cookie = "digishop_compare";
        public const string PageUrl = "/shop/compare";
        private const string Icon = "<svg viewBox=\"0 0 24 24\" width=\"18\" height=\"18\" aria-hidden=\"true\" focusable=\"false\"><path d=\"M8 4v16M8 20l-4-4M8 20l4-4M16 20V4M16 4l-4 4M16 4l4 4\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>";

        private static readonly string Css = Asset("ProductCompare.compare.css");
        private static readonly string Js = Asset("ProductCompare.compare.js");
        private static readonly string Links =
            $"<link rel=\"stylesheet\" href=\"/compare-assets/compare.css?v={AssetFingerprint.Of(Encoding.UTF8.GetBytes(Css))}\" />\n<script src=\"/compare-assets/compare.js?v={AssetFingerprint.Of(Encoding.UTF8.GetBytes(Js))}\" defer></script>\n";

        private readonly IPluginContext _context;

        public ComparePages(IPluginContext context) => _context = context;

        private ITranslator T => _context.Translations;

        private IShopPages Pages => _context.Plugins.Get<IShopPages>() ?? throw new InvalidOperationException("DigiShop is not running.");

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        private static string Asset(string name)
        {
            using var stream = typeof(ComparePages).Assembly.GetManifestResourceStream(name);
            return stream == null ? string.Empty : new StreamReader(stream).ReadToEnd();
        }

        public string Head => Links;

        public ProductPlace Place => ProductPlace.BuyBox;

        public void Map()
        {
            _context.MapGet(PageUrl, PageAsync);
            _context.MapPost(PageUrl, ToggleAsync);
            _context.MapGet("/compare-assets/compare.css", (HttpContext http) => ServeAsync(http, Css, "text/css; charset=utf-8"));
            _context.MapGet("/compare-assets/compare.js", (HttpContext http) => ServeAsync(http, Js, "text/javascript; charset=utf-8"));
        }

        private static Task ServeAsync(HttpContext http, string body, string type)
        {
            http.Response.ContentType = type;
            http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public, max-age=2592000" : "public, max-age=3600";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return http.Response.WriteAsync(body);
        }

        private string Button(ProductInfo product, bool chosen, bool hidden, string type)
            => $"<button type=\"{type}\" class=\"shop-button-quiet compare-button\" data-compare=\"{product.Id.ToString(CultureInfo.InvariantCulture)}\" data-open=\"{E(T["productcompare.open"])}\" data-full=\"{E(T.Get("productcompare.full", new { count = T.Number(Comparison.Max) }))}\" aria-pressed=\"{(chosen ? "true" : "false")}\"{(hidden ? " hidden" : "")}>{Icon}<span>{E(T["productcompare.add"])}</span><span class=\"shop-sr\"> {E(product.Name)}</span></button>";

        public string Html(ProductInfo product) => Button(product, false, true, "button");

        public Task<string> HtmlAsync(HttpContext http, ProductInfo product)
            => Task.FromResult($"<form method=\"post\" action=\"{PageUrl}\" hx-boost=\"false\">{Pages.AntiforgeryField(http)}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" />{Button(product, Comparison.Parse(http.Request.Cookies[Cookie]).Contains(product.Id), false, "submit")}</form>");

        private static void Save(HttpContext http, IReadOnlyList<int> ids)
        {
            if (ids.Count == 0)
            {
                http.Response.Cookies.Delete(Cookie);
                return;
            }

            http.Response.Cookies.Append(Cookie, Comparison.Format(ids), new CookieOptions
            {
                HttpOnly = false,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(30)
            });
        }

        private async Task ToggleAsync(HttpContext http)
        {
            if (!await Pages.ValidateAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var ids = Comparison.Parse(http.Request.Cookies[Cookie]);
            if (form["clear"] == "1")
                ids = Array.Empty<int>();
            else if (int.TryParse(form["productId"], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                ids = Comparison.Toggle(ids, id).Ids;
            Save(http, ids);
            http.Response.Redirect(PageUrl);
        }

        private async Task PageAsync(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            var linked = Comparison.Parse(http.Request.Query["ids"].ToString());
            var own = linked.Count == 0;
            var ids = own ? Comparison.Parse(http.Request.Cookies[Cookie]) : linked;
            var products = _context.Plugins.Get<IShop>() is { } shop ? await shop.ProductInfoAsync(ids.ToList()) : Array.Empty<ProductInfo>();
            if (own && products.Count < ids.Count)
                Save(http, products.Select(product => product.Id).ToList());

            var body = new StringBuilder($"<header class=\"shop-head\"><h1>{E(T["productcompare.title"])}</h1></header>");
            if (products.Count == 0)
                body.Append($"<div class=\"shop-empty\"><p>{E(T["productcompare.empty"])}</p><p><a class=\"shop-button\" href=\"/shop/all\">{E(T["productcompare.browse"])}</a></p></div>");
            else
                body.Append(Table(http, products, own));
            await Pages.WriteAsync(http, T["productcompare.title"], body.ToString());
        }

        private string Table(HttpContext http, IReadOnlyList<ProductInfo> products, bool own)
        {
            var field = Pages.AntiforgeryField(http);
            var html = new StringBuilder();
            html.Append("<div class=\"compare-tools\">");
            if (products.Count > 1)
                html.Append($"<label class=\"shop-check\" data-compare-filter hidden><input type=\"checkbox\" data-compare-differences /> {E(T["productcompare.differences"])}</label>");
            if (own)
                html.Append($"<form method=\"post\" action=\"{PageUrl}\" hx-boost=\"false\">{field}<input type=\"hidden\" name=\"clear\" value=\"1\" /><button type=\"submit\" class=\"shop-button-quiet\">{E(T["productcompare.clear"])}</button></form>");
            html.Append("</div>");
            if (products.Count == 1)
                html.Append($"<p class=\"shop-help\">{E(T["productcompare.one"])}</p>");

            html.Append($"<div class=\"compare-scroll\" tabindex=\"0\" role=\"region\" aria-label=\"{E(T["productcompare.title"])}\"><table class=\"compare-table\"><thead><tr><td></td>");
            foreach (var product in products)
            {
                html.Append($"<th scope=\"col\"><a class=\"compare-product\" href=\"{E(product.Url)}\"><span class=\"compare-media\">{(product.Image.Length > 0 ? $"<img src=\"{E(product.Image)}\" alt=\"\" width=\"160\" height=\"160\" decoding=\"async\" />" : "<span class=\"shop-card-placeholder\"></span>")}</span><span><bdi>{E(product.Name)}</bdi></span></a></th>");
            }
            html.Append("</tr></thead><tbody>");

            void Row(string label, IReadOnlyList<string> cells, bool same, bool encode = true)
            {
                html.Append($"<tr{(same && products.Count > 1 ? " data-same" : "")}><th scope=\"row\"><bdi>{E(label)}</bdi></th>");
                foreach (var cell in cells)
                    html.Append($"<td>{(cell.Length == 0 ? $"<span class=\"compare-none\">{E(T["productcompare.none"])}</span>" : $"<bdi>{(encode ? E(cell) : cell)}</bdi>")}</td>");
                html.Append("</tr>");
            }

            void Text(string label, Func<ProductInfo, string> value)
            {
                var row = new CompareRow(label, products.Select(value).ToList());
                if (row.Values.Any(cell => cell.Length > 0))
                    Row(row.Name, row.Values, row.Same);
            }

            Row(T["productcompare.price"], products.Select(product => $"<strong>{E(product.Price)}</strong>{(product.OnSale ? $" <del class=\"shop-price-was\">{E(product.RegularPrice)}</del>" : "")}").ToList(), products.Select(product => product.Price).Distinct().Count() == 1, encode: false);
            Text(T["productcompare.stock"], product => T[product.InStock ? "productcompare.inStock" : "productcompare.outOfStock"]);
            Text(T["productcompare.brand"], product => product.Product.Brand);
            Text(T["productcompare.category"], product => product.Category);
            Text(T["productcompare.rating"], product => product.RatingCount > 0 ? T.Get("productcompare.ratingValue", new { average = T.Number(product.Rating, "0.#"), count = T.Number(product.RatingCount) }) : string.Empty);
            Text(T["productcompare.options"], product => string.Join(", ", product.Variants.Select(variant => variant.Name)));
            foreach (var spec in Comparison.Specs(products))
                Row(spec.Name, spec.Values, spec.Same);
            Text(T["productcompare.summary"], product => product.Product.Summary);

            html.Append("</tbody><tfoot><tr><td></td>");
            foreach (var product in products)
            {
                html.Append("<td><div class=\"compare-actions\">");
                if (product.InStock && product.Variants.Count == 0)
                    html.Append($"<form method=\"post\" action=\"/shop/cart/add\" hx-boost=\"false\">{field}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><input type=\"hidden\" name=\"quantity\" value=\"1\" /><button type=\"submit\">{E(T["productcompare.addToCart"])}</button></form>");
                else
                    html.Append($"<a class=\"shop-button\" href=\"{E(product.Url)}\">{E(T["productcompare.view"])}</a>");
                if (own)
                    html.Append($"<form method=\"post\" action=\"{PageUrl}\" hx-boost=\"false\">{field}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><button type=\"submit\" class=\"shop-button-quiet\">{E(T["productcompare.remove"])}<span class=\"shop-sr\"> {E(product.Name)}</span></button></form>");
                html.Append("</div></td>");
            }
            html.Append("</tr></tfoot></table></div>");

            if (own && products.Count > 1)
                html.Append($"<p class=\"shop-help\"><a href=\"{PageUrl}?ids={Comparison.Format(products.Select(product => product.Id))}\">{E(T["productcompare.share"])}</a></p>");
            return html.ToString();
        }
    }
}
