using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace OrderTracking
{
    public class TrackingSettings
    {
        [Display(Name = "ordertracking.settings.carriers", Description = "ordertracking.settings.carriersHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(5000)]
        public string Carriers { get; set; } = string.Empty;
    }

    public class OrderShipment : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(80)] public string Carrier { get; set; } = string.Empty;
        [StringLength(80)] public string Code { get; set; } = string.Empty;
        [StringLength(500)] public string Link { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed record Carrier(string Name, string Url);

    public sealed class TrackingService : IOrderSection, IOrderMailSection, IAdminOrderSection
    {
        public const string Url = "/admin/shop/tracking";
        public const int MaxShipments = 20;
        public static readonly string[] Results = { "added", "sent", "removed", "noCode", "noCarrier", "tooMany", "missing", "notShipped" };

        public static readonly (string Key, string Url)[] BuiltIn =
        {
            ("post", "https://tracking.post.ir/?id={code}"),
            ("tipax", "https://tipaxco.com/tracking"),
            ("mahex", "https://mahex.com/tracking"),
            ("dhl", "https://www.dhl.com/en/express/tracking.html?brand=DHL&AWB={code}"),
            ("ups", "https://wwwapps.ups.com/WebTracking/track?track=yes&trackNums={code}"),
            ("fedex", "https://www.fedex.com/apps/fedextrack/?tracknumbers={code}"),
            ("usps", "https://tools.usps.com/go/TrackConfirmAction?tLabels={code}")
        };

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<TrackingSettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<HttpContext, string> _antiforgery;
        private readonly Func<DateTime> _clock;

        public TrackingService(IPluginDatabase db, ITranslator translations, Func<TrackingSettings> settings, Func<IShop?> shop, Func<HttpContext, string> antiforgery, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _shop = shop;
            _antiforgery = antiforgery;
            _clock = clock;
        }

        public bool OnTop => true;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static IReadOnlyList<Carrier> Parse(string? text)
        {
            var carriers = new List<Carrier>();
            foreach (var line in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = line.Split('|', 2, StringSplitOptions.TrimEntries);
                if (parts[0].Length is 0 or > 80 || carriers.Any(carrier => carrier.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase)))
                    continue;
                carriers.Add(new Carrier(parts[0], parts.Length > 1 ? parts[1] : string.Empty));
            }

            return carriers;
        }

        public IReadOnlyList<Carrier> Carriers()
        {
            var own = Parse(_settings().Carriers);
            return own.Count > 0 ? own : BuiltIn.Select(carrier => new Carrier(_t["ordertracking.carrier." + carrier.Key], carrier.Url)).ToList();
        }

        public static string LinkFor(string template, string code)
        {
            var link = template.Trim().Replace("{code}", Uri.EscapeDataString(code), StringComparison.OrdinalIgnoreCase);
            return link.Length <= 500 && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? link : string.Empty;
        }

        public static string CleanCode(string? value)
            => string.Concat((value ?? string.Empty).Trim().Where(c => !char.IsControl(c)).Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c));

        public async Task<IReadOnlyList<OrderShipment>> ForOrderAsync(string orderNumber)
            => (await _db.WhereAsync<OrderShipment>(shipment => shipment.OrderNumber == orderNumber)).OrderBy(shipment => shipment.Id).ToList();

        public async Task<string> AddAsync(string orderNumber, string carrierName, string rawCode, bool markShipped, bool email)
        {
            if (_shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return "missing";
            var code = CleanCode(rawCode);
            var name = carrierName.Trim();
            if (code.Length is 0 or > 80)
                return "noCode";
            if (name.Length is 0 or > 80)
                return "noCarrier";
            var earlier = await ForOrderAsync(orderNumber);
            if (earlier.Count >= MaxShipments)
                return "tooMany";

            var carrier = Carriers().FirstOrDefault(carrier => carrier.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? new Carrier(name, string.Empty);
            var shipment = earlier.FirstOrDefault(shipment => shipment.Code == code && shipment.Carrier == carrier.Name);
            if (shipment == null)
            {
                shipment = new OrderShipment { OrderNumber = order.Number, Carrier = carrier.Name, Code = code, Link = LinkFor(carrier.Url, code), AddedAt = _clock() };
                await _db.SaveAsync(shipment);
            }

            var mailed = false;
            if (markShipped && order.Status is OrderStatus.Pending or OrderStatus.Paid or OrderStatus.Processing)
            {
                if (!await shop.SetStatusAsync(order.Number, OrderStatus.Shipped))
                    return "notShipped";
                mailed = shop.MailsCustomerOn(OrderStatus.Shipped);
            }

            if (!email)
                return "added";
            return mailed || await shop.MailCustomerAsync(order.Number, _t.Get("ordertracking.mail.subject", new { number = order.Number }), Html(new[] { shipment }, true)) ? "sent" : "added";
        }

        public async Task<string> RemoveAsync(string orderNumber, int id)
        {
            if (await _db.GetAsync<OrderShipment>(id) is not { } shipment || shipment.OrderNumber != orderNumber)
                return "missing";
            await _db.DeleteAsync<OrderShipment>(id);
            return "removed";
        }

        private string Html(IReadOnlyList<OrderShipment> shipments, bool mail)
        {
            var html = new StringBuilder();
            foreach (var shipment in shipments)
            {
                html.Append($"<p><bdi>{E(shipment.Carrier)}</bdi>: <span{(mail ? " style=\"font-size:18px;font-weight:bold;\"" : " class=\"shop-copy\"")} dir=\"ltr\">{E(shipment.Code)}</span>");
                if (shipment.Link.Length > 0)
                    html.Append($" <a href=\"{E(shipment.Link)}\" target=\"_blank\" rel=\"noopener noreferrer\"{(mail ? "" : " hx-boost=\"false\"")}>{E(_t["ordertracking.order.track"])}</a>");
                html.Append("</p>");
            }

            return html.ToString();
        }

        private static bool IsVisible(OrderStatus status) => !ShopService.IsClosed(status);

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var shipments = await ForOrderAsync(order.Number);
            return shipments.Count == 0 || !IsVisible(order.Status)
                ? string.Empty
                : $"<section class=\"shop-panel\" aria-labelledby=\"order-tracking\"><h2 id=\"order-tracking\">{E(_t["ordertracking.order.title"])}</h2>{Html(shipments, false)}</section>";
        }

        public async Task<string> MailHtmlAsync(ShopOrder order, OrderStatus status)
            => status == OrderStatus.Shipped ? Html(await ForOrderAsync(order.Number), true) : string.Empty;

        public async Task<string> HtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var shipments = await ForOrderAsync(order.Number);
            if (shipments.Count == 0 && order.Address.Length == 0)
                return string.Empty;

            var action = $"{http.Request.PathBase}{Url}/{Uri.EscapeDataString(order.Number)}";
            var html = new StringBuilder($"<section id=\"order-tracking\"><h3>{E(_t["ordertracking.order.title"])}</h3>");
            var result = http.Request.Query["tracking"].ToString();
            if (Results.Contains(result))
                html.Append($"<p class=\"help\" role=\"status\"><strong>{E(_t["ordertracking.result." + result])}</strong></p>");
            foreach (var shipment in shipments)
            {
                html.Append($"<form method=\"post\" action=\"{E(action)}/remove\" class=\"form-actions\" hx-boost=\"false\">{_antiforgery(http)}<input type=\"hidden\" name=\"id\" value=\"{shipment.Id}\" /><span><bdi>{E(shipment.Carrier)}</bdi>: <code dir=\"ltr\">{E(shipment.Code)}</code></span>");
                if (shipment.Link.Length > 0)
                    html.Append($" <a href=\"{E(shipment.Link)}\" target=\"_blank\" rel=\"noopener noreferrer\">{E(_t["ordertracking.order.track"])}</a>");
                html.Append($" <button type=\"submit\" class=\"btn btn-sm\" data-confirm=\"{E(_t["ordertracking.admin.confirm"])}\">{E(_t["ordertracking.admin.remove"])}</button></form>");
            }

            if (!IsVisible(order.Status) || shipments.Count >= MaxShipments)
                return html.Append("</section>").ToString();

            html.Append($"<form method=\"post\" action=\"{E(action)}\" class=\"form-grid\" hx-boost=\"false\">{_antiforgery(http)}");
            html.Append($"<div class=\"form-group\"><label for=\"tracking-carrier\">{E(_t["ordertracking.admin.carrier"])}</label><input id=\"tracking-carrier\" name=\"carrier\" list=\"tracking-carriers\" required maxlength=\"80\" dir=\"auto\" autocomplete=\"off\" value=\"{E(shipments.LastOrDefault()?.Carrier)}\" /><datalist id=\"tracking-carriers\">");
            foreach (var carrier in Carriers())
                html.Append($"<option value=\"{E(carrier.Name)}\"></option>");
            html.Append($"</datalist></div><div class=\"form-group\"><label for=\"tracking-code\">{E(_t["ordertracking.admin.code"])}</label><input id=\"tracking-code\" name=\"code\" required maxlength=\"80\" dir=\"ltr\" autocomplete=\"off\" /></div>");
            if (order.Status is OrderStatus.Pending or OrderStatus.Paid or OrderStatus.Processing)
                html.Append($"<div class=\"form-group\"><label class=\"check\"><input type=\"checkbox\" name=\"shipped\" value=\"1\" checked /> {E(_t["ordertracking.admin.shipped"])}</label></div>");
            if (order.Email.Length > 0)
                html.Append($"<div class=\"form-group\"><label class=\"check\"><input type=\"checkbox\" name=\"email\" value=\"1\" checked /> {E(_t["ordertracking.admin.email"])}</label></div>");
            return html.Append($"<div class=\"form-actions\"><button type=\"submit\" class=\"btn btn-primary\">{E(_t["ordertracking.admin.add"])}</button></div></form></section>").ToString();
        }
    }
}
