using System.Text;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        private static string SignedInName(HttpContext http)
            => http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;

        private static string PathBaseOf(HttpContext http) => http.Request.PathBase.Value ?? string.Empty;

        private static string Local(HttpContext http, string path) => PathBaseOf(http) + path;

        private Accounts Store() => new(_context.Database);

        private void MapAccount()
        {
            _context.MapGet("/shop/account", AccountAsync);
            _context.MapGet("/shop/account/order/{number}", AccountOrderAsync);
            _context.MapGet("/shop/account/addresses", AddressesAsync);
            _context.MapPost("/shop/account/addresses", SaveAddressAsync);
            _context.MapPost("/shop/account/addresses/{id}/delete", DeleteAddressAsync);
            _context.MapPost("/shop/account/addresses/{id}/default", DefaultAddressAsync);
            _context.MapPost("/shop/order/{number}/claim", ClaimAsync);
        }

        private static void SignInRedirect(HttpContext http) => http.Response.Redirect(LoginUrl(PathBaseOf(http)));

        private string OrderLinkUrl(HttpContext http, ShopOrder order) => Local(http, "/shop/account/order/" + Uri.EscapeDataString(order.Number));

        private async Task RenderAccountAsync(HttpContext http, string[] templates, string tab, string title, string inner, Dictionary<string, object?> data, IReadOnlyList<PageLink> crumbs, int status = 200)
        {
            var body = new StringBuilder();
            body.Append(Toolbar(http, string.Empty));
            body.Append(Crumbs(crumbs));
            body.Append(Notice(http));
            body.Append($"<nav class=\"shop-tabs\" aria-label=\"{E(T["digishop.account.title"])}\"><a href=\"{E(Local(http, "/shop/account"))}\"{(tab == "orders" ? " aria-current=\"page\"" : "")}>{E(T["digishop.account.orders"])}</a><a href=\"{E(Local(http, "/shop/account/addresses"))}\"{(tab == "addresses" ? " aria-current=\"page\"" : "")}>{E(T["digishop.account.addresses"])}</a></nav>");
            body.Append(inner);
            data["accountUrl"] = Local(http, "/shop/account");
            data["addressesUrl"] = Local(http, "/shop/account/addresses");
            await Render(http, templates, title, body.ToString(), data, status, robots: "noindex,nofollow", crumbs: crumbs);
        }

        private IReadOnlyList<PageLink> AccountCrumbs(HttpContext http, params PageLink[] trail)
            => new[] { new PageLink(T["digishop.shop.title"], "/shop"), new PageLink(T["digishop.account.title"], Local(http, "/shop/account")) }.Concat(trail).ToList();

        private async Task AccountAsync(HttpContext http)
        {
            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var orders = await Store().OrdersAsync(username);
            var body = new StringBuilder($"<header class=\"shop-head\"><h1>{E(T["digishop.account.orders"])}</h1></header>");
            if (orders.Count == 0)
                body.Append($"<p class=\"shop-help\">{E(T["digishop.account.noOrders"])}</p><p><a class=\"shop-button\" href=\"{E(Local(http, "/shop/all"))}\">{E(T["digishop.shop.back"])}</a></p>");
            else
            {
                body.Append("<ul class=\"shop-account-list\">");
                foreach (var order in orders)
                    body.Append($"<li class=\"shop-account-row\"><div><a href=\"{E(OrderLinkUrl(http, order))}\">{E(T.Get("digishop.account.order", new { number = order.Number }))}</a><p class=\"shop-help\">{E(T["digishop.account.date"])}: {E(T.Date(order.CreatedAt, "g"))}</p></div><span class=\"shop-status shop-status-{order.Status.ToString().ToLowerInvariant()}\">{E(T["digishop.status." + order.Status])}</span><strong>{E(_shop.FormatMoney(order.Total))}</strong></li>");
                body.Append("</ul>");
            }

            var data = new Dictionary<string, object?>
            {
                ["orders"] = Rows(orders, order => new Dictionary<string, object?>
                {
                    ["number"] = order.Number,
                    ["date"] = T.Date(order.CreatedAt, "g"),
                    ["status"] = order.Status.ToString(),
                    ["statusLabel"] = T["digishop.status." + order.Status],
                    ["total"] = _shop.FormatMoney(order.Total),
                    ["url"] = OrderLinkUrl(http, order)
                })
            };
            await RenderAccountAsync(http, new[] { "account", "list" }, "orders", T["digishop.account.orders"], body.ToString(), data, AccountCrumbs(http));
        }

        private async Task AccountOrderAsync(HttpContext http, string number)
        {
            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var order = await Store().OrderAsync(username, number);
            if (order == null)
            {
                await NotFound(http, "digishop.order.notFound");
                return;
            }

            var (title, body, data) = await OrderViewAsync(order);
            await RenderAccountAsync(http, new[] { "account-order", "account", "list" }, "orders", title, body, data, AccountCrumbs(http, new PageLink(title, string.Empty)));
        }

        private async Task AddressesAsync(HttpContext http)
        {
            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var editId = int.TryParse(http.Request.Query["edit"].ToString(), out var parsed) ? parsed : 0;
            ShopAddress? form = null;
            string? problem = null;
            if (editId > 0)
            {
                form = (await Store().AddressesAsync(username)).FirstOrDefault(address => address.Id == editId);
                problem = form == null ? "digishop.account.notFound" : null;
            }

            await RenderAddressesAsync(http, form, problem, problem == null ? 200 : StatusCodes.Status404NotFound);
        }

        private async Task RenderAddressesAsync(HttpContext http, ShopAddress? form, string? problem, int status)
        {
            var addresses = await Store().AddressesAsync(SignedInName(http));
            var editing = form is { Id: > 0 };
            var listUrl = Local(http, "/shop/account/addresses");
            var body = new StringBuilder($"<header class=\"shop-head\"><h1>{E(T["digishop.account.addresses"])}</h1></header>");

            if (addresses.Count == 0)
                body.Append($"<p class=\"shop-help\">{E(T["digishop.account.noAddresses"])}</p>");
            else
            {
                body.Append("<ul class=\"shop-address-list\">");
                foreach (var address in addresses)
                {
                    var name = address.Label.Length > 0 ? address.Label : address.CustomerName;
                    body.Append($"<li class=\"shop-address-card\"><h2 class=\"shop-address-name\" dir=\"auto\">{E(name)}</h2><p dir=\"auto\">{string.Join("<br />", AddressLines(address).Select(E))}</p>");
                    if (address.IsDefault)
                        body.Append($"<p><span class=\"shop-badge\">{E(T["digishop.account.default"])}</span></p>");
                    body.Append($"<div class=\"shop-address-actions\"><a href=\"{E(listUrl)}?edit={address.Id}\">{E(T["digishop.account.editAddress"])}</a>");
                    if (!address.IsDefault)
                        body.Append($"<form method=\"post\" action=\"{E(listUrl)}/{address.Id}/default\">{Field(http)}<button type=\"submit\" class=\"shop-button shop-button-quiet\">{E(T["digishop.account.makeDefault"])}</button></form>");
                    body.Append($"<form method=\"post\" action=\"{E(listUrl)}/{address.Id}/delete\">{Field(http)}<button type=\"submit\" class=\"shop-button shop-button-quiet\" data-confirm=\"{E(T["digishop.account.confirmDelete"])}\">{E(T["digishop.account.delete"])}</button></form>");
                    body.Append("</div></li>");
                }

                body.Append("</ul>");
            }

            body.Append($"<h2>{E(T[editing ? "digishop.account.editAddress" : "digishop.account.addAddress"])}</h2>");
            if (problem != null)
                body.Append($"<p class=\"shop-notice shop-notice-error\" role=\"alert\">{E(T[problem])}</p>");

            body.Append($"<form method=\"post\" action=\"{E(listUrl)}\" class=\"shop-checkout shop-address-form\" novalidate>{Field(http)}<input type=\"hidden\" name=\"id\" value=\"{(editing ? form!.Id : 0)}\" />");
            AccountField(body, "label", "digishop.account.label", form?.Label ?? string.Empty, false);
            AccountField(body, "name", "digishop.checkout.name", form?.CustomerName ?? string.Empty, true, "auto", "name");
            AccountField(body, "phone", "digishop.checkout.phone", form?.Phone ?? string.Empty, false, "ltr", "tel");
            AccountField(body, "address", "digishop.checkout.street", form?.Address ?? string.Empty, true, "auto", "street-address");
            body.Append("<div class=\"shop-field-row\">");
            AccountField(body, "city", "digishop.checkout.city", form?.City ?? string.Empty, true, "auto", "address-level2");
            AccountField(body, "region", "digishop.checkout.region", form?.Region ?? string.Empty, false, "auto", "address-level1");
            AccountField(body, "postalCode", "digishop.checkout.postalCode", form?.PostalCode ?? string.Empty, false, "ltr", "postal-code");
            body.Append("</div>");
            var makeDefault = form?.IsDefault == true || (form == null && addresses.Count == 0);
            body.Append($"<label class=\"shop-check\"><input type=\"checkbox\" name=\"isDefault\" value=\"1\"{(makeDefault ? " checked" : "")} /> {E(T["digishop.account.makeDefault"])}</label>");
            body.Append($"<button type=\"submit\" class=\"shop-button shop-button-block\">{E(T["digishop.account.save"])}</button></form>");

            var data = new Dictionary<string, object?>
            {
                ["addresses"] = Rows(addresses, address => new Dictionary<string, object?>
                {
                    ["id"] = address.Id,
                    ["label"] = address.Label.Length > 0 ? address.Label : address.CustomerName,
                    ["lines"] = AddressLines(address).ToList(),
                    ["isDefault"] = address.IsDefault,
                    ["editUrl"] = listUrl + "?edit=" + address.Id,
                    ["deleteUrl"] = listUrl + "/" + address.Id + "/delete",
                    ["defaultUrl"] = listUrl + "/" + address.Id + "/default"
                }),
                ["form"] = new Dictionary<string, object?>
                {
                    ["id"] = editing ? form!.Id : 0,
                    ["label"] = form?.Label ?? string.Empty,
                    ["name"] = form?.CustomerName ?? string.Empty,
                    ["phone"] = form?.Phone ?? string.Empty,
                    ["address"] = form?.Address ?? string.Empty,
                    ["city"] = form?.City ?? string.Empty,
                    ["region"] = form?.Region ?? string.Empty,
                    ["postalCode"] = form?.PostalCode ?? string.Empty,
                    ["isDefault"] = makeDefault,
                    ["error"] = problem == null ? string.Empty : T[problem]
                }
            };
            await RenderAccountAsync(http, new[] { "account-addresses", "account", "list" }, "addresses", T["digishop.account.addresses"], body.ToString(), data, AccountCrumbs(http, new PageLink(T["digishop.account.addresses"], string.Empty)), status);
        }

        private static IEnumerable<string> AddressLines(ShopAddress address)
            => new[]
            {
                address.CustomerName,
                address.Phone,
                address.Address,
                string.Join(" ", new[] { address.City, address.Region, address.PostalCode }.Where(part => part.Length > 0))
            }.Where(line => line.Length > 0);

        private void AccountField(StringBuilder body, string key, string label, string value, bool required, string dir = "auto", string autocomplete = "")
            => body.Append($"<div class=\"shop-field\"><label for=\"shop-acc-{key}\">{E(T[label])}</label><input id=\"shop-acc-{key}\" name=\"{key}\" type=\"text\" value=\"{E(value)}\" dir=\"{dir}\"{(required ? " required aria-required=\"true\"" : "")}{(autocomplete.Length > 0 ? $" autocomplete=\"{autocomplete}\"" : "")} /></div>");

        private async Task SaveAddressAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
                return;

            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            string Value(string key) => form[key].ToString();
            var input = new ShopAddress
            {
                Id = int.TryParse(Value("id"), out var id) ? id : 0,
                Label = Value("label"),
                CustomerName = Value("name"),
                Phone = Value("phone"),
                Address = Value("address"),
                City = Value("city"),
                Region = Value("region"),
                PostalCode = Value("postalCode"),
                IsDefault = Value("isDefault") == "1"
            };

            var result = await Store().SaveAddressAsync(username, input);
            if (result.Problem != null)
            {
                await RenderAddressesAsync(http, input, result.Problem, StatusCodes.Status422UnprocessableEntity);
                return;
            }

            http.Response.Redirect(Local(http, "/shop/account/addresses?notice=digishop.account.saved"));
        }

        private async Task DeleteAddressAsync(HttpContext http, string id)
        {
            if (!await ValidAsync(http))
                return;

            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var deleted = int.TryParse(id, out var number) && await Store().DeleteAddressAsync(username, number);
            http.Response.Redirect(Local(http, "/shop/account/addresses?notice=" + (deleted ? "digishop.account.deleted" : "digishop.account.notFound")));
        }

        private async Task DefaultAddressAsync(HttpContext http, string id)
        {
            if (!await ValidAsync(http))
                return;

            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var changed = int.TryParse(id, out var number) && await Store().SetDefaultAsync(username, number);
            http.Response.Redirect(Local(http, "/shop/account/addresses?notice=" + (changed ? "digishop.account.saved" : "digishop.account.notFound")));
        }

        private async Task ClaimAsync(HttpContext http, string number)
        {
            if (!await ValidAsync(http))
                return;

            var username = SignedInName(http);
            if (username.Length == 0)
            {
                SignInRedirect(http);
                return;
            }

            var key = (await http.Request.ReadFormAsync())["key"].ToString();
            if (!await Store().ClaimOrderAsync(username, number, key))
            {
                await NotFound(http, "digishop.order.notFound");
                return;
            }

            http.Response.Redirect(Local(http, "/shop/account/order/" + Uri.EscapeDataString(number) + "?notice=digishop.account.claimed"));
        }
    }
}
