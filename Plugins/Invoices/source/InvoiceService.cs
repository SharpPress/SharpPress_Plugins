using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace Invoices
{
    public class InvoiceSettings
    {
        [Display(Name = "invoices.settings.seller", Description = "invoices.settings.sellerHelp")]
        [StringLength(200)]
        public string SellerName { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.address")]
        [StringLength(500)]
        public string SellerAddress { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.phone")]
        [StringLength(100)]
        public string SellerPhone { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.taxId", Description = "invoices.settings.taxIdHelp")]
        [StringLength(100)]
        public string TaxId { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.logo", Description = "invoices.settings.logoHelp")]
        [StringLength(500)]
        public string LogoUrl { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.prefix", Description = "invoices.settings.prefixHelp")]
        [StringLength(20)]
        public string Prefix { get; set; } = string.Empty;

        [Display(Name = "invoices.settings.first", Description = "invoices.settings.firstHelp")]
        [Range(1, 1000000000)]
        public int FirstNumber { get; set; } = 1;

        [Display(Name = "invoices.settings.footer", Description = "invoices.settings.footerHelp")]
        [StringLength(1000)]
        public string Footer { get; set; } = string.Empty;
    }

    public class ShopInvoice : FeatherData
    {
        public int Sequence { get; set; }
        [StringLength(60)] public string Number { get; set; } = string.Empty;
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed class InvoiceService : IOrderSection, IAdminOrderSection
    {
        public const string Url = "/shop/invoice";

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<InvoiceSettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public InvoiceService(IPluginDatabase db, ITranslator translations, Func<InvoiceSettings> settings, Func<IShop?> shop, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _shop = shop;
            _clock = clock;
        }

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static bool CanInvoice(OrderStatus status) => Pricing.CountsAsSold(status) || status == OrderStatus.Refunded;

        public Task<ShopInvoice?> FindAsync(string orderNumber) => _db.FindAsync<ShopInvoice>(invoice => invoice.OrderNumber == orderNumber);

        public async Task<ShopInvoice?> IssueAsync(ShopOrder order)
        {
            await _gate.WaitAsync();
            try
            {
                if (await FindAsync(order.Number) is { } existing)
                    return existing;
                if (!Pricing.CountsAsSold(order.Status))
                    return null;

                var settings = _settings();
                var last = (await _db.GetAllAsync<ShopInvoice>()).Select(invoice => invoice.Sequence).DefaultIfEmpty(0).Max();
                var sequence = Math.Max(last + 1, settings.FirstNumber);
                var issued = new ShopInvoice { Sequence = sequence, Number = settings.Prefix.Trim() + sequence.ToString(CultureInfo.InvariantCulture), OrderNumber = order.Number, IssuedAt = _clock() };
                await _db.SaveAsync(issued);
                return issued;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (Pricing.CountsAsSold(status) && _shop() is { } shop && await shop.FindOrderAsync(orderNumber) is { } order)
                await IssueAsync(order);
        }

        public Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
            => Task.FromResult(CanInvoice(order.Status)
                ? $"<p><a class=\"shop-button shop-button-quiet\" href=\"{E($"{Url}/{Uri.EscapeDataString(order.Number)}?key={order.AccessKey}")}\" target=\"_blank\" rel=\"noopener\" hx-boost=\"false\">{E(_t["invoices.order.link"])}</a></p>"
                : string.Empty);

        public Task<string> HtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var link = $"{http.Request.PathBase}{Url}/{Uri.EscapeDataString(order.Number)}";
            var html = new StringBuilder("<p class=\"form-actions\">");
            if (CanInvoice(order.Status))
                html.Append($"<a class=\"btn\" href=\"{E(link)}\" target=\"_blank\" rel=\"noopener\" hx-boost=\"false\">{E(_t["invoices.order.link"])}</a> ");
            html.Append($"<a class=\"btn\" href=\"{E(link)}/slip\" target=\"_blank\" rel=\"noopener\" hx-boost=\"false\">{E(_t["invoices.slip.link"])}</a></p>");
            return Task.FromResult(html.ToString());
        }

        private const string Style = """
            *{box-sizing:border-box}
            body{margin:0;padding:24px;color:#1c1c1c;background:#f1f1f1;font:15px/1.6 Vazirmatn,Tahoma,"Segoe UI",Arial,sans-serif}
            .sheet{max-width:820px;margin:0 auto;padding:36px;background:#fff}
            .bar{max-width:820px;margin:0 auto 16px;display:flex;justify-content:flex-end}
            button{padding:10px 22px;color:#fff;background:#2f5f98;border:0;border-radius:6px;font:inherit;font-weight:600;cursor:pointer}
            header{display:flex;justify-content:space-between;gap:24px;align-items:flex-start;padding-bottom:20px;border-bottom:2px solid #1c1c1c}
            header img{display:block;max-width:180px;max-height:72px;margin-bottom:8px}
            h1{margin:0 0 6px;font-size:26px;line-height:1.3}
            h2{margin:0 0 4px;font-size:14px;color:#555}
            p{margin:0}
            .end{text-align:end}
            .parties{display:grid;grid-template-columns:1fr 1fr;gap:24px;padding:20px 0}
            table{width:100%;border-collapse:collapse}
            th,td{padding:9px 6px;text-align:start;vertical-align:top;border-bottom:1px solid #ddd}
            thead th{border-bottom:1px solid #1c1c1c;font-size:13px}
            td.num,th.num{text-align:end;white-space:nowrap}
            tr{break-inside:avoid}
            .totals{width:min(100%,340px);margin-inline-start:auto;margin-top:12px}
            .totals tr:last-child th,.totals tr:last-child td{border-bottom:0}
            .strong th,.strong td{font-weight:700;font-size:17px}
            .stamp{display:inline-block;margin-top:8px;padding:2px 12px;border:2px solid #b3261e;color:#b3261e;font-weight:700}
            .box{display:inline-block;width:18px;height:18px;border:1.5px solid #1c1c1c}
            footer{margin-top:28px;padding-top:14px;border-top:1px solid #ddd;color:#555;white-space:pre-line}
            @media(max-width:600px){body{padding:8px}.sheet{padding:18px}header,.parties{display:grid;grid-template-columns:1fr}.end{text-align:start}}
            @media print{body{padding:0;background:#fff}.bar{display:none}.sheet{max-width:none;padding:0}@page{margin:14mm}}
            """;

        private string Page(string title, string inner)
            => $"""
                <!doctype html>
                <html lang="{E(_t.Culture.Name)}" dir="{(_t.IsRightToLeft ? "rtl" : "ltr")}">
                <head><meta charset="utf-8" /><meta name="viewport" content="width=device-width, initial-scale=1" /><meta name="robots" content="noindex,nofollow" /><title>{E(title)}</title><style>{Style}</style></head>
                <body><div class="bar"><button type="button" onclick="window.print()">{E(_t["invoices.print"])}</button></div><main class="sheet">{inner}</main></body>
                </html>
                """;

        private string Seller(InvoiceSettings settings)
        {
            var html = new StringBuilder("<div>");
            var logo = Storefront.SafeUrl(settings.LogoUrl.Trim());
            if (logo.Length > 0)
                html.Append($"<img src=\"{E(logo)}\" alt=\"\" />");
            if (settings.SellerName.Length > 0)
                html.Append($"<p dir=\"auto\"><strong>{E(settings.SellerName)}</strong></p>");
            if (settings.SellerAddress.Length > 0)
                html.Append($"<p><bdi>{E(settings.SellerAddress)}</bdi></p>");
            if (settings.SellerPhone.Length > 0)
                html.Append($"<p><bdi dir=\"ltr\">{E(settings.SellerPhone)}</bdi></p>");
            if (settings.TaxId.Length > 0)
                html.Append($"<p>{E(_t["invoices.taxId"])}: <bdi dir=\"ltr\">{E(settings.TaxId)}</bdi></p>");
            return html.Append("</div>").ToString();
        }

        private string Buyer(ShopOrder order, string title, bool email)
        {
            var html = new StringBuilder($"<div><h2>{E(title)}</h2><p><bdi>{E(order.CustomerName)}</bdi></p>");
            if (order.Address.Length > 0)
                html.Append($"<p><bdi>{E(order.Address)}</bdi></p><p><bdi>{E(string.Join(" ", new[] { order.City, order.Region, order.PostalCode }.Where(part => part.Length > 0)))}</bdi></p>");
            if (order.Phone.Length > 0)
                html.Append($"<p><bdi dir=\"ltr\">{E(order.Phone)}</bdi></p>");
            if (email && order.Email.Length > 0)
                html.Append($"<p><bdi dir=\"ltr\">{E(order.Email)}</bdi></p>");
            return html.Append("</div>").ToString();
        }

        public async Task<string?> InvoiceAsync(ShopOrder order, IShop shop)
        {
            if (!CanInvoice(order.Status) || await IssueAsync(order) is not { } invoice)
                return null;

            var settings = _settings();
            string Money(decimal amount) => DigiShop.Money.Format(amount, order.Currency, _t.Culture);
            var html = new StringBuilder($"<header>{Seller(settings)}<div class=\"end\"><h1>{E(_t["invoices.title"])}</h1>");
            html.Append($"<p>{E(_t["invoices.number"])}: <bdi dir=\"ltr\">{E(invoice.Number)}</bdi></p><p>{E(_t["invoices.date"])}: {E(_t.Date(invoice.IssuedAt, "d"))}</p><p>{E(_t["invoices.orderNumber"])}: <bdi dir=\"ltr\">{E(order.Number)}</bdi></p>");
            if (order.Status == OrderStatus.Refunded)
                html.Append($"<p class=\"stamp\">{E(_t["invoices.refunded"])}</p>");
            html.Append($"</div></header><section class=\"parties\">{Buyer(order, _t["invoices.buyer"], true)}</section>");

            html.Append($"<table><thead><tr><th>{E(_t["invoices.item"])}</th><th class=\"num\">{E(_t["invoices.quantity"])}</th><th class=\"num\">{E(_t["invoices.price"])}</th><th class=\"num\">{E(_t["invoices.lineTotal"])}</th></tr></thead><tbody>");
            foreach (var item in await shop.OrderItemsAsync(order.Id))
                html.Append($"<tr><td><bdi>{E(item.Name)}</bdi>{(item.Sku.Length > 0 ? $"<br /><small><bdi dir=\"ltr\">{E(item.Sku)}</bdi></small>" : "")}</td><td class=\"num\">{E(_t.Number(item.Quantity))}</td><td class=\"num\">{E(Money(item.UnitPrice))}</td><td class=\"num\">{E(Money(item.LineTotal))}</td></tr>");
            html.Append("</tbody></table><table class=\"totals\">");

            void Row(string label, string amount, bool strong = false) => html.Append($"<tr{(strong ? " class=\"strong\"" : "")}><th scope=\"row\"><bdi>{E(label)}</bdi></th><td class=\"num\">{E(amount)}</td></tr>");
            Row(_t["invoices.subtotal"], Money(order.Subtotal));
            if (order.Discount > 0)
                Row(_t["invoices.discount"], "−" + Money(order.Discount));
            if (order.Shipping > 0)
                Row(_t["invoices.shipping"], Money(order.Shipping));
            if (order.Tax > 0)
                Row(_t["invoices.tax"], Money(order.Tax));
            if (order.Fee > 0)
                Row(_t["invoices.fee"], Money(order.Fee));
            Row(_t["invoices.total"], Money(order.Total), true);
            if (order.Credit > 0)
            {
                foreach (var credit in await shop.OrderCreditsAsync(order.Number))
                    Row(credit.Label, "−" + Money(credit.Amount));
                Row(_t["invoices.paid"], Money(order.Due()));
            }
            html.Append("</table>");
            if (settings.Footer.Length > 0)
                html.Append($"<footer dir=\"auto\">{E(settings.Footer)}</footer>");
            return Page($"{_t["invoices.title"]} {invoice.Number}", html.ToString());
        }

        public async Task<string> SlipAsync(ShopOrder order, IShop shop)
        {
            var shipped = (await shop.ProductsAsync()).Where(product => !product.RequiresShipping).Select(product => product.Id).ToHashSet();
            var items = (await shop.OrderItemsAsync(order.Id)).Where(item => !shipped.Contains(item.ProductId)).ToList();
            var html = new StringBuilder($"<header>{Seller(_settings())}<div class=\"end\"><h1>{E(_t["invoices.slip.title"])}</h1><p>{E(_t["invoices.orderNumber"])}: <bdi dir=\"ltr\">{E(order.Number)}</bdi></p><p>{E(_t["invoices.date"])}: {E(_t.Date(order.CreatedAt, "d"))}</p>");
            if (order.ShippingMethod.Length > 0)
                html.Append($"<p>{E(_t["invoices.shipping"])}: <bdi>{E(order.ShippingMethod)}</bdi></p>");
            html.Append($"</div></header><section class=\"parties\">{Buyer(order, _t["invoices.slip.to"], false)}");
            if (order.Notes.Length > 0)
                html.Append($"<div><h2>{E(_t["invoices.slip.notes"])}</h2><p dir=\"auto\">{E(order.Notes)}</p></div>");
            html.Append("</section>");
            if (items.Count == 0)
                return Page(_t["invoices.slip.title"], html.Append($"<p>{E(_t["invoices.slip.nothing"])}</p>").ToString());
            html.Append($"<table><thead><tr><th></th><th>{E(_t["invoices.item"])}</th><th>{E(_t["invoices.sku"])}</th><th class=\"num\">{E(_t["invoices.quantity"])}</th></tr></thead><tbody>");
            foreach (var item in items)
                html.Append($"<tr><td><span class=\"box\"></span></td><td><bdi>{E(item.Name)}</bdi></td><td><bdi dir=\"ltr\">{E(item.Sku)}</bdi></td><td class=\"num\"><strong>{E(_t.Number(item.Quantity))}</strong></td></tr>");
            return Page($"{_t["invoices.slip.title"]} {order.Number}", html.Append("</tbody></table>").ToString());
        }
    }
}
