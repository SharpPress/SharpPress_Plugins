using System.Globalization;
using System.Text;
using DigiShop.Extensions;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        private Task ProductAsync(HttpContext http, string slug) => ProductPageAsync(http, slug, null, null);

        private async Task ProductPageAsync(HttpContext http, string slug, ReviewInput? values, IReadOnlyList<string>? problems)
        {
            var index = await _shop.Catalog.IndexAsync();
            var item = index.BySlug(slug);
            if (item == null)
            {
                await NotFound(http, "digishop.product.notFound");
                return;
            }

            var product = item.Product;
            var now = Now;
            var allowBackorders = _shop.Settings.AllowBackorders;
            var inStock = item.InStock(allowBackorders);
            var gallery = item.Gallery.Select(SafeUrl).Where(url => url.Length > 0).ToList();
            var crumbs = new List<PageLink> { new(T["digishop.shop.title"], "/shop") };
            crumbs.AddRange(index.Trail(item.Category).Select(category => new PageLink(category.Name, CategoryUrl(category))));
            crumbs.Add(new PageLink(product.Name, ProductUrl(product)));

            var body = new StringBuilder();
            body.Append(Toolbar(http, string.Empty));
            body.Append(Crumbs(crumbs));
            body.Append(Notice(http));
            body.Append("<article class=\"shop-product\">");

            body.Append("<div class=\"shop-gallery\" data-gallery>");
            if (gallery.Count == 0)
                body.Append("<div class=\"shop-gallery-main\"><span class=\"shop-card-placeholder\" aria-hidden=\"true\"></span></div>");
            else
            {
                body.Append($"<div class=\"shop-gallery-main\"><img src=\"{E(gallery[0])}\" alt=\"{E(product.Name)}\" width=\"800\" height=\"800\" fetchpriority=\"high\" decoding=\"async\" data-gallery-main /></div>");
                if (gallery.Count > 1)
                {
                    body.Append($"<ul class=\"shop-thumbs\" aria-label=\"{E(T["digishop.product.photos"])}\">");
                    for (var i = 0; i < gallery.Count; i++)
                        body.Append($"<li><a href=\"{E(gallery[i])}\" data-gallery-thumb hx-boost=\"false\" aria-current=\"{(i == 0 ? "true" : "false")}\" aria-label=\"{E(T.Get("digishop.product.photo", new { number = T.Number(i + 1) }))}\"><img src=\"{E(gallery[i])}\" alt=\"\" width=\"80\" height=\"80\" loading=\"lazy\" decoding=\"async\" /></a></li>");
                    body.Append("</ul>");
                }
            }
            body.Append("</div>");

            body.Append("<div class=\"shop-product-info\">");
            if (product.Brand.Length > 0)
                body.Append($"<a class=\"shop-product-brand\" href=\"/shop/all?brand={E(Uri.EscapeDataString(product.Brand))}\"><bdi>{E(product.Brand)}</bdi></a>");
            body.Append($"<h1><bdi>{E(product.Name)}</bdi></h1>");
            if (product.Sku.Length > 0)
                body.Append($"<p class=\"shop-sku\">{E(T["digishop.product.sku"])} <span dir=\"ltr\">{E(product.Sku)}</span></p>");
            if (!string.IsNullOrWhiteSpace(product.Summary))
                body.Append($"<p class=\"shop-intro\" dir=\"auto\">{E(product.Summary)}</p>");

            var keySpecs = item.Attributes.Take(4).ToList();
            if (keySpecs.Count > 0)
            {
                body.Append("<ul class=\"shop-key-specs\">");
                foreach (var spec in keySpecs)
                    body.Append($"<li><span dir=\"auto\">{E(spec.Name)}</span> <strong dir=\"auto\">{E(spec.Value)}</strong></li>");
                body.Append("</ul>");
            }
            body.Append("</div>");

            body.Append("<div class=\"shop-buy-box\">");
            body.Append($"<p class=\"shop-buy-price\">{PriceHtml(item)}</p>");
            if (product.IsOnSale(now) && product.SaleEndsAt is { } ends)
            {
                var iso = Iso(ends);
                body.Append($"<p class=\"shop-countdown\" data-countdown=\"{E(iso)}\"><span>{E(T["digishop.product.saleEnds"])}</span> <time datetime=\"{E(iso)}\">{E(T.Date(ends, "g"))}</time></p>");
            }

            if (!inStock)
                body.Append($"<p class=\"shop-stock shop-stock-out\">{E(T["digishop.product.outOfStock"])}</p>");
            else if (product.TrackStock && item.Stock > 0 && item.Stock <= _shop.Settings.LowStockThreshold)
                body.Append($"<p class=\"shop-stock shop-stock-low\">{E(T.Plural("digishop.product.onlyLeft", item.Stock, new { count = T.Number(item.Stock) }))}</p>");
            else
                body.Append($"<p class=\"shop-stock shop-stock-in\">{E(T["digishop.product.inStock"])}</p>");

            if (inStock)
            {
                body.Append($"<form method=\"post\" action=\"/shop/cart/add\" class=\"shop-buy\" id=\"shop-buy\" data-shop-add hx-boost=\"false\">{Field(http)}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" />");
                if (item.Variants.Count > 0)
                {
                    body.Append($"<fieldset class=\"shop-variants\"><legend>{E(T["digishop.product.option"])}</legend>");
                    var first = true;
                    var pricesDiffer = item.Variants.Select(variant => Pricing.UnitPrice(product, variant, now)).Distinct().Count() > 1;
                    foreach (var variant in item.Variants)
                    {
                        var available = !product.TrackStock || allowBackorders || variant.Stock > 0;
                        var check = available && first;
                        if (check)
                            first = false;
                        body.Append($"<label class=\"shop-pill{(available ? "" : " is-disabled")}\"><input type=\"radio\" name=\"variantId\" value=\"{variant.Id}\" required{(check ? " checked" : "")}{(available ? "" : " disabled")} /><span dir=\"auto\">{E(variant.Name)}</span>{(pricesDiffer ? $" <small>{E(_shop.FormatMoney(Pricing.UnitPrice(product, variant, now)))}</small>" : "")}</label>");
                    }
                    body.Append("</fieldset>");
                }
                body.Append($"<div class=\"shop-qty\" data-stepper><label for=\"shop-quantity\">{E(T["digishop.cart.quantity"])}</label><div class=\"shop-stepper\"><button type=\"button\" data-step=\"-1\" aria-label=\"{E(T["digishop.cart.less"])}\" hidden>−</button><input id=\"shop-quantity\" type=\"number\" name=\"quantity\" value=\"1\" min=\"1\" max=\"{ShopService.MaxQuantity}\" inputmode=\"numeric\" /><button type=\"button\" data-step=\"1\" aria-label=\"{E(T["digishop.cart.more"])}\" hidden>+</button></div></div>");
                body.Append($"<button type=\"submit\" class=\"shop-add\">{E(T["digishop.product.add"])}</button>");
                body.Append("<p class=\"shop-add-status\" role=\"status\" aria-live=\"polite\" data-shop-status></p></form>");
            }
            var buySections = await ProductSectionsAsync(http, item, ProductPlace.BuyBox);
            if (buySections.Length > 0)
                body.Append($"<div class=\"shop-buy-extras\">{buySections}</div>");
            body.Append("</div>");
            body.Append("</article>");

            if (item.Attributes.Count > 0)
            {
                body.Append($"<section class=\"shop-specs\" aria-labelledby=\"shop-specs-title\"><h2 id=\"shop-specs-title\">{E(T["digishop.product.specs"])}</h2><table>");
                foreach (var spec in item.Attributes)
                    body.Append($"<tr><th scope=\"row\" dir=\"auto\">{E(spec.Name)}</th><td dir=\"auto\">{E(spec.Value)}</td></tr>");
                body.Append("</table></section>");
            }

            if (!string.IsNullOrWhiteSpace(product.Description))
                body.Append($"<section class=\"shop-description\" aria-labelledby=\"shop-description-title\"><h2 id=\"shop-description-title\">{E(T["digishop.product.description"])}</h2><div dir=\"auto\">{product.Description}</div></section>");

            var detailSections = await ProductSectionsAsync(http, item, ProductPlace.Details);
            body.Append(detailSections);

            var reviews = new ReviewStore(_context.Database);
            var approved = await reviews.ApprovedAsync(product.Id);
            var reviewer = SignedInName(http);
            var canReview = reviewer.Length == 0 || await reviews.BoughtAsync(product.Id, reviewer, string.Empty);
            body.Append(ReviewsHtml(http, item, approved, ReviewPage(http), values, problems, canReview));

            var related = index.Related(item, RelatedSize);
            if (related.Count > 0)
                body.Append(Section(T["digishop.product.related"], item.Category == null ? "/shop/all" : CategoryUrl(item.Category), related));

            if (inStock)
                body.Append($"<div class=\"shop-sticky-buy\" data-sticky-buy hidden><span class=\"shop-sticky-name\" dir=\"auto\">{E(product.Name)}</span>{PriceHtml(item)}<button type=\"submit\" form=\"shop-buy\" class=\"shop-add\">{E(T["digishop.product.add"])}</button></div>");

            var data = ProductData(item, true);
            data["buySections"] = buySections;
            data["detailSections"] = detailSections;
            data["related"] = ProductRows(related);
            data["categoryTrail"] = Rows(index.Trail(item.Category), category => new Dictionary<string, object?> { ["name"] = category.Name, ["url"] = CategoryUrl(category) });
            var description = string.IsNullOrWhiteSpace(product.Summary) ? null : product.Summary;
            var site = BaseUrl(http);
            var schema = ProductSchema.Build(
                product.Name,
                gallery.Select(url => ProductSchema.AbsoluteUrl(site, url)).ToList(),
                ProductSchema.PlainText(string.IsNullOrWhiteSpace(product.Summary) ? product.Description : product.Summary),
                product.Sku,
                product.Brand,
                ProductSchema.AbsoluteUrl(site, ProductUrl(product)),
                _shop.Currency,
                item.LowestPrice(now),
                product.IsOnSale(now) ? product.SaleEndsAt : null,
                inStock,
                item.Rating,
                approved);
            await Render(http, new[] { "product" }, product.Name, body.ToString(), data, problems == null ? 200 : StatusCodes.Status422UnprocessableEntity, canonical: ProductUrl(product), crumbs: crumbs, description: description, image: gallery.FirstOrDefault(), ogType: "product", structuredData: new object[] { schema });
        }
    }
}
