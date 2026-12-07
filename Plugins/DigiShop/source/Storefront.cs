using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Payments;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed class Storefront
    {
        public const string CartCookie = "digishop_cart";

        private readonly IPluginContext _context;
        private readonly ShopService _shop;

        public Storefront(IPluginContext context, ShopService shop)
        {
            _context = context;
            _shop = shop;
        }

        private ITranslator T => _context.Translations;

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        private static string SafeUrl(string? url)
            => !string.IsNullOrWhiteSpace(url) && ((url.StartsWith('/') && !url.StartsWith("//")) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ? url : string.Empty;

        public void Map()
        {
            _context.MapGet("/shop", ListAsync);
            _context.MapGet("/shop/product/{slug}", ProductAsync);
            _context.MapPost("/shop/cart/add", AddAsync);
            _context.MapGet("/shop/cart", CartAsync);
            _context.MapPost("/shop/cart/update", UpdateCartAsync);
            _context.MapGet("/shop/checkout", CheckoutAsync);
            _context.MapPost("/shop/checkout", PlaceOrderAsync);
            _context.MapGet("/shop/pay/{gateway}/return", ReturnAsync);
            _context.MapPost("/shop/pay/{gateway}/return", ReturnAsync);
            _context.MapPost("/shop/pay/{gateway}/notify", NotifyAsync);
            _context.MapGet("/shop/order/{number}", OrderAsync);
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

        private async Task<ShopCart> CartFor(HttpContext http, bool create)
        {
            var cart = await _shop.CartAsync(http.Request.Cookies[CartCookie], create);
            if (create && http.Request.Cookies[CartCookie] != cart.Token)
            {
                http.Response.Cookies.Append(CartCookie, cart.Token, new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = http.Request.IsHttps,
                    IsEssential = true,
                    MaxAge = TimeSpan.FromDays(30)
                });
            }

            return cart;
        }

        private Task Page(HttpContext http, string title, string body, int status = 200)
            => _context.Pages.WriteAsync(http, title, $"<div class=\"digishop\">{body}</div>", status, "digishop-page");

        private async Task Show(HttpContext http, string template, string title, string body, Dictionary<string, object?> data, int status = 200)
        {
            data["html"] = $"<div class=\"digishop\">{body}</div>";
            data["currency"] = _shop.Currency;
            data["antiforgery"] = Field(http);
            data["notice"] = Notice(http);
            if (!await _context.Pages.WriteTemplateAsync(http, "shop/" + template, title, data, status, "digishop-page"))
                await Page(http, title, body, status);
        }

        private Dictionary<string, object?> TotalsData(Totals totals) => new()
        {
            ["subtotal"] = _shop.FormatMoney(totals.Subtotal),
            ["discount"] = _shop.FormatMoney(totals.Discount),
            ["hasDiscount"] = totals.Discount > 0,
            ["shipping"] = _shop.FormatMoney(totals.Shipping),
            ["tax"] = _shop.FormatMoney(totals.Tax),
            ["hasTax"] = totals.Tax > 0,
            ["total"] = _shop.FormatMoney(totals.Total),
            ["couponProblem"] = totals.CouponProblem == null ? string.Empty : T[totals.CouponProblem]
        };

        private static List<IReadOnlyDictionary<string, object?>> Rows<T>(IEnumerable<T> items, Func<T, Dictionary<string, object?>> map)
            => items.Select(item => (IReadOnlyDictionary<string, object?>)map(item)).ToList();

        private async Task NotFound(HttpContext http, string titleKey)
        {
            var body = $"<h1>{E(T[titleKey])}</h1><p><a href=\"/shop\">{E(T["digishop.shop.back"])}</a></p>";
            await Show(http, "notfound", T[titleKey], body, new Dictionary<string, object?> { ["title"] = T[titleKey] }, 404);
        }

        private Dictionary<string, object?> ProductData(Product product, IReadOnlyList<ProductVariant> variants, bool full)
        {
            var soldOut = _shop.IsSoldOut(product, variants);
            var data = new Dictionary<string, object?>
            {
                ["id"] = product.Id,
                ["name"] = product.Name,
                ["url"] = $"/shop/product/{Uri.EscapeDataString(product.Slug)}",
                ["image"] = SafeUrl(product.ImageUrl),
                ["sku"] = product.Sku,
                ["summary"] = product.Summary,
                ["price"] = _shop.FormatMoney(product.PriceNow()),
                ["regularPrice"] = _shop.FormatMoney(product.Price),
                ["onSale"] = product.PriceNow() < product.Price,
                ["inStock"] = !soldOut,
                ["amount"] = product.PriceNow()
            };

            if (full)
            {
                data["description"] = product.Description;
                data["variants"] = variants.Select(variant => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["id"] = variant.Id,
                    ["name"] = variant.Name,
                    ["price"] = _shop.FormatMoney(Pricing.UnitPrice(product, variant)),
                    ["inStock"] = !product.TrackStock || _shop.Settings.AllowBackorders || variant.Stock > 0
                }).ToList();
            }

            return data;
        }

        private string Notice(HttpContext http)
        {
            var key = http.Request.Query["notice"].ToString();
            if (string.IsNullOrEmpty(key) || !key.StartsWith("digishop.", StringComparison.Ordinal))
                return string.Empty;
            return $"<p class=\"shop-notice\" role=\"status\">{E(T[key])}</p>";
        }

        private async Task<string> CartLinkAsync(HttpContext http)
        {
            var view = await _shop.PriceAsync(await CartFor(http, false));
            return $"<a class=\"shop-cart-link\" href=\"/shop/cart\">{E(T.Get("digishop.cart.link", new { count = view.Count }))}</a>";
        }

        private string ProductCard(Product product, IEnumerable<ProductVariant> variants)
        {
            var image = SafeUrl(product.ImageUrl);
            var price = product.PriceNow() < product.Price
                ? $"<del>{E(_shop.FormatMoney(product.Price))}</del> <strong>{E(_shop.FormatMoney(product.PriceNow()))}</strong>"
                : $"<strong>{E(_shop.FormatMoney(product.Price))}</strong>";
            var stock = _shop.IsSoldOut(product, variants) ? $"<span class=\"shop-badge\">{E(T["digishop.product.outOfStock"])}</span>" : string.Empty;
            return $"""
                <li class="shop-card">
                    <a href="/shop/product/{E(Uri.EscapeDataString(product.Slug))}">
                        {(image.Length > 0 ? $"<img src=\"{E(image)}\" alt=\"\" loading=\"lazy\" />" : "<span class=\"shop-card-image\" aria-hidden=\"true\"></span>")}
                        <span class="shop-card-name" dir="auto">{E(product.Name)}</span>
                    </a>
                    <span class="shop-price">{price}</span>
                    {stock}
                </li>
                """;
        }

        private async Task ListAsync(HttpContext http)
        {
            var categories = await _shop.CategoriesAsync();
            var slug = http.Request.Query["category"].ToString();
            var category = categories.FirstOrDefault(item => item.Slug == slug);
            var search = http.Request.Query["q"].ToString().Trim();
            var products = await _shop.ProductsAsync(category?.Id, search);
            var allVariants = await _shop.AllVariantsAsync();
            var perPage = Math.Clamp(_shop.Settings.ProductsPerPage, 1, 100);
            var pages = Math.Max(1, (int)Math.Ceiling(products.Count / (double)perPage));
            var page = Math.Clamp(int.TryParse(http.Request.Query["page"], out var requested) ? requested : 1, 1, pages);

            var body = new StringBuilder();
            body.Append($"<header class=\"shop-header\"><h1>{E(category?.Name ?? T["digishop.shop.title"])}</h1>{await CartLinkAsync(http)}</header>");
            body.Append(Notice(http));
            body.Append($"<form class=\"shop-search\" method=\"get\" action=\"/shop\" role=\"search\"><input type=\"search\" name=\"q\" value=\"{E(search)}\" aria-label=\"{E(T["digishop.shop.search"])}\" placeholder=\"{E(T["digishop.shop.search"])}\" />{(category != null ? $"<input type=\"hidden\" name=\"category\" value=\"{E(category.Slug)}\" />" : "")}<button type=\"submit\">{E(T["digishop.shop.searchButton"])}</button></form>");

            if (categories.Count > 0)
            {
                body.Append($"<nav class=\"shop-categories\" aria-label=\"{E(T["digishop.shop.categories"])}\"><a href=\"/shop\"{(category == null ? " aria-current=\"page\"" : "")}>{E(T["digishop.shop.all"])}</a>");
                foreach (var item in categories)
                    body.Append($"<a href=\"/shop?category={E(Uri.EscapeDataString(item.Slug))}\"{(item.Id == category?.Id ? " aria-current=\"page\"" : "")}>{E(item.Name)}</a>");
                body.Append("</nav>");
            }

            if (products.Count == 0)
                body.Append($"<p class=\"shop-empty\">{E(T["digishop.shop.empty"])}</p>");
            else
            {
                body.Append("<ul class=\"shop-grid\">");
                foreach (var product in products.Skip((page - 1) * perPage).Take(perPage))
                    body.Append(ProductCard(product, allVariants[product.Id]));
                body.Append("</ul>");
            }

            if (pages > 1)
            {
                body.Append($"<nav class=\"shop-pages\" aria-label=\"{E(T["digishop.shop.pages"])}\">");
                for (var number = 1; number <= pages; number++)
                {
                    var query = $"?page={number}{(category != null ? "&category=" + Uri.EscapeDataString(category.Slug) : "")}{(search.Length > 0 ? "&q=" + Uri.EscapeDataString(search) : "")}";
                    body.Append($"<a href=\"/shop{E(query)}\"{(number == page ? " aria-current=\"page\"" : "")}>{E(T.Number(number))}</a>");
                }
                body.Append("</nav>");
            }

            await Show(http, "list", category?.Name ?? T["digishop.shop.title"], body.ToString(), new Dictionary<string, object?>
            {
                ["products"] = products.Skip((page - 1) * perPage).Take(perPage).Select(product => (IReadOnlyDictionary<string, object?>)ProductData(product, allVariants[product.Id].ToList(), false)).ToList(),
                ["categories"] = categories.Select(item => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["name"] = item.Name, ["url"] = $"/shop?category={Uri.EscapeDataString(item.Slug)}", ["current"] = item.Id == category?.Id }).ToList(),
                ["category"] = category?.Name ?? string.Empty,
                ["search"] = search,
                ["page"] = page,
                ["pages"] = pages,
                ["cartCount"] = (await _shop.PriceAsync(await CartFor(http, false))).Count
            });
        }

        private async Task ProductAsync(HttpContext http, string slug)
        {
            var product = await _shop.ProductBySlugAsync(slug);
            if (product == null || !product.IsActive)
            {
                await NotFound(http, "digishop.product.notFound");
                return;
            }

            var variants = await _shop.VariantsAsync(product.Id);
            var image = SafeUrl(product.ImageUrl);
            var body = new StringBuilder();
            body.Append($"<p class=\"shop-crumbs\"><a href=\"/shop\">{E(T["digishop.shop.title"])}</a></p>");
            body.Append(Notice(http));
            body.Append("<article class=\"shop-product\">");
            if (image.Length > 0)
                body.Append($"<img class=\"shop-product-image\" src=\"{E(image)}\" alt=\"{E(product.Name)}\" />");
            body.Append($"<div class=\"shop-product-info\"><h1 dir=\"auto\">{E(product.Name)}</h1>");
            body.Append($"<p class=\"shop-price\">{(product.PriceNow() < product.Price ? $"<del>{E(_shop.FormatMoney(product.Price))}</del> " : "")}<strong>{E(_shop.FormatMoney(product.PriceNow()))}</strong></p>");
            if (!string.IsNullOrWhiteSpace(product.Summary))
                body.Append($"<p dir=\"auto\">{E(product.Summary)}</p>");

            var soldOut = _shop.IsSoldOut(product, variants);
            if (soldOut)
                body.Append($"<p class=\"shop-badge\">{E(T["digishop.product.outOfStock"])}</p>");
            else
            {
                body.Append($"<form method=\"post\" action=\"/shop/cart/add\" class=\"shop-buy\">{Field(http)}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" />");
                if (variants.Count > 0)
                {
                    body.Append($"<label for=\"shop-variant\">{E(T["digishop.product.option"])}</label><select id=\"shop-variant\" name=\"variantId\" required>");
                    foreach (var variant in variants)
                    {
                        var disabled = product.TrackStock && !_shop.Settings.AllowBackorders && variant.Stock <= 0;
                        body.Append($"<option value=\"{variant.Id}\"{(disabled ? " disabled" : "")}>{E(variant.Name)} · {E(_shop.FormatMoney(Pricing.UnitPrice(product, variant)))}</option>");
                    }
                    body.Append("</select>");
                }
                body.Append($"<label for=\"shop-quantity\">{E(T["digishop.cart.quantity"])}</label><input id=\"shop-quantity\" type=\"number\" name=\"quantity\" value=\"1\" min=\"1\" max=\"{ShopService.MaxQuantity}\" />");
                body.Append($"<button type=\"submit\">{E(T["digishop.product.add"])}</button></form>");
            }

            body.Append("</div></article>");
            if (!string.IsNullOrWhiteSpace(product.Description))
                body.Append($"<section class=\"shop-description\" dir=\"auto\">{product.Description}</section>");

            var data = ProductData(product, variants, true);
            data["addUrl"] = "/shop/cart/add";
            await Show(http, "product", product.Name, body.ToString(), data);
        }

        private static int FormInt(IFormCollection form, string key) => int.TryParse(form[key], out var value) ? value : 0;

        private async Task AddAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var cart = await CartFor(http, true);
            var problem = await _shop.AddAsync(cart, FormInt(form, "productId"), FormInt(form, "variantId"), Math.Max(1, FormInt(form, "quantity")));
            if (problem != null)
            {
                var product = await _context.Database.GetAsync<Product>(FormInt(form, "productId"));
                http.Response.Redirect(product != null ? $"/shop/product/{Uri.EscapeDataString(product.Slug)}?notice={problem}" : $"/shop?notice={problem}");
                return;
            }

            http.Response.Redirect("/shop/cart?notice=digishop.cart.added");
        }

        private string TotalsTable(Totals totals)
        {
            var rows = new StringBuilder();
            void Row(string label, decimal amount, bool show = true, bool negative = false)
            {
                if (show)
                    rows.Append($"<tr><th scope=\"row\">{E(T[label])}</th><td>{(negative ? "−" : "")}{E(_shop.FormatMoney(amount))}</td></tr>");
            }

            Row("digishop.totals.subtotal", totals.Subtotal);
            Row("digishop.totals.discount", totals.Discount, totals.Discount > 0, true);
            Row("digishop.totals.shipping", totals.Shipping);
            Row("digishop.totals.tax", totals.Tax, totals.Tax > 0);
            rows.Append($"<tr class=\"shop-total\"><th scope=\"row\">{E(T["digishop.totals.total"])}</th><td>{E(_shop.FormatMoney(totals.Total))}</td></tr>");
            return $"<table class=\"shop-totals\">{rows}</table>";
        }

        private async Task CartAsync(HttpContext http)
        {
            var cart = await CartFor(http, false);
            var view = await _shop.PriceAsync(cart);
            var body = new StringBuilder($"<h1>{E(T["digishop.cart.title"])}</h1>{Notice(http)}");

            if (view.Lines.Count == 0)
            {
                body.Append($"<p class=\"shop-empty\">{E(T["digishop.cart.empty"])}</p><p><a href=\"/shop\">{E(T["digishop.shop.back"])}</a></p>");
                await Page(http, T["digishop.cart.title"], body.ToString());
                return;
            }

            var totals = await _shop.TotalsAsync(view, _shop.Settings.Country, string.Empty, 0);
            body.Append($"<form method=\"post\" action=\"/shop/cart/update\">{Field(http)}<table class=\"shop-cart\"><thead><tr><th>{E(T["digishop.cart.product"])}</th><th>{E(T["digishop.cart.price"])}</th><th>{E(T["digishop.cart.quantity"])}</th><th>{E(T["digishop.cart.total"])}</th></tr></thead><tbody>");
            foreach (var line in view.Lines)
            {
                var key = $"{line.Product.Id}-{line.Variant?.Id ?? 0}";
                body.Append($"<tr><td dir=\"auto\"><a href=\"/shop/product/{E(Uri.EscapeDataString(line.Product.Slug))}\">{E(line.Name)}</a></td><td>{E(_shop.FormatMoney(line.UnitPrice))}</td><td><input type=\"number\" name=\"qty-{key}\" value=\"{line.Quantity}\" min=\"0\" max=\"{ShopService.MaxQuantity}\" aria-label=\"{E(T["digishop.cart.quantity"])}\" /></td><td>{E(_shop.FormatMoney(line.Total))}</td></tr>");
            }
            body.Append("</tbody></table>");
            body.Append($"<div class=\"shop-coupon\"><label for=\"shop-coupon\">{E(T["digishop.coupon.label"])}</label><input id=\"shop-coupon\" name=\"coupon\" value=\"{E(view.CouponCode)}\" dir=\"ltr\" /></div>");
            body.Append($"<div class=\"shop-actions\"><button type=\"submit\">{E(T["digishop.cart.update"])}</button></div></form>");
            if (totals.CouponProblem != null)
                body.Append($"<p class=\"shop-notice\">{E(T[totals.CouponProblem])}</p>");
            body.Append(TotalsTable(totals));
            body.Append($"<p class=\"field-help\">{E(T["digishop.cart.shippingLater"])}</p>");
            body.Append($"<p class=\"shop-actions\"><a class=\"shop-button\" href=\"/shop/checkout\">{E(T["digishop.checkout.go"])}</a></p>");
            var cartData = TotalsData(totals);
            cartData["count"] = view.Count;
            cartData["coupon"] = view.CouponCode;
            cartData["updateUrl"] = "/shop/cart/update";
            cartData["checkoutUrl"] = "/shop/checkout";
            cartData["lines"] = Rows(view.Lines, line => new Dictionary<string, object?>
            {
                ["name"] = line.Name,
                ["url"] = $"/shop/product/{Uri.EscapeDataString(line.Product.Slug)}",
                ["image"] = SafeUrl(line.Product.ImageUrl),
                ["price"] = _shop.FormatMoney(line.UnitPrice),
                ["quantity"] = line.Quantity,
                ["quantityField"] = $"qty-{line.Product.Id}-{line.Variant?.Id ?? 0}",
                ["total"] = _shop.FormatMoney(line.Total)
            });
            await Show(http, "cart", T["digishop.cart.title"], body.ToString(), cartData);
        }

        private async Task UpdateCartAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var cart = await CartFor(http, true);
            var quantities = form.Keys
                .Where(key => key.StartsWith("qty-", StringComparison.Ordinal))
                .ToDictionary(key => key[4..], key => int.TryParse(form[key], out var value) ? value : 0);
            await _shop.UpdateAsync(cart, quantities);
            var problem = await _shop.ApplyCouponAsync(cart, form["coupon"].ToString());
            http.Response.Redirect("/shop/cart?notice=" + (problem ?? "digishop.cart.updated"));
        }

        private static string CountryOf(HttpContext http, string fallback)
        {
            var value = http.Request.Query["country"].ToString().Trim().ToUpperInvariant();
            return value.Length == 2 && value.All(char.IsAsciiLetter) ? value : fallback;
        }

        private async Task CheckoutAsync(HttpContext http)
        {
            var view = await _shop.PriceAsync(await CartFor(http, false));
            if (view.Lines.Count == 0)
            {
                http.Response.Redirect("/shop/cart");
                return;
            }

            var country = CountryOf(http, _shop.Settings.Country.ToUpperInvariant());
            var methods = view.NeedsShipping ? await _shop.ShippingFor(country) : Array.Empty<ShippingMethod>();
            var gateways = _shop.Gateways();
            var totals = await _shop.TotalsAsync(view, country, string.Empty, methods.FirstOrDefault()?.Id ?? 0);
            var name = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;

            var body = new StringBuilder($"<h1>{E(T["digishop.checkout.title"])}</h1>{Notice(http)}");
            body.Append($"<form method=\"get\" action=\"/shop/checkout\" class=\"shop-country\"><label for=\"shop-country-pick\">{E(T["digishop.checkout.country"])}</label><input id=\"shop-country-pick\" name=\"country\" value=\"{E(country)}\" maxlength=\"2\" dir=\"ltr\" /><button type=\"submit\">{E(T["digishop.checkout.updateCountry"])}</button></form>");
            body.Append($"<form method=\"post\" action=\"/shop/checkout\" class=\"shop-checkout\">{Field(http)}<input type=\"hidden\" name=\"country\" value=\"{E(country)}\" />");

            void Input(string key, string label, string type = "text", bool required = false, string value = "", string dir = "auto")
                => body.Append($"<div class=\"shop-field\"><label for=\"shop-{key}\">{E(T[label])}</label><input id=\"shop-{key}\" name=\"{key}\" type=\"{type}\" value=\"{E(value)}\" dir=\"{dir}\"{(required ? " required" : "")} /></div>");

            body.Append($"<fieldset><legend>{E(T["digishop.checkout.contact"])}</legend>");
            Input("name", "digishop.checkout.name", required: true, value: name);
            Input("email", "digishop.checkout.email", "email", true, dir: "ltr");
            Input("phone", "digishop.checkout.phone", "tel", dir: "ltr");
            body.Append("</fieldset>");

            if (view.NeedsShipping)
            {
                body.Append($"<fieldset><legend>{E(T["digishop.checkout.address"])}</legend>");
                Input("address", "digishop.checkout.street", required: true);
                Input("city", "digishop.checkout.city", required: true);
                Input("region", "digishop.checkout.region");
                Input("postalCode", "digishop.checkout.postalCode", dir: "ltr");
                body.Append("</fieldset>");

                body.Append($"<fieldset><legend>{E(T["digishop.checkout.shipping"])}</legend>");
                if (methods.Count == 0)
                    body.Append($"<p class=\"shop-notice\">{E(T["digishop.checkout.noShipping"])}</p>");
                for (var i = 0; i < methods.Count; i++)
                {
                    var cost = _shop.FormatMoney(Pricing.ShippingCost(methods[i], view.Lines, totals.Subtotal - totals.Discount));
                    body.Append($"<label class=\"shop-choice\"><input type=\"radio\" name=\"shippingMethodId\" value=\"{methods[i].Id}\"{(i == 0 ? " checked" : "")} required /> <span dir=\"auto\">{E(methods[i].Name)}</span> · {E(cost)}</label>");
                }
                body.Append("</fieldset>");
            }

            body.Append($"<fieldset><legend>{E(T["digishop.checkout.payment"])}</legend>");
            if (gateways.Count == 0)
                body.Append($"<p class=\"shop-notice\">{E(T["digishop.checkout.noGateway"])}</p>");
            for (var i = 0; i < gateways.Count; i++)
                body.Append($"<label class=\"shop-choice\"><input type=\"radio\" name=\"gatewayId\" value=\"{E(gateways[i].Id)}\"{(i == 0 ? " checked" : "")} required /> <strong>{E(gateways[i].Name)}</strong> <span class=\"field-help\">{E(gateways[i].Description)}</span></label>");
            body.Append("</fieldset>");

            body.Append($"<div class=\"shop-field\"><label for=\"shop-notes\">{E(T["digishop.checkout.notes"])}</label><textarea id=\"shop-notes\" name=\"notes\" rows=\"3\" dir=\"auto\"></textarea></div>");
            body.Append(TotalsTable(totals));
            body.Append($"<button type=\"submit\"{(gateways.Count == 0 || (view.NeedsShipping && methods.Count == 0) ? " disabled" : "")}>{E(T["digishop.checkout.place"])}</button></form>");
            var checkoutData = TotalsData(totals);
            checkoutData["country"] = country;
            checkoutData["name"] = name;
            checkoutData["needsShipping"] = view.NeedsShipping;
            checkoutData["placeUrl"] = "/shop/checkout";
            checkoutData["countryUrl"] = "/shop/checkout";
            checkoutData["fields"] = new[] { "name", "email", "phone", "address", "city", "region", "postalCode", "notes", "country", "shippingMethodId", "gatewayId" };
            checkoutData["shippingMethods"] = Rows(methods, method => new Dictionary<string, object?>
            {
                ["id"] = method.Id,
                ["name"] = method.Name,
                ["cost"] = _shop.FormatMoney(Pricing.ShippingCost(method, view.Lines, totals.Subtotal - totals.Discount))
            });
            checkoutData["gateways"] = Rows(gateways, gateway => new Dictionary<string, object?>
            {
                ["id"] = gateway.Id,
                ["name"] = gateway.Name,
                ["description"] = gateway.Description
            });
            checkoutData["lines"] = Rows(view.Lines, line => new Dictionary<string, object?>
            {
                ["name"] = line.Name,
                ["quantity"] = line.Quantity,
                ["total"] = _shop.FormatMoney(line.Total)
            });
            await Show(http, "checkout", T["digishop.checkout.title"], body.ToString(), checkoutData);
        }

        private static string BaseUrl(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}";

        private async Task PlaceOrderAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var checkout = new CheckoutForm(
                form["name"].ToString(), form["email"].ToString(), form["phone"].ToString(), form["address"].ToString(),
                form["city"].ToString(), form["region"].ToString(), form["postalCode"].ToString(), form["country"].ToString(),
                form["notes"].ToString(), FormInt(form, "shippingMethodId"), form["gatewayId"].ToString());

            var cart = await CartFor(http, true);
            var (order, problem) = await _shop.PlaceOrderAsync(cart, checkout, http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty);
            if (order == null)
            {
                http.Response.Redirect($"/shop/checkout?country={Uri.EscapeDataString(checkout.Country)}&notice={problem}");
                return;
            }

            var gateway = _shop.Gateways().First(item => item.Id == order.GatewayId);
            var site = BaseUrl(http);
            var request = new PaymentRequest(
                order.Number, order.Total, order.Currency, order.CustomerName, order.Email,
                $"{site}/shop/pay/{Uri.EscapeDataString(gateway.Id)}/return?order={Uri.EscapeDataString(order.Number)}&key={order.AccessKey}",
                $"{site}/shop/pay/{Uri.EscapeDataString(gateway.Id)}/notify?order={Uri.EscapeDataString(order.Number)}",
                site);

            PaymentStart start;
            try
            {
                start = await gateway.StartAsync(request, http.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
            {
                _context.Logger.LogError($"DigiShop: {gateway.Id} could not start payment for {order.Number}: {ex.Message}");
                start = PaymentStart.Done(PaymentResult.Failed(ex.Message));
            }

            if (start.Result != null)
                await _shop.ApplyPaymentAsync(order.Number, gateway.Id, start.Result);

            if (!string.IsNullOrEmpty(start.RedirectUrl) && start.Result == null)
                http.Response.Redirect(start.RedirectUrl);
            else
                http.Response.Redirect($"/shop/order/{Uri.EscapeDataString(order.Number)}?key={order.AccessKey}");
        }

        private static async Task<Dictionary<string, string>> ValuesAsync(HttpContext http)
        {
            var values = http.Request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            if (http.Request.HasFormContentType)
            {
                foreach (var pair in await http.Request.ReadFormAsync())
                    values[pair.Key] = pair.Value.ToString();
            }

            return values;
        }

        private async Task<(ShopOrder? Order, IPaymentGateway? Gateway)> ResolveAsync(string gatewayId, string number)
        {
            var order = await _shop.FindOrderAsync(number);
            var gateway = _shop.Gateways().FirstOrDefault(item => item.Id == gatewayId);
            return order == null || gateway == null || !order.GatewayId.Equals(gateway.Id, StringComparison.OrdinalIgnoreCase) ? (null, null) : (order, gateway);
        }

        private async Task ReturnAsync(HttpContext http, string gateway)
        {
            var values = await ValuesAsync(http);
            var (order, payment) = await ResolveAsync(gateway, values.GetValueOrDefault("order") ?? string.Empty);
            if (order == null || payment == null || !CryptographicEquals(order.AccessKey, values.GetValueOrDefault("key")))
            {
                http.Response.Redirect("/shop?notice=digishop.order.notFound");
                return;
            }

            if (order.Status is OrderStatus.Pending or OrderStatus.Failed)
            {
                var result = await payment.CompleteAsync(new PaymentCallback(order.Number, order.Total, order.Currency, false, values), http.RequestAborted);
                await _shop.ApplyPaymentAsync(order.Number, payment.Id, result);
            }

            http.Response.Redirect($"/shop/order/{Uri.EscapeDataString(order.Number)}?key={order.AccessKey}");
        }

        private async Task NotifyAsync(HttpContext http, string gateway)
        {
            var values = await ValuesAsync(http);
            var (order, payment) = await ResolveAsync(gateway, values.GetValueOrDefault("order") ?? string.Empty);
            if (order == null || payment == null)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var result = await payment.CompleteAsync(new PaymentCallback(order.Number, order.Total, order.Currency, true, values), http.RequestAborted);
            await _shop.ApplyPaymentAsync(order.Number, payment.Id, result);
            http.Response.StatusCode = StatusCodes.Status200OK;
        }

        private static bool CryptographicEquals(string expected, string? actual)
            => actual != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));

        private async Task OrderAsync(HttpContext http, string number)
        {
            var order = await _shop.FindOrderAsync(number);
            if (order == null || !CryptographicEquals(order.AccessKey, http.Request.Query["key"].ToString()))
            {
                await NotFound(http, "digishop.order.notFound");
                return;
            }

            var items = await _shop.OrderItemsAsync(order.Id);
            var body = new StringBuilder();
            body.Append($"<h1>{E(T.Get("digishop.order.title", new { number = order.Number }))}</h1>");
            body.Append($"<p class=\"shop-status shop-status-{order.Status.ToString().ToLowerInvariant()}\">{E(T["digishop.status." + order.Status])}</p>");
            if (!string.IsNullOrEmpty(order.PaymentMessage))
                body.Append($"<p class=\"field-help\" dir=\"auto\">{E(order.PaymentMessage)}</p>");
            if (order.Status is OrderStatus.Failed)
                body.Append($"<p class=\"shop-notice\">{E(T["digishop.order.failedHelp"])}</p>");

            body.Append($"<table class=\"shop-cart\"><thead><tr><th>{E(T["digishop.cart.product"])}</th><th>{E(T["digishop.cart.quantity"])}</th><th>{E(T["digishop.cart.total"])}</th></tr></thead><tbody>");
            foreach (var item in items)
                body.Append($"<tr><td dir=\"auto\">{E(item.Name)}</td><td>{E(T.Number(item.Quantity))}</td><td>{E(_shop.FormatMoney(item.LineTotal))}</td></tr>");
            body.Append("</tbody></table>");
            body.Append(TotalsTable(new Totals(order.Subtotal, order.Discount, order.Shipping, order.Tax, order.Total, null)));
            body.Append($"<p><a href=\"/shop\">{E(T["digishop.shop.back"])}</a></p>");
            var orderData = TotalsData(new Totals(order.Subtotal, order.Discount, order.Shipping, order.Tax, order.Total, null));
            orderData["number"] = order.Number;
            orderData["status"] = order.Status.ToString();
            orderData["statusText"] = T["digishop.status." + order.Status];
            orderData["failed"] = order.Status == OrderStatus.Failed;
            orderData["paymentMessage"] = order.PaymentMessage;
            orderData["customer"] = order.CustomerName;
            orderData["email"] = order.Email;
            orderData["placed"] = T.Date(order.CreatedAt, "g");
            orderData["items"] = Rows(items, item => new Dictionary<string, object?>
            {
                ["name"] = item.Name,
                ["quantity"] = item.Quantity,
                ["price"] = _shop.FormatMoney(item.UnitPrice),
                ["total"] = _shop.FormatMoney(item.LineTotal)
            });
            await Show(http, "order", T.Get("digishop.order.title", new { number = order.Number }), body.ToString(), orderData);
        }
    }
}
