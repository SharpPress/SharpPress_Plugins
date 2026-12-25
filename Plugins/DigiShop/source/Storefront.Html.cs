using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed record PageNumber(int Number, string Url, bool Current, bool Gap);

    public sealed partial class Storefront
    {
        public static IReadOnlyList<PageNumber> PageNumbers(int page, int pages, Func<int, string> url)
        {
            var numbers = new SortedSet<int> { 1, pages };
            for (var number = page - 2; number <= page + 2; number++)
                if (number >= 1 && number <= pages)
                    numbers.Add(number);

            var list = new List<PageNumber>();
            var previous = 0;
            foreach (var number in numbers)
            {
                if (number - previous > 1)
                    list.Add(new PageNumber(0, string.Empty, false, true));
                list.Add(new PageNumber(number, url(number), number == page, false));
                previous = number;
            }

            return list;
        }

        public static string AccountUrl(string pathBase) => pathBase + "/shop/account";

        public static string LoginUrl(string pathBase) => pathBase + "/login?returnUrl=" + Uri.EscapeDataString(AccountUrl(pathBase));

        public static string AccountLink(string pathBase, bool signedIn, string accountLabel, string signInLabel)
            => signedIn
                ? $"<a class=\"shop-account-link\" href=\"{E(AccountUrl(pathBase))}\">{E(accountLabel)}</a>"
                : $"<a class=\"shop-account-link\" href=\"{E(LoginUrl(pathBase))}\">{E(signInLabel)}</a>";

        private string Toolbar(HttpContext http, string search, string action = "/shop/search")
        {
            var html = new StringBuilder();
            html.Append("<div class=\"shop-toolbar\">");
            html.Append($"<form class=\"shop-search\" method=\"get\" action=\"{E(action)}\" role=\"search\">");
            html.Append($"<label class=\"shop-sr\" for=\"shop-q\">{E(T["digishop.shop.search"])}</label>");
            html.Append($"<input id=\"shop-q\" type=\"search\" name=\"q\" value=\"{E(search)}\" placeholder=\"{E(T["digishop.shop.search"])}\" maxlength=\"100\" autocomplete=\"off\" />");
            html.Append($"<button type=\"submit\">{E(T["digishop.shop.searchButton"])}</button></form>");
            html.Append(AccountLink(http.Request.PathBase.Value ?? string.Empty, SignedInName(http).Length > 0, T["digishop.account.title"], T["digishop.account.signIn"]));
            html.Append($"<a class=\"shop-cart-link\" href=\"/shop/cart\"><svg viewBox=\"0 0 24 24\" width=\"20\" height=\"20\" aria-hidden=\"true\" focusable=\"false\"><path d=\"M3 4h2l2.4 11.2a2 2 0 0 0 2 1.6h7.7a2 2 0 0 0 2-1.5L21 8H6\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/><circle cx=\"10\" cy=\"20\" r=\"1.4\" fill=\"currentColor\"/><circle cx=\"17\" cy=\"20\" r=\"1.4\" fill=\"currentColor\"/></svg>");
            html.Append($"<span>{E(T["digishop.cart.title"])}</span><span class=\"shop-count\" data-shop-cart-count hidden></span></a>");
            html.Append("</div>");
            return html.ToString();
        }

        private string Crumbs(IReadOnlyList<PageLink> crumbs)
        {
            if (crumbs.Count == 0)
                return string.Empty;

            var html = new StringBuilder($"<nav class=\"shop-crumbs\" aria-label=\"{E(T["digishop.shop.breadcrumbs"])}\"><ol><li><a href=\"/\">{E(T["digishop.shop.home"])}</a></li>");
            for (var i = 0; i < crumbs.Count; i++)
            {
                html.Append(i == crumbs.Count - 1
                    ? $"<li><span aria-current=\"page\" dir=\"auto\">{E(crumbs[i].Label)}</span></li>"
                    : $"<li><a href=\"{E(crumbs[i].Url)}\" dir=\"auto\">{E(crumbs[i].Label)}</a></li>");
            }

            return html.Append("</ol></nav>").ToString();
        }

        private string PriceHtml(CatalogProduct item)
        {
            var product = item.Product;
            var now = Now;
            var lowest = item.LowestPrice(now);
            var html = new StringBuilder("<span class=\"shop-price\">");
            if (item.Variants.Count > 0 && item.Variants.Select(variant => Pricing.UnitPrice(product, variant, now)).Distinct().Count() > 1)
                html.Append($"<span class=\"shop-price-from\">{E(T["digishop.product.from"])}</span> ");
            html.Append($"<span class=\"shop-price-now\">{E(_shop.FormatMoney(lowest))}</span>");
            if (product.IsOnSale(now))
            {
                html.Append($" <del class=\"shop-price-was\"><span class=\"shop-sr\">{E(T["digishop.product.was"])} </span>{E(_shop.FormatMoney(product.Price))}</del>");
                html.Append($" <span class=\"shop-discount\">{E(T.Get("digishop.product.percentOff", new { percent = T.Number(product.DiscountPercent(now)) }))}</span>");
            }

            return html.Append("</span>").ToString();
        }

        private string Card(CatalogProduct item, bool eager = false)
        {
            var product = item.Product;
            var image = SafeUrl(item.Gallery.FirstOrDefault());
            var inStock = item.InStock(_shop.Settings.AllowBackorders);
            var html = new StringBuilder($"<li class=\"shop-card{(inStock ? "" : " is-sold-out")}\"><article>");
            html.Append($"<a class=\"shop-card-link\" href=\"{E(ProductUrl(product))}\">");
            html.Append("<span class=\"shop-card-media\">");
            html.Append(image.Length > 0
                ? $"<img src=\"{E(image)}\" alt=\"\" width=\"480\" height=\"480\" loading=\"{(eager ? "eager" : "lazy")}\" decoding=\"async\" />"
                : "<span class=\"shop-card-placeholder\" aria-hidden=\"true\"></span>");
            if (!inStock)
                html.Append($"<span class=\"shop-badge shop-badge-muted\">{E(T["digishop.product.outOfStock"])}</span>");
            else if (product.IsFeatured)
                html.Append($"<span class=\"shop-badge\">{E(T["digishop.product.featured"])}</span>");
            html.Append("</span>");
            if (product.Brand.Length > 0)
                html.Append($"<span class=\"shop-card-brand\"><bdi>{E(product.Brand)}</bdi></span>");
            html.Append($"<span class=\"shop-card-name\"><bdi>{E(product.Name)}</bdi></span></a>");
            if (item.Rating.Count > 0)
                html.Append($"<span class=\"shop-card-rating\">{RatingHtml(item.Rating)} <span class=\"shop-sr\">{E(T.Plural("digishop.reviews.summary", item.Rating.Count, new { average = T.Number(item.Rating.Average, "N1"), count = T.Number(item.Rating.Count) }))}</span></span>");
            html.Append($"<div class=\"shop-card-foot\">{PriceHtml(item)}</div>");
            html.Append(CardSpecs(item));
            html.Append(CardAdd(item, T, _shop.Settings.AllowBackorders, _shop.FormatMoney, Now));
            html.Append(CardSections(item));
            return html.Append("</article></li>").ToString();
        }

        public const int CardSpecCount = 4;
        public const int CardOptionCount = 6;

        public static string CardSpecs(CatalogProduct item)
        {
            if (item.Attributes.Count == 0)
                return string.Empty;

            var html = new StringBuilder("<ul class=\"shop-card-specs\">");
            foreach (var spec in item.Attributes.Take(CardSpecCount))
                html.Append($"<li><span dir=\"auto\">{E(spec.Name)}</span> <strong dir=\"auto\">{E(spec.Value)}</strong></li>");
            return html.Append("</ul>").ToString();
        }

        public static string CardAdd(CatalogProduct item, ITranslator text, bool allowBackorders, Func<decimal, string> money, DateTime now)
        {
            if (!item.InStock(allowBackorders))
                return string.Empty;

            var product = item.Product;
            var html = new StringBuilder($"<form method=\"post\" action=\"/shop/cart/add\" class=\"shop-card-add\" data-shop-quick hx-boost=\"false\"><input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" /><input type=\"hidden\" name=\"quantity\" value=\"1\" />");
            if (item.Variants.Count == 0)
            {
                html.Append($"<button type=\"submit\" class=\"shop-card-buy\" aria-label=\"{E(text.Get("digishop.product.addNamed", new { name = product.Name }))}\"><span>{E(text["digishop.product.add"])}</span></button>");
            }
            else
            {
                html.Append($"<div class=\"shop-card-options\" role=\"group\" aria-label=\"{E(text["digishop.product.option"])}\">");
                foreach (var variant in item.Variants.Take(CardOptionCount))
                {
                    var available = !product.TrackStock || allowBackorders || variant.Stock > 0;
                    var label = text.Get(available ? "digishop.product.addOption" : "digishop.product.optionOut", new { name = product.Name, option = variant.Name });
                    html.Append($"<button type=\"submit\" name=\"variantId\" value=\"{variant.Id}\" aria-label=\"{E(label)}\" title=\"{E(money(Pricing.UnitPrice(product, variant, now)))}\"{(available ? "" : " disabled")}><bdi>{E(variant.Name)}</bdi></button>");
                }
                if (item.Variants.Count > CardOptionCount)
                    html.Append($"<a href=\"{E(ProductUrl(product))}\" aria-label=\"{E(text.Get("digishop.product.allOptions", new { name = product.Name }))}\"><bdi>+{E(text.Number(item.Variants.Count - CardOptionCount))}</bdi></a>");
                html.Append("</div>");
            }

            return html.Append("<p class=\"shop-add-status\" role=\"status\" aria-live=\"polite\" data-shop-status></p></form>").ToString();
        }

        private string Grid(IEnumerable<CatalogProduct> items, int eagerCount = 0)
        {
            var html = new StringBuilder("<ul class=\"shop-grid\">");
            var position = 0;
            foreach (var item in items)
                html.Append(Card(item, position++ < eagerCount));
            return html.Append("</ul>").ToString();
        }

        private string Section(string title, string moreUrl, IReadOnlyList<CatalogProduct> items, string? endsAt = null, string extraClass = "")
        {
            var id = "shop-section-" + Math.Abs(title.GetHashCode()).ToString(CultureInfo.InvariantCulture);
            var html = new StringBuilder($"<section class=\"shop-section {extraClass}\" aria-labelledby=\"{id}\"><header class=\"shop-section-head\"><h2 id=\"{id}\" dir=\"auto\">{E(title)}</h2>");
            if (!string.IsNullOrEmpty(endsAt))
                html.Append($"<p class=\"shop-countdown\" data-countdown=\"{E(endsAt)}\"><span>{E(T["digishop.home.endsIn"])}</span> <time datetime=\"{E(endsAt)}\"></time></p>");
            html.Append($"<a class=\"shop-more\" href=\"{E(moreUrl)}\">{E(T["digishop.home.seeAll"])}</a></header>");
            html.Append("<ul class=\"shop-rail\">");
            foreach (var item in items)
                html.Append(Card(item));
            return html.Append("</ul></section>").ToString();
        }

        private string Pager(int page, int pages, Func<int, string> url)
        {
            if (pages <= 1)
                return string.Empty;

            var html = new StringBuilder($"<nav class=\"shop-pages\" aria-label=\"{E(T["digishop.shop.pages"])}\">");
            if (page > 1)
                html.Append($"<a class=\"shop-page-step\" href=\"{E(url(page - 1))}\" rel=\"prev\">{E(T["digishop.shop.previous"])}</a>");
            foreach (var number in PageNumbers(page, pages, url))
            {
                if (number.Gap)
                    html.Append("<span class=\"shop-page-gap\" aria-hidden=\"true\">&hellip;</span>");
                else if (number.Current)
                    html.Append($"<span class=\"shop-page-current\" aria-current=\"page\">{E(T.Number(number.Number))}</span>");
                else
                    html.Append($"<a href=\"{E(number.Url)}\">{E(T.Number(number.Number))}</a>");
            }
            if (page < pages)
                html.Append($"<a class=\"shop-page-step\" href=\"{E(url(page + 1))}\" rel=\"next\">{E(T["digishop.shop.next"])}</a>");
            return html.Append("</nav>").ToString();
        }
    }
}
