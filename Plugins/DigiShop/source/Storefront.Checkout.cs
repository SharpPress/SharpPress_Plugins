using System.Text;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        public static readonly IReadOnlyDictionary<string, string> ProblemFields = new Dictionary<string, string>
        {
            ["digishop.checkout.nameRequired"] = "name",
            ["digishop.checkout.emailRequired"] = "email",
            ["digishop.checkout.addressRequired"] = "address",
            ["digishop.checkout.shippingRequired"] = "shippingMethodId",
            ["digishop.checkout.gatewayRequired"] = "gatewayId"
        };

        private Task CheckoutAsync(HttpContext http) => CheckoutPageAsync(http, null, null);

        private async Task CheckoutPageAsync(HttpContext http, CheckoutForm? values, string? problem)
        {
            var view = await _shop.PriceAsync(await CartFor(http, false));
            if (view.Lines.Count == 0)
            {
                http.Response.Redirect("/shop/cart");
                return;
            }

            var account = SignedInName(http);
            var addresses = account.Length > 0 ? await Store().AddressesAsync(account) : Array.Empty<ShopAddress>();
            if (values == null && addresses.FirstOrDefault(address => address.IsDefault) is { } preferred)
                values = new CheckoutForm(preferred.CustomerName, string.Empty, preferred.Phone, preferred.Address, preferred.City, preferred.Region, preferred.PostalCode, string.Empty, 0, string.Empty);

            var methods = view.NeedsShipping ? await _shop.ShippingMethodsAsync() : Array.Empty<ShippingMethod>();
            var chosenMethod = methods.FirstOrDefault(method => method.Id == values?.ShippingMethodId) ?? methods.FirstOrDefault();
            var gateways = _shop.Gateways();
            var chosenGateway = gateways.FirstOrDefault(gateway => gateway.Id == values?.GatewayId) ?? gateways.FirstOrDefault();
            var totals = await _shop.TotalsAsync(view, chosenMethod?.Id ?? 0);
            var signedIn = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;
            var errorField = problem != null && ProblemFields.TryGetValue(problem, out var field) ? field : string.Empty;
            var crumbs = new[] { new PageLink(T["digishop.shop.title"], "/shop"), new PageLink(T["digishop.cart.title"], "/shop/cart"), new PageLink(T["digishop.checkout.title"], "/shop/checkout") };

            var body = new StringBuilder();
            body.Append(Crumbs(crumbs));
            body.Append($"<header class=\"shop-head\"><h1>{E(T["digishop.checkout.title"])}</h1></header>");
            body.Append(Notice(http));
            if (problem != null)
                body.Append($"<div class=\"shop-notice shop-notice-error\" role=\"alert\"><p>{E(T[problem])}</p>{(errorField.Length > 0 ? $"<p><a href=\"#shop-{E(errorField)}\">{E(T["digishop.checkout.fixField"])}</a></p>" : "")}</div>");

            body.Append("<div class=\"shop-checkout-layout\">");
            body.Append("<div class=\"shop-checkout-main\">");
            body.Append($"<form method=\"post\" action=\"/shop/checkout\" class=\"shop-checkout\" novalidate>{Field(http)}");

            void Input(string key, string label, string value, string type = "text", bool required = false, string dir = "auto", string autocomplete = "")
            {
                var invalid = key == errorField;
                body.Append($"<div class=\"shop-field{(invalid ? " is-invalid" : "")}\"><label for=\"shop-{key}\">{E(T[label])}{(required ? "" : $" <span class=\"shop-optional\">{E(T["digishop.checkout.optional"])}</span>")}</label>");
                body.Append($"<input id=\"shop-{key}\" name=\"{key}\" type=\"{type}\" value=\"{E(value)}\" dir=\"{dir}\"{(required ? " required aria-required=\"true\"" : "")}{(autocomplete.Length > 0 ? $" autocomplete=\"{autocomplete}\"" : "")}{(invalid ? $" aria-invalid=\"true\" aria-describedby=\"shop-{key}-error\" autofocus" : "")} />");
                if (invalid)
                    body.Append($"<p class=\"shop-field-error\" id=\"shop-{key}-error\">{E(T[problem!])}</p>");
                body.Append("</div>");
            }

            var step = 1;
            string Legend(string key) => $"<legend><span class=\"shop-step\">{E(T.Number(step++))}</span> {E(T[key])}</legend>";

            body.Append($"<fieldset class=\"shop-step-box\">{Legend("digishop.checkout.contact")}");
            Input("name", "digishop.checkout.name", values?.Name ?? signedIn, required: true, autocomplete: "name");
            Input("email", "digishop.checkout.email", values?.Email ?? string.Empty, "email", true, "ltr", "email");
            Input("phone", "digishop.checkout.phone", values?.Phone ?? string.Empty, "tel", dir: "ltr", autocomplete: "tel");
            body.Append("</fieldset>");

            if (view.NeedsShipping)
            {
                body.Append($"<fieldset class=\"shop-step-box\">{Legend("digishop.checkout.address")}");
                if (addresses.Count > 0)
                {
                    body.Append($"<div class=\"shop-field\"><label for=\"shop-saved-address\">{E(T["digishop.account.savedAddress"])}</label><select id=\"shop-saved-address\">");
                    foreach (var address in addresses)
                        body.Append($"<option value=\"{address.Id}\"{(address.IsDefault ? " selected" : "")} data-name=\"{E(address.CustomerName)}\" data-phone=\"{E(address.Phone)}\" data-address=\"{E(address.Address)}\" data-city=\"{E(address.City)}\" data-region=\"{E(address.Region)}\" data-postal-code=\"{E(address.PostalCode)}\">{E(address.Label.Length > 0 ? address.Label : address.CustomerName)}</option>");
                    body.Append("</select></div>");
                }

                Input("address", "digishop.checkout.street", values?.Address ?? string.Empty, required: true, autocomplete: "street-address");
                body.Append("<div class=\"shop-field-row\">");
                Input("city", "digishop.checkout.city", values?.City ?? string.Empty, required: true, autocomplete: "address-level2");
                Input("region", "digishop.checkout.region", values?.Region ?? string.Empty, autocomplete: "address-level1");
                Input("postalCode", "digishop.checkout.postalCode", values?.PostalCode ?? string.Empty, dir: "ltr", autocomplete: "postal-code");
                body.Append("</div></fieldset>");

                body.Append($"<fieldset class=\"shop-step-box{(errorField == "shippingMethodId" ? " is-invalid" : "")}\" id=\"shop-shippingMethodId\">{Legend("digishop.checkout.shipping")}");
                if (methods.Count == 0)
                    body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T["digishop.checkout.noShipping"])}</p>");
                foreach (var method in methods)
                {
                    var cost = Pricing.ShippingCost(method, view.Lines, totals.Subtotal - totals.Discount);
                    body.Append($"<label class=\"shop-choice\"><input type=\"radio\" name=\"shippingMethodId\" value=\"{method.Id}\"{(method == chosenMethod ? " checked" : "")} required /> <span class=\"shop-choice-name\" dir=\"auto\">{E(method.Name)}</span> <span class=\"shop-choice-price\">{E(cost == 0 ? T["digishop.checkout.free"] : _shop.FormatMoney(cost))}</span></label>");
                }
                body.Append("</fieldset>");
            }

            body.Append($"<fieldset class=\"shop-step-box{(errorField == "gatewayId" ? " is-invalid" : "")}\" id=\"shop-gatewayId\">{Legend("digishop.checkout.payment")}");
            if (gateways.Count == 0)
                body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T["digishop.checkout.noGateway"])}</p>");
            foreach (var gateway in gateways)
                body.Append($"<label class=\"shop-choice\"><input type=\"radio\" name=\"gatewayId\" value=\"{E(gateway.Id)}\"{(gateway == chosenGateway ? " checked" : "")} required /> <span class=\"shop-choice-name\">{E(gateway.Name)}</span> <span class=\"shop-help\" dir=\"auto\">{E(gateway.Description)}</span></label>");
            body.Append("</fieldset>");

            var saveChecked = http.Request.Method == HttpMethods.Post ? http.Request.Form["saveAddress"] == "1" : addresses.Count == 0;
            if (account.Length > 0 && addresses.Count < Accounts.MaxAddresses)
                body.Append($"<label class=\"shop-check\"><input type=\"checkbox\" name=\"saveAddress\" value=\"1\"{(saveChecked ? " checked" : "")} /> {E(T["digishop.account.saveThis"])}</label>");
            body.Append($"<div class=\"shop-field\"><label for=\"shop-notes\">{E(T["digishop.checkout.notes"])}</label><textarea id=\"shop-notes\" name=\"notes\" rows=\"3\" dir=\"auto\" maxlength=\"1000\">{E(values?.Notes)}</textarea></div>");
            var blocked = gateways.Count == 0 || (view.NeedsShipping && methods.Count == 0);
            body.Append($"<button type=\"submit\" class=\"shop-button shop-button-block shop-place\"{(blocked ? " disabled" : "")}>{E(T.Get("digishop.checkout.placeTotal", new { total = _shop.FormatMoney(totals.Total) }))}</button>");
            body.Append($"<p class=\"shop-help\">{E(T["digishop.checkout.secure"])}</p></form></div>");

            body.Append($"<aside class=\"shop-summary\"><details class=\"shop-summary-details\" open><summary><span>{E(T["digishop.cart.summary"])}</span> <strong>{E(_shop.FormatMoney(totals.Total))}</strong></summary><ul class=\"shop-mini-lines\">");
            foreach (var line in view.Lines)
            {
                var image = SafeUrl(line.Product.ImageUrl);
                body.Append($"<li>{(image.Length > 0 ? $"<img src=\"{E(image)}\" alt=\"\" width=\"56\" height=\"56\" loading=\"lazy\" />" : "<span class=\"shop-card-placeholder\"></span>")}<span class=\"shop-mini-name\" dir=\"auto\">{E(line.Name)} <small>× {E(T.Number(line.Quantity))}</small></span><strong>{E(_shop.FormatMoney(line.Total))}</strong></li>");
            }
            body.Append("</ul>");
            if (totals.CouponProblem != null)
                body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T[totals.CouponProblem])}</p>");
            body.Append(TotalsTable(totals));
            body.Append($"<p><a href=\"/shop/cart\">{E(T["digishop.checkout.editCart"])}</a></p></details></aside>");
            body.Append("</div>");

            var checkoutData = TotalsData(totals);
            checkoutData["name"] = values?.Name ?? signedIn;
            checkoutData["values"] = new Dictionary<string, object?>
            {
                ["name"] = values?.Name ?? signedIn, ["email"] = values?.Email ?? string.Empty, ["phone"] = values?.Phone ?? string.Empty,
                ["address"] = values?.Address ?? string.Empty, ["city"] = values?.City ?? string.Empty, ["region"] = values?.Region ?? string.Empty,
                ["postalCode"] = values?.PostalCode ?? string.Empty, ["notes"] = values?.Notes ?? string.Empty
            };
            checkoutData["problem"] = problem == null ? string.Empty : T[problem];
            checkoutData["errorField"] = errorField;
            checkoutData["needsShipping"] = view.NeedsShipping;
            checkoutData["placeUrl"] = "/shop/checkout";
            checkoutData["blocked"] = blocked;
            checkoutData["fields"] = new[] { "name", "email", "phone", "address", "city", "region", "postalCode", "notes", "shippingMethodId", "gatewayId" };
            checkoutData["shippingMethods"] = Rows(methods, method => new Dictionary<string, object?>
            {
                ["id"] = method.Id,
                ["name"] = method.Name,
                ["cost"] = _shop.FormatMoney(Pricing.ShippingCost(method, view.Lines, totals.Subtotal - totals.Discount)),
                ["selected"] = method == chosenMethod
            });
            checkoutData["gateways"] = Rows(gateways, gateway => new Dictionary<string, object?>
            {
                ["id"] = gateway.Id,
                ["name"] = gateway.Name,
                ["description"] = gateway.Description,
                ["selected"] = gateway == chosenGateway
            });
            checkoutData["lines"] = Rows(view.Lines, LineData);
            await Render(http, new[] { "checkout" }, T["digishop.checkout.title"], body.ToString(), checkoutData, problem == null ? 200 : StatusCodes.Status422UnprocessableEntity, robots: "noindex,nofollow", crumbs: crumbs);
        }

        private string BaseUrl(HttpContext http) => _context.Pages.SiteUrl(http).TrimEnd('/');

        private async Task PlaceOrderAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            string Value(string key, int max)
            {
                var value = form[key].ToString().Trim();
                return value.Length > max ? value[..max] : value;
            }
            var checkout = new CheckoutForm(
                Value("name", 120), Value("email", 200), Value("phone", 50), Value("address", 300),
                Value("city", 120), Value("region", 120), Value("postalCode", 20),
                Value("notes", 1000), FormInt(form, "shippingMethodId"), Value("gatewayId", 60));

            var cart = await CartFor(http, true);
            var username = SignedInName(http);
            var (order, problem) = await _shop.PlaceOrderAsync(cart, checkout, username);
            if (order == null)
            {
                if (problem == "digishop.cart.empty")
                {
                    http.Response.Redirect("/shop/cart");
                    return;
                }

                await CheckoutPageAsync(http, checkout, problem);
                return;
            }

            _shop.RememberSite(BaseUrl(http));
            await _shop.MailPlacedAsync(order);

            if (username.Length > 0 && form["saveAddress"] == "1")
            {
                var saved = await Store().SaveAddressAsync(username, new ShopAddress
                {
                    CustomerName = checkout.Name,
                    Phone = checkout.Phone,
                    Address = checkout.Address,
                    City = checkout.City,
                    Region = checkout.Region,
                    PostalCode = checkout.PostalCode
                });
                if (saved.Problem is { } savedProblem && !savedProblem.StartsWith("digishop.checkout.", StringComparison.Ordinal))
                    _context.Logger.LogError($"DigiShop: the checkout address for {username} was not saved: {savedProblem}");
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

        public static IReadOnlyList<(string Key, bool Done, bool Current)> Progress(OrderStatus status)
        {
            var steps = new[] { OrderStatus.Pending, OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Completed };
            var reached = status switch
            {
                OrderStatus.Pending or OrderStatus.Failed => 0,
                OrderStatus.Paid or OrderStatus.Processing => 1,
                OrderStatus.Shipped => 2,
                OrderStatus.Completed => 3,
                _ => -1
            };
            return steps.Select((step, position) => ("digishop.progress." + step, position <= reached, position == reached)).ToList();
        }

        private async Task OrderAsync(HttpContext http, string number)
        {
            var order = await _shop.FindOrderAsync(number);
            if (order == null || !CryptographicEquals(order.AccessKey, http.Request.Query["key"].ToString()))
            {
                await NotFound(http, "digishop.order.notFound");
                return;
            }

            var (title, body, data) = await OrderViewAsync(order);
            await Render(http, new[] { "order" }, title, body + ClaimHtml(http, order, SignedInName(http)), data, robots: "noindex,nofollow");
        }

        private string ClaimHtml(HttpContext http, ShopOrder order, string username)
        {
            if (username.Length == 0)
                return string.Empty;
            if (order.Username.Length == 0)
                return $"<section class=\"shop-claim\"><form method=\"post\" action=\"{E(Local(http, "/shop/order/" + Uri.EscapeDataString(order.Number) + "/claim"))}\">{Field(http)}<input type=\"hidden\" name=\"key\" value=\"{E(order.AccessKey)}\" /><button type=\"submit\" class=\"shop-button\">{E(T["digishop.account.claim"])}</button></form></section>";
            if (Accounts.Owns(order.Username, username))
                return $"<p><a class=\"shop-button shop-button-quiet\" href=\"{E(OrderLinkUrl(http, order))}\">{E(T["digishop.account.inAccount"])}</a></p>";
            return string.Empty;
        }

        private async Task<(string Title, string Body, Dictionary<string, object?> Data)> OrderViewAsync(ShopOrder order)
        {
            var items = await _shop.OrderItemsAsync(order.Id);
            var title = T.Get("digishop.order.title", new { number = order.Number });
            var body = new StringBuilder();
            body.Append($"<header class=\"shop-head\"><h1>{E(title)}</h1><p class=\"shop-head-count\">{E(T.Get("digishop.order.placedOn", new { date = T.Date(order.CreatedAt, "g") }))}</p></header>");
            body.Append($"<p class=\"shop-status shop-status-{order.Status.ToString().ToLowerInvariant()}\" role=\"status\">{E(T["digishop.status." + order.Status])}</p>");

            var progress = Progress(order.Status);
            if (order.Status is not (OrderStatus.Cancelled or OrderStatus.Refunded))
            {
                body.Append($"<ol class=\"shop-progress\" aria-label=\"{E(T["digishop.order.progress"])}\">");
                foreach (var (key, done, current) in progress)
                    body.Append($"<li class=\"{(done ? "is-done" : "")}{(current ? " is-current" : "")}\"{(current ? " aria-current=\"step\"" : "")}>{E(T[key])}</li>");
                body.Append("</ol>");
            }

            body.Append($"<p class=\"shop-next\">{E(T["digishop.next." + order.Status])}</p>");
            if (!string.IsNullOrEmpty(order.PaymentMessage))
                body.Append($"<p class=\"shop-help\" dir=\"auto\">{E(order.PaymentMessage)}</p>");

            body.Append("<div class=\"shop-cart-layout\"><section class=\"shop-order-items\">");
            body.Append($"<h2>{E(T["digishop.order.items"])}</h2><ul class=\"shop-mini-lines\">");
            foreach (var item in items)
                body.Append($"<li><span class=\"shop-mini-name\" dir=\"auto\">{E(item.Name)} <small>× {E(T.Number(item.Quantity))}</small></span><strong>{E(_shop.FormatMoney(item.LineTotal))}</strong></li>");
            body.Append("</ul>");
            if (order.Address.Length > 0)
                body.Append($"<h2>{E(T["digishop.checkout.address"])}</h2><address dir=\"auto\">{E(order.CustomerName)}<br />{E(order.Address)}<br />{E(order.City)} {E(order.Region)} {E(order.PostalCode)}</address>");
            body.Append("</section><aside class=\"shop-summary\">");
            body.Append(TotalsTable(new Totals(order.Subtotal, order.Discount, order.Shipping, order.Tax, order.Total, null)));
            body.Append($"<a class=\"shop-button shop-button-block shop-button-quiet\" href=\"/shop\">{E(T["digishop.shop.back"])}</a></aside></div>");

            var orderData = TotalsData(new Totals(order.Subtotal, order.Discount, order.Shipping, order.Tax, order.Total, null));
            orderData["number"] = order.Number;
            orderData["status"] = order.Status.ToString();
            orderData["statusText"] = T["digishop.status." + order.Status];
            orderData["nextText"] = T["digishop.next." + order.Status];
            orderData["failed"] = order.Status == OrderStatus.Failed;
            orderData["paymentMessage"] = order.PaymentMessage;
            orderData["customer"] = order.CustomerName;
            orderData["email"] = order.Email;
            orderData["address"] = order.Address;
            orderData["city"] = order.City;
            orderData["placed"] = T.Date(order.CreatedAt, "g");
            orderData["progress"] = Rows(progress, step => new Dictionary<string, object?> { ["label"] = T[step.Key], ["done"] = step.Done, ["current"] = step.Current });
            orderData["items"] = Rows(items, item => new Dictionary<string, object?>
            {
                ["name"] = item.Name,
                ["quantity"] = item.Quantity,
                ["price"] = _shop.FormatMoney(item.UnitPrice),
                ["total"] = _shop.FormatMoney(item.LineTotal)
            });
            return (title, body.ToString(), orderData);
        }
    }
}
