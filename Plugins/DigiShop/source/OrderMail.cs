using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using SharpPress.Localization;

namespace DigiShop
{
    public sealed class OrderMail(Func<string, string, string, Task> send, ITranslator t, ShopSettings settings, Func<string> shopName, Func<string> siteUrl, Action<string>? log = null)
    {
        public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);

        public static IReadOnlyList<OrderStatus> ConfiguredStatuses(string? value)
            => (value ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => Enum.TryParse<OrderStatus>(part, true, out var status) ? (OrderStatus?)status : null)
                .Where(status => status != null)
                .Select(status => status!.Value)
                .Distinct()
                .ToList();

        private const string Open = "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#222222;max-width:600px;margin:0 auto;\">";

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        private string Links(ShopOrder order, bool owner)
        {
            var site = siteUrl().TrimEnd('/');
            if (owner)
                return $"<p><a href=\"{E(site + "/admin/shop/orders?number=" + Uri.EscapeDataString(order.Number))}\">{E(t["digishop.mail.viewOrder"])}</a></p>";
            var html = $"<p><a href=\"{E(site + "/shop/order/" + Uri.EscapeDataString(order.Number) + "?key=" + Uri.EscapeDataString(order.AccessKey))}\">{E(t["digishop.mail.viewOrder"])}</a></p>";
            return order.Username.Length > 0 ? html + $"<p><a href=\"{E(site + "/shop/account")}\">{E(t["digishop.mail.viewAccount"])}</a></p>" : html;
        }

        private string Close() => $"<p style=\"color:#777777;font-size:12px;\">{E(shopName())}</p></div>";

        public string Wrap(ShopOrder order, string html, bool owner)
            => (t.IsRightToLeft ? Open.Replace("<div ", "<div dir=\"rtl\" ") : Open)
               + (owner ? string.Empty : $"<p>{E(t.Get("digishop.mail.hello", new { name = order.CustomerName }))}</p>")
               + html + Links(order, owner) + Close();

        public async Task CustomerAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items, OrderStatus status, string extra = "", string statusText = "")
        {
            var to = order.Email.Trim();
            if (!settings.EmailCustomers || to.Length == 0 || !ConfiguredStatuses(settings.EmailOnStatuses).Contains(status))
                return;

            var subject = t.Get("digishop.mail.subject." + status, new { number = order.Number, shop = shopName() });
            await SendAsync(to, subject, Body(order, items, status, false, extra, statusText), order.Number);
        }

        public async Task OwnerAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var to = settings.OwnerEmail.Trim();
            if (!settings.EmailOwner || to.Length == 0)
                return;

            var subject = t.Get("digishop.mail.subject.owner", new { number = order.Number, shop = shopName() });
            await SendAsync(to, subject, Body(order, items, order.Status, true), order.Number);
        }

        public async Task<bool> SendAsync(string to, string subject, string body, string number)
        {
            try
            {
                await send(to, subject, body).WaitAsync(SendTimeout);
                return true;
            }
            catch (Exception ex)
            {
                log?.Invoke(t.Get("digishop.mail.failed", new { number, reason = ex.Message }));
                return false;
            }
        }

        public string Body(ShopOrder order, IReadOnlyList<ShopOrderItem> items, OrderStatus status, bool owner, string extra = "", string statusText = "")
        {
            var currency = order.Currency;
            string Money(decimal amount) => DigiShop.Money.Format(amount, currency, t.Culture);
            var html = new StringBuilder(Open);

            if (owner)
                html.Append($"<p>{E(t.Get("digishop.mail.ownerIntro", new { number = order.Number }))}</p>");
            else
                html.Append($"<p>{E(t.Get("digishop.mail.hello", new { name = order.CustomerName }))}</p><p>{E(t.Get("digishop.mail.status", new { number = order.Number, status = statusText.Length > 0 ? statusText : t["digishop.status." + status] }))}</p>{extra}");

            html.Append($"<h2 style=\"font-size:18px;\">{E(t["digishop.mail.items"])}</h2>");
            html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"6\" cellspacing=\"0\" style=\"border-collapse:collapse;\">");
            foreach (var item in items)
                html.Append($"<tr><td style=\"border-bottom:1px solid #dddddd;\">{E(item.Name)} × {E(item.Quantity.ToString(CultureInfo.InvariantCulture))}</td><td style=\"border-bottom:1px solid #dddddd;text-align:right;\">{E(Money(item.LineTotal))}</td></tr>");
            Row(html, t["digishop.totals.subtotal"], Money(order.Subtotal), false);
            if (order.Discount > 0)
                Row(html, t["digishop.totals.discount"], "−" + Money(order.Discount), false);
            Row(html, t["digishop.totals.shipping"], Money(order.Shipping), false);
            if (order.Tax > 0)
                Row(html, t["digishop.totals.tax"], Money(order.Tax), false);
            if (order.Fee > 0)
                Row(html, t["digishop.totals.fee"], Money(order.Fee), false);
            Row(html, t["digishop.totals.total"], Money(order.Total), true);
            if (order.Credit > 0)
            {
                Row(html, t["digishop.totals.credit"], "−" + Money(order.Credit), false);
                Row(html, t["digishop.totals.rest"], Money(order.Due()), true);
            }
            html.Append("</table>");

            if (order.Address.Length > 0)
                html.Append($"<h2 style=\"font-size:18px;\">{E(t["digishop.mail.shipTo"])}</h2><p>{E(order.CustomerName)}<br />{E(order.Address)}<br />{E(string.Join(" ", new[] { order.City, order.Region, order.PostalCode }.Where(part => part.Length > 0)))}</p>");

            return html.Append(Links(order, owner)).Append(Close()).ToString();
        }

        private static void Row(StringBuilder html, string label, string value, bool strong)
        {
            var weight = strong ? "font-weight:bold;" : string.Empty;
            html.Append($"<tr><td style=\"{weight}\">{HtmlEncoder.Default.Encode(label)}</td><td style=\"{weight}text-align:right;\">{HtmlEncoder.Default.Encode(value)}</td></tr>");
        }
    }
}
