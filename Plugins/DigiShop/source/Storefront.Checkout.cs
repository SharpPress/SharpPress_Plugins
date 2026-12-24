using System.Text;
using DigiShop.Extensions;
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
            ["digishop.checkout.phoneRequired"] = "phone",
            ["digishop.checkout.addressRequired"] = "address",
            ["digishop.checkout.shippingRequired"] = "shippingMethodId",
            ["digishop.checkout.gatewayRequired"] = "gatewayId"
        };

        private Task CheckoutAsync(HttpContext http) => CheckoutPageAsync(http, null, null);

        private async Task CheckoutPageAsync(HttpContext http, CheckoutForm? values, string? problem)
        {
            var cart = await CartFor(http, false);
            var view = await _shop.PriceAsync(cart);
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
            var totals = await _shop.TotalsAsync(view, chosenMethod?.Id ?? 0);
            var plan = await _shop.PlanCreditsAsync(account, values?.Credits, totals.Total);
            var gateways = _shop.GatewayChoices(ShopService.Terms(view, totals.Total, plan.Due, _shop.Currency));
            var usable = gateways.Where(choice => choice.Offer.Available).ToList();
            var chosenGateway = usable.FirstOrDefault(choice => choice.Gateway.Id == values?.GatewayId) ?? usable.FirstOrDefault();
            totals = totals.WithFee(plan.CoversAll ? 0m : chosenGateway?.Offer.Fee ?? 0m);
            var due = plan.Due + totals.Fee;
            var used = plan.Lines.Where(line => line.Amount > 0).Select(line => (line.ReceiptName, line.Amount)).ToList();
            var signedIn = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;
            var layout = _shop.Layout().ForCart(view.Lines.Select(line => line.Product.Id));
            var errorField = problem != null && ProblemFields.TryGetValue(problem, out var field) ? field : string.Empty;
            var problemText = problem == null ? string.Empty : T[problem];
            if (problem != null && problem.StartsWith(CheckoutLayout.ProblemPrefix, StringComparison.Ordinal) && layout.Field(problem[CheckoutLayout.ProblemPrefix.Length..]) is { } badField)
            {
                errorField = CheckoutLayout.InputPrefix + badField.Key;
                problemText = T.Get("digishop.checkout.fieldInvalid", new { field = badField.Label });
            }
            if (problem != null && problem.StartsWith(ShopService.CreditProblemPrefix, StringComparison.Ordinal))
            {
                var line = plan.Lines.FirstOrDefault(line => line.Id == problem[ShopService.CreditProblemPrefix.Length..]);
                errorField = line == null ? string.Empty : "credit-" + line.Id;
                problemText = line is { Problem.Length: > 0 } ? line.Problem : T["digishop.credit.changed"];
            }
            var crumbs = new[] { new PageLink(T["digishop.shop.title"], "/shop"), new PageLink(T["digishop.cart.title"], "/shop/cart"), new PageLink(T["digishop.checkout.title"], "/shop/checkout") };

            var body = new StringBuilder();
            body.Append(Crumbs(crumbs));
            body.Append($"<header class=\"shop-head\"><h1>{E(T["digishop.checkout.title"])}</h1></header>");
            body.Append(Notice(http));
            if (problem != null)
                body.Append($"<div class=\"shop-notice shop-notice-error\" role=\"alert\"><p>{E(problemText)}</p>{(errorField.Length > 0 ? $"<p><a href=\"#shop-{E(errorField)}\">{E(T["digishop.checkout.fixField"])}</a></p>" : "")}</div>");

            body.Append("<div class=\"shop-checkout-layout\">");
            body.Append("<div class=\"shop-checkout-main\">");
            body.Append($"<form method=\"post\" action=\"/shop/checkout\" class=\"shop-checkout\" novalidate>{Field(http)}");

            void Input(string key, string label, string value, string type = "text", bool required = false, string dir = "auto", string autocomplete = "", bool literal = false, string help = "", IReadOnlyList<string>? options = null, int maxLength = 0)
            {
                var invalid = key == errorField;
                var labelText = literal ? label : T[label];
                body.Append($"<div class=\"shop-field{(invalid ? " is-invalid" : "")}\"><label for=\"shop-{key}\">{E(labelText)}{(required ? "" : $" <span class=\"shop-optional\">{E(T["digishop.checkout.optional"])}</span>")}</label>");
                var described = string.Join(' ', new[] { invalid ? $"shop-{key}-error" : "", help.Length > 0 ? $"shop-{key}-help" : "" }.Where(id => id.Length > 0));
                var common = $"id=\"shop-{key}\" name=\"{key}\"{(required ? " required aria-required=\"true\"" : "")}{(described.Length > 0 ? $" aria-describedby=\"{described}\"" : "")}{(invalid ? " aria-invalid=\"true\" autofocus" : "")}";
                if (options != null)
                {
                    body.Append($"<select {common}><option value=\"\"></option>");
                    foreach (var option in options)
                        body.Append($"<option value=\"{E(option)}\"{(option == value ? " selected" : "")}>{E(option)}</option>");
                    body.Append("</select>");
                }
                else
                {
                    body.Append($"<input {common} type=\"{type}\" value=\"{E(value)}\" dir=\"{dir}\"{(maxLength > 0 ? $" maxlength=\"{maxLength}\"" : "")}{(autocomplete.Length > 0 ? $" autocomplete=\"{autocomplete}\"" : "")} />");
                }
                if (help.Length > 0)
                    body.Append($"<p class=\"shop-help\" id=\"shop-{key}-help\" dir=\"auto\">{E(help)}</p>");
                if (invalid)
                    body.Append($"<p class=\"shop-field-error\" id=\"shop-{key}-error\">{E(problemText)}</p>");
                body.Append("</div>");
            }

            var step = 1;
            string Legend(string key) => $"<legend><span class=\"shop-step\">{E(T.Number(step++))}</span> {E(T[key])}</legend>";

            body.Append($"<fieldset class=\"shop-step-box\">{Legend("digishop.checkout.contact")}");
            Input("name", "digishop.checkout.name", values?.Name ?? signedIn, required: true, autocomplete: "name");
            if (layout.Email != FieldMode.Hidden)
                Input("email", "digishop.checkout.email", values?.Email ?? string.Empty, "email", layout.Email == FieldMode.Required, "ltr", "email");
            if (layout.Phone != FieldMode.Hidden)
                Input("phone", "digishop.checkout.phone", values?.Phone ?? string.Empty, "tel", layout.Phone == FieldMode.Required, "ltr", "tel");
            foreach (var extra in layout.Fields)
            {
                var type = extra.Type is "number" or "email" or "tel" ? extra.Type : "text";
                Input(CheckoutLayout.InputPrefix + extra.Key, extra.Label, values?.Extra?.GetValueOrDefault(extra.Key) ?? string.Empty, type, extra.Required,
                    extra.Type is "email" or "tel" or "number" ? "ltr" : "auto", literal: true, help: extra.Help, options: extra.Type == "select" ? extra.Options ?? Array.Empty<string>() : null, maxLength: extra.MaxLength);
            }
            var sections = await CheckoutSectionsAsync(http, ShopService.Snapshot(cart, view));
            body.Append(sections);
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

            if (plan.Lines.Count > 0)
            {
                body.Append($"<fieldset class=\"shop-step-box\">{Legend("digishop.credit.title")}");
                foreach (var line in plan.Lines)
                {
                    var id = "credit-" + line.Id;
                    if (line.NeedsCode)
                        body.Append($"<div class=\"shop-field{(line.Problem.Length > 0 ? " is-invalid" : "")}\"><label for=\"shop-{id}\">{E(line.Label)} <span class=\"shop-optional\">{E(T["digishop.checkout.optional"])}</span></label><input id=\"shop-{id}\" name=\"{id}\" type=\"text\" dir=\"ltr\" maxlength=\"100\" autocomplete=\"off\" value=\"{E(line.Input)}\" />");
                    else
                        body.Append($"<div class=\"shop-field\"><label class=\"shop-check\"><input id=\"shop-{id}\" name=\"{id}\" type=\"checkbox\" value=\"1\"{(line.Input.Length > 0 ? " checked" : "")} /> {E(line.Label)}</label>");
                    if (line.Help.Length > 0)
                        body.Append($"<p class=\"shop-help\">{E(line.Help)}</p>");
                    if (line.Problem.Length > 0)
                        body.Append($"<p class=\"shop-field-error\">{E(line.Problem)}</p>");
                    if (line.Amount > 0)
                        body.Append($"<p class=\"shop-help\">{E(T.Get("digishop.credit.used", new { amount = _shop.FormatMoney(line.Amount) }))}</p>");
                    body.Append("</div>");
                }
                body.Append($"<button type=\"submit\" name=\"applyCredit\" value=\"1\" class=\"shop-button shop-button-quiet\">{E(T["digishop.credit.apply"])}</button></fieldset>");
            }

            body.Append($"<fieldset class=\"shop-step-box{(errorField == "gatewayId" ? " is-invalid" : "")}\" id=\"shop-gatewayId\">{Legend("digishop.checkout.payment")}");
            if (plan.CoversAll)
                body.Append($"<p class=\"shop-help\">{E(T["digishop.credit.coversAll"])}</p>");
            else if (usable.Count == 0)
                body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T["digishop.checkout.noGateway"])}</p>");
            foreach (var choice in plan.CoversAll ? Array.Empty<GatewayChoice>() : gateways)
            {
                var (gateway, offer) = choice;
                body.Append($"<label class=\"shop-choice{(offer.Available ? "" : " is-empty")}\"><input type=\"radio\" name=\"gatewayId\" value=\"{E(gateway.Id)}\"{(choice == chosenGateway ? " checked" : "")}{(offer.Available ? " required" : " disabled")} /> <span class=\"shop-choice-name\">{E(gateway.Name)}</span>");
                if (offer.Fee > 0)
                    body.Append($" <span class=\"shop-choice-price\">+ <bdi>{E(_shop.FormatMoney(offer.Fee))}</bdi></span>");
                body.Append($" <span class=\"shop-help\" dir=\"auto\">{E(gateway.Description)}</span>");
                if (offer.Note.Length > 0)
                    body.Append($" <span class=\"shop-help\" dir=\"auto\">{E(offer.Note)}</span>");
                body.Append("</label>");
            }
            body.Append("</fieldset>");

            var saveChecked = http.Request.Method == HttpMethods.Post ? http.Request.Form["saveAddress"] == "1" : addresses.Count == 0;
            if (account.Length > 0 && addresses.Count < Accounts.MaxAddresses)
                body.Append($"<label class=\"shop-check\"><input type=\"checkbox\" name=\"saveAddress\" value=\"1\"{(saveChecked ? " checked" : "")} /> {E(T["digishop.account.saveThis"])}</label>");
            if (layout.Notes != FieldMode.Hidden)
                body.Append($"<div class=\"shop-field\"><label for=\"shop-notes\">{E(T["digishop.checkout.notes"])}</label><textarea id=\"shop-notes\" name=\"notes\" rows=\"3\" dir=\"auto\" maxlength=\"1000\">{E(values?.Notes)}</textarea></div>");
            var blocked = (usable.Count == 0 && plan.Lines.Count == 0) || (view.NeedsShipping && methods.Count == 0);
            body.Append($"<button type=\"submit\" class=\"shop-button shop-button-block shop-place\"{(blocked ? " disabled" : "")}>{E(T.Get("digishop.checkout.placeTotal", new { total = _shop.FormatMoney(due) }))}</button>");
            body.Append($"<p class=\"shop-help\">{E(T["digishop.checkout.secure"])}</p></form></div>");

            body.Append($"<aside class=\"shop-summary\"><details class=\"shop-summary-details\" open><summary><span>{E(T["digishop.cart.summary"])}</span> <strong>{E(_shop.FormatMoney(due))}</strong></summary><ul class=\"shop-mini-lines\">");
            foreach (var line in view.Lines)
            {
                var image = SafeUrl(line.Product.ImageUrl);
                body.Append($"<li>{(image.Length > 0 ? $"<img src=\"{E(image)}\" alt=\"\" width=\"56\" height=\"56\" loading=\"lazy\" />" : "<span class=\"shop-card-placeholder\"></span>")}<span class=\"shop-mini-name\" dir=\"auto\">{E(line.Name)} <small>× {E(T.Number(line.Quantity))}</small></span><strong>{E(_shop.FormatMoney(line.Total))}</strong></li>");
            }
            body.Append("</ul>");
            if (totals.CouponProblem != null)
                body.Append($"<p class=\"shop-notice shop-notice-error\">{E(T[totals.CouponProblem])}</p>");
            body.Append(TotalsTable(totals, credits: used));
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
            checkoutData["extraFields"] = Rows(layout.Fields, extra => new Dictionary<string, object?>
            {
                ["name"] = CheckoutLayout.InputPrefix + extra.Key,
                ["key"] = extra.Key,
                ["label"] = extra.Label,
                ["type"] = extra.Type,
                ["required"] = extra.Required,
                ["help"] = extra.Help,
                ["maxLength"] = extra.MaxLength,
                ["options"] = extra.Options ?? Array.Empty<string>(),
                ["value"] = values?.Extra?.GetValueOrDefault(extra.Key) ?? string.Empty
            });
            checkoutData["emailMode"] = layout.Email.ToString().ToLowerInvariant();
            checkoutData["phoneMode"] = layout.Phone.ToString().ToLowerInvariant();
            checkoutData["notesMode"] = layout.Notes.ToString().ToLowerInvariant();
            checkoutData["credits"] = Rows(plan.Lines, line => new Dictionary<string, object?>
            {
                ["name"] = "credit-" + line.Id,
                ["label"] = line.Label,
                ["needsCode"] = line.NeedsCode,
                ["value"] = line.Input,
                ["help"] = line.Help,
                ["problem"] = line.Problem,
                ["used"] = line.Amount > 0 ? _shop.FormatMoney(line.Amount) : string.Empty
            });
            checkoutData["due"] = _shop.FormatMoney(due);
            checkoutData["coversAll"] = plan.CoversAll;
            checkoutData["sections"] = sections;
            checkoutData["problem"] = problemText;
            checkoutData["errorField"] = errorField;
            checkoutData["needsShipping"] = view.NeedsShipping;
            checkoutData["placeUrl"] = "/shop/checkout";
            checkoutData["blocked"] = blocked;
            checkoutData["fields"] = new[] { "name", "email", "phone", "address", "city", "region", "postalCode", "notes", "shippingMethodId", "gatewayId" }
                .Where(key => layout.ModeOf(key) != FieldMode.Hidden).Concat(layout.Fields.Select(extra => CheckoutLayout.InputPrefix + extra.Key)).ToArray();
            checkoutData["shippingMethods"] = Rows(methods, method => new Dictionary<string, object?>
            {
                ["id"] = method.Id,
                ["name"] = method.Name,
                ["cost"] = _shop.FormatMoney(Pricing.ShippingCost(method, view.Lines, totals.Subtotal - totals.Discount)),
                ["selected"] = method == chosenMethod
            });
            checkoutData["gateways"] = Rows(usable, choice => new Dictionary<string, object?>
            {
                ["id"] = choice.Gateway.Id,
                ["name"] = choice.Gateway.Name,
                ["description"] = choice.Gateway.Description,
                ["fee"] = choice.Offer.Fee > 0 ? _shop.FormatMoney(choice.Offer.Fee) : string.Empty,
                ["note"] = choice.Offer.Note,
                ["selected"] = choice == chosenGateway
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
                Value("notes", 1000), FormInt(form, "shippingMethodId"), Value("gatewayId", 60),
                _shop.Layout().Fields.ToDictionary(extra => extra.Key, extra => Value(CheckoutLayout.InputPrefix + extra.Key, extra.MaxLength + 1)),
                _shop.CreditSources().ToDictionary(source => source.Id, source => Value("credit-" + source.Id, 100)));
            if (form["applyCredit"] == "1")
            {
                await CheckoutPageAsync(http, checkout, null);
                return;
            }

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

            if (order.GatewayId == ShopService.CreditGateway)
            {
                await _shop.ApplyPaymentAsync(order.Number, ShopService.CreditGateway, PaymentResult.Paid(string.Empty));
                http.Response.Redirect($"/shop/order/{Uri.EscapeDataString(order.Number)}?key={order.AccessKey}");
                return;
            }

            var gateway = _shop.Gateways().First(item => item.Id == order.GatewayId);
            var site = BaseUrl(http);
            var request = new PaymentRequest(
                order.Number, order.Due(), order.Currency, order.CustomerName, order.Email,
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
                var result = await payment.CompleteAsync(new PaymentCallback(order.Number, order.Due(), order.Currency, false, values), http.RequestAborted);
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

            var result = await payment.CompleteAsync(new PaymentCallback(order.Number, order.Due(), order.Currency, true, values), http.RequestAborted);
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

            var (title, body, data) = await OrderViewAsync(http, order);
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

        private async Task<string> OrderSectionsAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items, bool onTop)
        {
            var html = new StringBuilder();
            foreach (var section in _shop.OrderSections().Where(section => section.OnTop == onTop))
                html.Append(await PieceAsync("an order section", () => section.PageHtmlAsync(http, order, items)));
            return html.ToString();
        }

        private async Task<(string Title, string Body, Dictionary<string, object?> Data)> OrderViewAsync(HttpContext http, ShopOrder order)
        {
            var items = await _shop.OrderItemsAsync(order.Id);
            var gateway = _shop.GatewayOf(order);
            var next = ShopService.NextKey(order, gateway) is { } nextKey ? T[nextKey] : string.Empty;
            var top = await OrderSectionsAsync(http, order, items, true);
            var sections = await OrderSectionsAsync(http, order, items, false);
            var title = T.Get("digishop.order.title", new { number = order.Number });
            var body = new StringBuilder();
            body.Append($"<header class=\"shop-head\"><h1>{E(title)}</h1><p class=\"shop-head-count\">{E(T.Get("digishop.order.placedOn", new { date = T.Date(order.CreatedAt, "g") }))}</p></header>");
            body.Append($"<p class=\"shop-status shop-status-{order.Status.ToString().ToLowerInvariant()}\" role=\"status\">{E(_shop.StatusText(order))}</p>");

            var progress = Progress(order.Status);
            if (gateway?.PaidOnDelivery == true && order.PaidAt == null)
                progress = progress.Select(step => step.Key == "digishop.progress.Paid" ? step with { Key = "digishop.progress.Confirmed" } : step).ToList();
            if (order.Status is not (OrderStatus.Cancelled or OrderStatus.Refunded))
            {
                body.Append($"<ol class=\"shop-progress\" aria-label=\"{E(T["digishop.order.progress"])}\">");
                foreach (var (key, done, current) in progress)
                    body.Append($"<li class=\"{(done ? "is-done" : "")}{(current ? " is-current" : "")}\"{(current ? " aria-current=\"step\"" : "")}>{E(T[key])}</li>");
                body.Append("</ol>");
            }

            if (next.Length > 0)
                body.Append($"<p class=\"shop-next\">{E(next)}</p>");
            if (!string.IsNullOrEmpty(order.PaymentMessage))
                body.Append($"<p class=\"shop-help\" dir=\"auto\">{E(order.PaymentMessage)}</p>");
            body.Append(top);

            body.Append("<div class=\"shop-cart-layout\"><section class=\"shop-order-items\">");
            body.Append($"<h2>{E(T["digishop.order.items"])}</h2><ul class=\"shop-mini-lines\">");
            foreach (var item in items)
                body.Append($"<li><span class=\"shop-mini-name\" dir=\"auto\">{E(item.Name)} <small>× {E(T.Number(item.Quantity))}</small></span><strong>{E(_shop.FormatMoney(item.LineTotal))}</strong></li>");
            body.Append("</ul>");
            if (order.Address.Length > 0)
                body.Append($"<h2>{E(T["digishop.checkout.address"])}</h2><address dir=\"auto\">{E(order.CustomerName)}<br />{E(order.Address)}<br />{E(order.City)} {E(order.Region)} {E(order.PostalCode)}</address>");
            var extras = await _shop.OrderFieldRowsAsync(order.Number);
            if (extras.Count > 0)
            {
                body.Append($"<h2>{E(T["digishop.order.details"])}</h2><dl class=\"shop-order-fields\">");
                foreach (var extra in extras)
                    body.Append($"<dt dir=\"auto\">{E(extra.Label)}</dt><dd dir=\"auto\">{E(extra.Value)}</dd>");
                body.Append("</dl>");
            }
            body.Append(sections);
            body.Append("</section><aside class=\"shop-summary\">");
            var credits = order.Credit > 0 ? (await _shop.OrderCreditsAsync(order.Number)).Select(credit => (credit.Label, credit.Amount)).ToList() : new List<(string Label, decimal Amount)>();
            var totals = new Totals(order.Subtotal, order.Discount, order.Shipping, order.Tax, order.Total, null) { Fee = order.Fee };
            body.Append(TotalsTable(totals, credits: credits, restLabel: "digishop.totals.rest"));
            body.Append($"<a class=\"shop-button shop-button-block shop-button-quiet\" href=\"/shop\">{E(T["digishop.shop.back"])}</a></aside></div>");

            var orderData = TotalsData(totals);
            orderData["topSections"] = top;
            orderData["sections"] = sections;
            orderData["credits"] = Rows(credits, credit => new Dictionary<string, object?> { ["label"] = credit.Label, ["amount"] = _shop.FormatMoney(credit.Amount) });
            orderData["due"] = _shop.FormatMoney(order.Due());
            orderData["number"] = order.Number;
            orderData["status"] = order.Status.ToString();
            orderData["statusText"] = _shop.StatusText(order);
            orderData["nextText"] = next;
            orderData["failed"] = order.Status == OrderStatus.Failed;
            orderData["paymentMessage"] = order.PaymentMessage;
            orderData["customer"] = order.CustomerName;
            orderData["email"] = order.Email;
            orderData["address"] = order.Address;
            orderData["city"] = order.City;
            orderData["placed"] = T.Date(order.CreatedAt, "g");
            orderData["fields"] = Rows(extras, extra => new Dictionary<string, object?> { ["key"] = extra.Key, ["label"] = extra.Label, ["value"] = extra.Value });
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
