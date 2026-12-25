using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        private static int FormInt(IFormCollection form, string key) => int.TryParse(form[key], out var value) ? value : 0;

        private static string LineKey(PricedLine line) => $"{line.Product.Id}-{line.Variant?.Id ?? 0}";

        private async Task AddAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var cart = await CartFor(http, true);
            var productId = FormInt(form, "productId");
            var problem = await _shop.AddAsync(cart, productId, FormInt(form, "variantId"), Math.Max(1, FormInt(form, "quantity")));

            if (WantsJson(http))
            {
                var summary = await CartMapAsync(cart);
                http.Response.Headers.CacheControl = "no-store";
                http.Response.StatusCode = problem == null ? StatusCodes.Status200OK : StatusCodes.Status409Conflict;
                await http.Response.WriteAsJsonAsync(new Dictionary<string, object?>
                {
                    ["ok"] = problem == null,
                    ["message"] = T[problem ?? "digishop.cart.added"],
                    ["count"] = summary["count"],
                    ["countText"] = summary["countText"],
                    ["subtotal"] = summary["subtotal"],
                    ["cartUrl"] = "/shop/cart",
                    ["cartLabel"] = T["digishop.cart.view"]
                });
                return;
            }

            if (problem != null)
            {
                var product = await _context.Database.GetAsync<Product>(productId);
                http.Response.Redirect(product is { TrashedAt: null } ? $"{ProductUrl(product)}?notice={problem}" : $"/shop?notice={problem}");
                return;
            }

            http.Response.Redirect("/shop/cart?notice=digishop.cart.added");
        }

        private async Task SummaryAsync(HttpContext http)
        {
            var view = await _shop.PriceAsync(await CartFor(http, false));
            var tokens = http.Request.Query.ContainsKey("form") ? http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http) : null;
            http.Response.Headers.CacheControl = "no-store";
            await http.Response.WriteAsJsonAsync(new Dictionary<string, object?>
            {
                ["field"] = tokens?.FormFieldName,
                ["token"] = tokens?.RequestToken,
                ["count"] = view.Count,
                ["countText"] = T.Number(view.Count),
                ["subtotal"] = _shop.FormatMoney(view.Lines.Sum(line => line.Total)),
                ["cartUrl"] = "/shop/cart",
                ["checkoutUrl"] = "/shop/checkout",
                ["lines"] = view.Lines.Select(line => new Dictionary<string, object?>
                {
                    ["name"] = line.Name,
                    ["url"] = line.Url,
                    ["image"] = SafeUrl(line.Product.ImageUrl),
                    ["quantity"] = line.Quantity,
                    ["total"] = _shop.FormatMoney(line.Total)
                }).ToList()
            });
        }

        private string TotalsTable(Totals totals, bool estimate = false, IReadOnlyList<(string Label, decimal Amount)>? credits = null, string restLabel = "digishop.totals.due")
        {
            var rows = new StringBuilder();
            void Row(string label, decimal amount, bool show = true, bool negative = false)
            {
                if (show)
                    rows.Append($"<tr><th scope=\"row\">{E(T[label])}</th><td>{(negative ? "−" : "")}{E(_shop.FormatMoney(amount))}</td></tr>");
            }

            Row("digishop.totals.subtotal", totals.Subtotal);
            Row("digishop.totals.discount", totals.Discount, totals.Discount > 0, true);
            if (!estimate)
            {
                Row("digishop.totals.shipping", totals.Shipping);
                Row("digishop.totals.tax", totals.Tax, totals.Tax > 0);
                Row("digishop.totals.fee", totals.Fee, totals.Fee > 0);
            }
            rows.Append($"<tr class=\"shop-total\"><th scope=\"row\">{E(T[estimate ? "digishop.totals.estimate" : "digishop.totals.total"])}</th><td>{E(_shop.FormatMoney(estimate ? totals.Subtotal - totals.Discount : totals.Total))}</td></tr>");
            if (credits is { Count: > 0 })
            {
                foreach (var (label, amount) in credits)
                    rows.Append($"<tr><th scope=\"row\"><bdi>{E(label)}</bdi></th><td>−{E(_shop.FormatMoney(amount))}</td></tr>");
                rows.Append($"<tr class=\"shop-total\"><th scope=\"row\">{E(T[restLabel])}</th><td>{E(_shop.FormatMoney(Math.Max(0m, totals.Total - credits.Sum(credit => credit.Amount))))}</td></tr>");
            }
            return $"<table class=\"shop-totals\">{rows}</table>";
        }

        private Dictionary<string, object?> TotalsData(Totals totals) => new()
        {
            ["subtotal"] = _shop.FormatMoney(totals.Subtotal),
            ["discount"] = _shop.FormatMoney(totals.Discount),
            ["hasDiscount"] = totals.Discount > 0,
            ["shipping"] = _shop.FormatMoney(totals.Shipping),
            ["tax"] = _shop.FormatMoney(totals.Tax),
            ["hasTax"] = totals.Tax > 0,
            ["fee"] = _shop.FormatMoney(totals.Fee),
            ["hasFee"] = totals.Fee > 0,
            ["total"] = _shop.FormatMoney(totals.Total),
            ["couponProblem"] = totals.CouponProblem == null ? string.Empty : T[totals.CouponProblem]
        };

        private int MaxOf(PricedLine line)
            => line.IsOpenPrice ? 1 : line.Product.TrackStock && !_shop.Settings.AllowBackorders ? Math.Max(line.Quantity, line.Available) : ShopService.MaxQuantity;

        private Dictionary<string, object?> LineData(PricedLine line) => new()
        {
            ["key"] = LineKey(line),
            ["name"] = line.Product.Name,
            ["option"] = line.Variant?.Name ?? string.Empty,
            ["fullName"] = line.Name,
            ["url"] = line.Url,
            ["image"] = SafeUrl(line.Product.ImageUrl),
            ["price"] = _shop.FormatMoney(line.UnitPrice),
            ["quantity"] = line.Quantity,
            ["quantityField"] = "qty-" + LineKey(line),
            ["max"] = MaxOf(line),
            ["total"] = _shop.FormatMoney(line.Total)
        };

        private async Task CartAsync(HttpContext http)
        {
            var cart = await CartFor(http, false);
            var view = await _shop.PriceAsync(cart);
            var crumbs = new[] { new PageLink(T["digishop.shop.title"], "/shop"), new PageLink(T["digishop.cart.title"], "/shop/cart") };
            var body = new StringBuilder();
            body.Append(Toolbar(http, string.Empty));
            body.Append(Crumbs(crumbs));
            body.Append($"<header class=\"shop-head\"><h1>{E(T["digishop.cart.title"])}</h1>{(view.Count > 0 ? $"<p class=\"shop-head-count\">{E(T.Plural("digishop.cart.items", view.Count, new { count = T.Number(view.Count) }))}</p>" : "")}</header>");
            body.Append(Notice(http));

            if (view.Lines.Count == 0)
            {
                var index = await _shop.Catalog.IndexAsync();
                body.Append($"<div class=\"shop-empty\"><p>{E(T["digishop.cart.empty"])}</p><p><a class=\"shop-button\" href=\"/shop\">{E(T["digishop.shop.back"])}</a></p></div>");
                var suggestions = index.BestSellers(8).Count > 0 ? index.BestSellers(8) : index.Newest(8);
                if (suggestions.Count > 0)
                    body.Append(Section(T["digishop.cart.suggestions"], "/shop/all", suggestions));
                var emptyData = new Dictionary<string, object?> { ["count"] = 0, ["lines"] = new List<IReadOnlyDictionary<string, object?>>(), ["suggestions"] = ProductRows(suggestions), ["updateUrl"] = "/shop/cart/update", ["checkoutUrl"] = "/shop/checkout" };
                await Render(http, new[] { "cart" }, T["digishop.cart.title"], body.ToString(), emptyData, robots: "noindex,follow", crumbs: crumbs);
                return;
            }

            var totals = await _shop.TotalsAsync(view, 0);
            body.Append("<div class=\"shop-cart-layout\">");
            body.Append($"<form method=\"post\" action=\"/shop/cart/update\" class=\"shop-cart\" id=\"shop-cart-form\">{Field(http)}<ul class=\"shop-lines\">");
            foreach (var line in view.Lines)
            {
                var key = LineKey(line);
                var image = SafeUrl(line.Product.ImageUrl);
                var max = MaxOf(line);
                body.Append("<li class=\"shop-line\">");
                body.Append($"<a class=\"shop-line-media\" href=\"{E(line.Url)}\" tabindex=\"-1\" aria-hidden=\"true\">{(image.Length > 0 ? $"<img src=\"{E(image)}\" alt=\"\" width=\"96\" height=\"96\" loading=\"lazy\" />" : "<span class=\"shop-card-placeholder\"></span>")}</a>");
                body.Append($"<div class=\"shop-line-info\"><a class=\"shop-line-name\" href=\"{E(line.Url)}\"><bdi>{E(line.Product.Name)}</bdi></a>");
                if (line.Variant != null)
                    body.Append($"<span class=\"shop-line-option\"><bdi>{E(line.Variant.Name)}</bdi></span>");
                body.Append($"<span class=\"shop-line-price\">{E(_shop.FormatMoney(line.UnitPrice))}</span></div>");
                body.Append($"<div class=\"shop-qty\" data-stepper><label class=\"shop-sr\" for=\"qty-{E(key)}\">{E(T["digishop.cart.quantity"])}</label><div class=\"shop-stepper\"><button type=\"button\" data-step=\"-1\" aria-label=\"{E(T["digishop.cart.less"])}\" hidden>−</button><input id=\"qty-{E(key)}\" type=\"number\" name=\"qty-{E(key)}\" value=\"{line.Quantity}\" min=\"0\" max=\"{max}\" inputmode=\"numeric\" data-autosubmit-change /><button type=\"button\" data-step=\"1\" aria-label=\"{E(T["digishop.cart.more"])}\" hidden>+</button></div></div>");
                body.Append($"<strong class=\"shop-line-total\">{E(_shop.FormatMoney(line.Total))}</strong>");
                body.Append($"<button type=\"submit\" name=\"remove\" value=\"{E(key)}\" class=\"shop-line-remove\">{E(T["digishop.cart.remove"])}<span class=\"shop-sr\"> {E(line.Name)}</span></button>");
                body.Append("</li>");
            }
            body.Append("</ul>");
            body.Append($"<div class=\"shop-cart-actions\"><button type=\"submit\" class=\"shop-button shop-button-quiet\">{E(T["digishop.cart.update"])}</button><a href=\"/shop\">{E(T["digishop.cart.continue"])}</a></div>");
            body.Append("</form>");

            body.Append("<aside class=\"shop-summary\">");
            body.Append($"<h2>{E(T["digishop.cart.summary"])}</h2>");
            body.Append($"<form method=\"post\" action=\"/shop/cart/update\" class=\"shop-coupon\">{Field(http)}<input type=\"hidden\" name=\"couponOnly\" value=\"1\" /><label for=\"shop-coupon\">{E(T["digishop.coupon.label"])}</label><div class=\"shop-inline\"><input id=\"shop-coupon\" name=\"coupon\" value=\"{E(view.CouponCode)}\" dir=\"ltr\" autocomplete=\"off\" /><button type=\"submit\" class=\"shop-button shop-button-quiet\">{E(T["digishop.coupon.apply"])}</button></div></form>");
            if (totals.CouponProblem != null)
                body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T[totals.CouponProblem])}</p>");
            body.Append(TotalsTable(totals, estimate: true));
            body.Append($"<p class=\"shop-help\">{E(T["digishop.cart.shippingLater"])}</p>");
            body.Append($"<a class=\"shop-button shop-button-block\" href=\"/shop/checkout\">{E(T["digishop.checkout.go"])}</a>");
            body.Append("</aside></div>");

            var cartData = TotalsData(totals);
            cartData["count"] = view.Count;
            cartData["coupon"] = view.CouponCode;
            cartData["updateUrl"] = "/shop/cart/update";
            cartData["checkoutUrl"] = "/shop/checkout";
            cartData["lines"] = Rows(view.Lines, LineData);
            await Render(http, new[] { "cart" }, T["digishop.cart.title"], body.ToString(), cartData, robots: "noindex,follow", crumbs: crumbs);
        }

        private async Task UpdateCartAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var cart = await CartFor(http, true);
            string? problem = null;
            if (form["couponOnly"].ToString() != "1")
            {
                var quantities = form.Keys
                    .Where(key => key.StartsWith("qty-", StringComparison.Ordinal))
                    .ToDictionary(key => key[4..], key => int.TryParse(form[key], out var value) ? value : 0);
                var remove = form["remove"].ToString();
                if (remove.Length > 0)
                    quantities[remove] = 0;
                await _shop.UpdateAsync(cart, quantities);
            }

            if (form.ContainsKey("coupon"))
                problem = await _shop.ApplyCouponAsync(cart, form["coupon"].ToString());
            else if (form["remove"].ToString().Length > 0)
                problem = "digishop.cart.removed";

            http.Response.Redirect("/shop/cart?notice=" + (problem ?? "digishop.cart.updated"));
        }
    }
}
