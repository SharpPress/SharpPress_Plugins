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

namespace ReturnsDesk
{
    public class ReturnSettings
    {
        [Display(Name = "returnsdesk.settings.days", Description = "returnsdesk.settings.daysHelp")]
        [Range(0, 3650)]
        public int DaysToReturn { get; set; } = 14;

        [Display(Name = "returnsdesk.settings.reasons", Description = "returnsdesk.settings.reasonsHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(2000)]
        public string Reasons { get; set; } = string.Empty;

        [Display(Name = "returnsdesk.settings.instructions", Description = "returnsdesk.settings.instructionsHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(2000)]
        public string Instructions { get; set; } = string.Empty;
    }

    public enum ReturnState
    {
        Requested,
        Approved,
        Received,
        Refunded,
        Rejected,
        Cancelled
    }

    public class ReturnRequest : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(50)] public string Username { get; set; } = string.Empty;
        [StringLength(120)] public string CustomerName { get; set; } = string.Empty;
        [StringLength(200)] public string Reason { get; set; } = string.Empty;
        [StringLength(1000)] public string Comment { get; set; } = string.Empty;
        public ReturnState State { get; set; } = ReturnState.Requested;
        [StringLength(1000)] public string Note { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        [StringLength(50)] public string UpdatedBy { get; set; } = string.Empty;
    }

    public class ReturnLine : FeatherData
    {
        public int ReturnId { get; set; }
        public int OrderItemId { get; set; }
        [StringLength(320)] public string Name { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public decimal Worth { get; set; }
    }

    public class ReturnWindow : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public DateTime Since { get; set; }
    }

    public sealed class ReturnService : IOrderSection, IAdminOrderSection, IAccountTab
    {
        public const string Url = "/shop/returns";
        public const string AdminUrl = "/admin/shop/returns";
        public static readonly string[] Results = { "sent", "cancelled", "nothing", "noReason", "tooMany", "closed", "missing" };
        public static readonly string[] BuiltInReasons = { "damaged", "wrong", "different", "size", "changed" };

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<ReturnSettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<HttpContext, string> _antiforgery;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public ReturnService(IPluginDatabase db, ITranslator translations, Func<ReturnSettings> settings, Func<IShop?> shop, Func<HttpContext, string> antiforgery, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _shop = shop;
            _antiforgery = antiforgery;
            _clock = clock;
        }

        public string Key => "returns";
        public string Label => _t["returnsdesk.title"];
        string IAccountTab.Url => Url;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        private static string Cut(string? value, int max)
        {
            var text = (value ?? string.Empty).Trim();
            return text.Length > max ? text[..max] : text;
        }

        public IReadOnlyList<string> Reasons()
        {
            var own = _settings().Reasons.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(reason => reason.Length <= 200).Distinct().ToList();
            return own.Count > 0 ? own : BuiltInReasons.Select(reason => _t["returnsdesk.reason." + reason]).ToList();
        }

        public static IReadOnlyList<ReturnState> NextStates(ReturnState state) => state switch
        {
            ReturnState.Requested => new[] { ReturnState.Approved, ReturnState.Rejected },
            ReturnState.Approved => new[] { ReturnState.Received, ReturnState.Rejected },
            ReturnState.Received => new[] { ReturnState.Refunded, ReturnState.Rejected },
            ReturnState.Rejected => new[] { ReturnState.Approved },
            _ => Array.Empty<ReturnState>()
        };

        public static bool Holds(ReturnState state) => state is not (ReturnState.Rejected or ReturnState.Cancelled);

        public async Task<IReadOnlyList<ReturnRequest>> ForOrderAsync(string orderNumber)
            => (await _db.WhereAsync<ReturnRequest>(request => request.OrderNumber == orderNumber)).OrderByDescending(request => request.Id).ToList();

        public async Task<IReadOnlyList<ReturnLine>> LinesAsync(int returnId)
            => (await _db.WhereAsync<ReturnLine>(line => line.ReturnId == returnId)).OrderBy(line => line.Id).ToList();

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (status is not (OrderStatus.Shipped or OrderStatus.Completed))
                return;
            var window = await _db.FindAsync<ReturnWindow>(window => window.OrderNumber == orderNumber) ?? new ReturnWindow { OrderNumber = orderNumber };
            window.Since = _clock();
            await _db.SaveAsync(window);
        }

        public async Task<DateTime?> UntilAsync(ShopOrder order)
        {
            var days = _settings().DaysToReturn;
            if (days <= 0)
                return null;
            var number = order.Number;
            var since = (await _db.FindAsync<ReturnWindow>(window => window.OrderNumber == number))?.Since ?? order.PaidAt ?? order.CreatedAt;
            return since.AddDays(days);
        }

        public async Task<IReadOnlyList<(ShopOrderItem Item, int Left)>> ReturnableAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            if (order.Status is not (OrderStatus.Shipped or OrderStatus.Completed) || _shop() is not { } shop || await UntilAsync(order) is { } until && until < _clock())
                return Array.Empty<(ShopOrderItem, int)>();

            var digital = (await shop.ProductsAsync()).Where(product => !product.RequiresShipping).Select(product => product.Id).ToHashSet();
            var taken = await TakenAsync(order.Number, 0);
            return items.Where(item => !digital.Contains(item.ProductId)).Select(item => (item, item.Quantity - taken.GetValueOrDefault(item.Id))).Where(pair => pair.Item2 > 0).ToList();
        }

        private async Task<Dictionary<int, int>> TakenAsync(string orderNumber, int except)
        {
            var taken = new Dictionary<int, int>();
            foreach (var request in (await ForOrderAsync(orderNumber)).Where(request => Holds(request.State) && request.Id != except))
                foreach (var line in await LinesAsync(request.Id))
                    taken[line.OrderItemId] = taken.GetValueOrDefault(line.OrderItemId) + line.Quantity;
            return taken;
        }

        public async Task<string> RequestAsync(ShopOrder order, IReadOnlyDictionary<int, int> quantities, string? reason, string? comment)
        {
            if (_shop() is not { } shop)
                return "closed";
            var why = Cut(reason, 200);
            ReturnRequest request;
            await _gate.WaitAsync();
            try
            {
                var allowed = await ReturnableAsync(order, await shop.OrderItemsAsync(order.Id));
                if (allowed.Count == 0)
                    return "closed";
                if (quantities.Count == 0)
                    return "nothing";
                if (!Reasons().Contains(why))
                    return "noReason";
                if (quantities.Any(pair => allowed.All(item => item.Item.Id != pair.Key || item.Left < pair.Value)))
                    return "tooMany";

                request = new ReturnRequest { OrderNumber = order.Number, Username = order.Username, CustomerName = order.CustomerName, Reason = why, Comment = Cut(comment, 1000), CreatedAt = _clock(), UpdatedAt = _clock() };
                await _db.SaveAsync(request);
                foreach (var (item, _) in allowed.Where(pair => quantities.ContainsKey(pair.Item.Id)))
                {
                    var quantity = quantities[item.Id];
                    await _db.SaveAsync(new ReturnLine { ReturnId = request.Id, OrderItemId = item.Id, Name = item.Name, Quantity = quantity, Worth = CreditMath.PaidShare(order, item.LineTotal * quantity / item.Quantity, order.Currency) });
                }
            }
            finally
            {
                _gate.Release();
            }

            await shop.MailOwnerAsync(order.Number, _t.Get("returnsdesk.mail.owner.subject", new { number = order.Number }),
                $"<p>{E(_t.Get("returnsdesk.mail.owner.body", new { number = order.Number }))}</p><p dir=\"auto\"><strong>{E(request.Reason)}</strong></p>{(request.Comment.Length > 0 ? $"<p dir=\"auto\">{E(request.Comment)}</p>" : "")}{await ListAsync(request.Id, false)}");
            return "sent";
        }

        public async Task<string> CancelAsync(ShopOrder order, int id)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<ReturnRequest>(id) is not { State: ReturnState.Requested } request || request.OrderNumber != order.Number)
                    return "missing";
                request.State = ReturnState.Cancelled;
                request.UpdatedAt = _clock();
                await _db.SaveAsync(request);
                return "cancelled";
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> CoversOrderAsync(ReturnRequest request)
        {
            if (_shop() is not { } shop || await shop.FindOrderAsync(request.OrderNumber) is not { } order || ShopService.IsClosed(order.Status))
                return false;
            var lines = (await LinesAsync(request.Id)).ToDictionary(line => line.OrderItemId, line => line.Quantity);
            return (await shop.OrderItemsAsync(order.Id)).All(item => lines.GetValueOrDefault(item.Id) >= item.Quantity);
        }

        public async Task<string?> MoveAsync(int id, ReturnState next, string? note, bool refundOrder, string by)
        {
            ReturnRequest request;
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<ReturnRequest>(id) is not { } found || !NextStates(found.State).Contains(next) || _shop() is not { } current)
                    return "missing";
                request = found;
                if (!Holds(found.State) && await current.FindOrderAsync(found.OrderNumber) is { } order)
                {
                    var taken = await TakenAsync(found.OrderNumber, found.Id);
                    var bought = (await current.OrderItemsAsync(order.Id)).ToDictionary(item => item.Id, item => item.Quantity);
                    if ((await LinesAsync(id)).Any(line => taken.GetValueOrDefault(line.OrderItemId) + line.Quantity > bought.GetValueOrDefault(line.OrderItemId)))
                        return "taken";
                }

                if (next == ReturnState.Refunded && refundOrder && (!await CoversOrderAsync(found) || !await current.SetStatusAsync(found.OrderNumber, OrderStatus.Refunded)))
                    return "refund";
                found.State = next;
                found.Note = Cut(note, 1000);
                found.UpdatedAt = _clock();
                found.UpdatedBy = by;
                await _db.SaveAsync(found);
            }
            finally
            {
                _gate.Release();
            }

            if (_shop() is { } shop)
                await shop.MailCustomerAsync(request.OrderNumber, _t.Get("returnsdesk.mail.customer.subject", new { number = request.OrderNumber, state = _t["returnsdesk.state." + next] }),
                    $"<p>{E(_t["returnsdesk.next." + next])}</p>{(request.Note.Length > 0 ? $"<p dir=\"auto\"><strong>{E(request.Note)}</strong></p>" : "")}{Instructions(next)}{await ListAsync(request.Id, false)}");
            return null;
        }

        private string Instructions(ReturnState state)
        {
            var text = _settings().Instructions.Trim();
            return state == ReturnState.Approved && text.Length > 0 ? $"<p dir=\"auto\" style=\"white-space:pre-line\">{E(text)}</p>" : string.Empty;
        }

        private async Task<string> ListAsync(int id, bool page)
        {
            var html = new StringBuilder(page ? "<ul class=\"shop-mini-lines\">" : "<ul>");
            foreach (var line in await LinesAsync(id))
                html.Append($"<li><span{(page ? " class=\"shop-mini-name\"" : "")}><bdi>{E(line.Name)}</bdi> <small>× {E(_t.Number(line.Quantity))}</small></span></li>");
            return html.Append("</ul>").ToString();
        }

        private async Task<string> RequestHtmlAsync(ReturnRequest request)
            => $"<p><strong>{E(_t["returnsdesk.state." + request.State])}</strong> <small>{E(_t.Date(request.CreatedAt, "d"))}</small></p>{await ListAsync(request.Id, true)}<p class=\"shop-help\">{E(_t["returnsdesk.next." + request.State])}</p>{(request.Note.Length > 0 ? $"<p dir=\"auto\">{E(request.Note)}</p>" : "")}{Instructions(request.State)}";

        public Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items) => Task.FromResult(string.Empty);

        public async Task<string> PageHtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var requests = await ForOrderAsync(order.Number);
            var allowed = await ReturnableAsync(order, items);
            if (requests.Count == 0 && allowed.Count == 0)
                return string.Empty;

            var action = E($"{http.Request.PathBase}{Url}/{Uri.EscapeDataString(order.Number)}");
            var hidden = $"{_antiforgery(http)}<input type=\"hidden\" name=\"key\" value=\"{E(order.AccessKey)}\" />";
            var result = http.Request.Query["returns"].ToString();
            var known = Results.Contains(result);
            var html = new StringBuilder($"<section class=\"shop-panel\" id=\"returns\"><h2>{E(_t["returnsdesk.title"])}</h2>");
            if (known)
                html.Append($"<p class=\"shop-notice{(result is "sent" or "cancelled" ? "" : " shop-notice-error")}\" role=\"{(result is "sent" or "cancelled" ? "status" : "alert")}\">{E(_t["returnsdesk.result." + result])}</p>");
            foreach (var request in requests)
            {
                html.Append($"<div>{await RequestHtmlAsync(request)}");
                if (request.State == ReturnState.Requested)
                    html.Append($"<form method=\"post\" action=\"{action}/cancel\" hx-boost=\"false\">{hidden}<input type=\"hidden\" name=\"id\" value=\"{request.Id}\" /><button type=\"submit\" class=\"shop-button shop-button-quiet\">{E(_t["returnsdesk.form.cancel"])}</button></form>");
                html.Append("</div>");
            }

            if (allowed.Count == 0)
                return html.Append("</section>").ToString();

            var until = await UntilAsync(order);
            html.Append($"<details{(known && result is not ("sent" or "cancelled") ? " open" : "")}><summary>{E(_t["returnsdesk.form.open"])}</summary><form method=\"post\" action=\"{action}\" hx-boost=\"false\">{hidden}");
            if (until is { } last)
                html.Append($"<p class=\"shop-help\">{E(_t.Get("returnsdesk.form.until", new { date = _t.Date(last, "d") }))}</p>");
            foreach (var (item, left) in allowed)
                html.Append($"<div class=\"shop-field\"><label for=\"return-{item.Id}\"><bdi>{E(item.Name)}</bdi></label><select id=\"return-{item.Id}\" name=\"return-{item.Id}\">{string.Concat(Enumerable.Range(0, Math.Min(left, 100) + 1).Select(count => $"<option value=\"{count}\"{(count == (allowed.Count == 1 ? 1 : 0) ? " selected" : "")}>{E(count == 0 ? _t["returnsdesk.form.keep"] : _t.Get("returnsdesk.form.count", new { count = _t.Number(count) }))}</option>"))}</select></div>");
            html.Append($"<div class=\"shop-field\"><label for=\"return-reason\">{E(_t["returnsdesk.form.reason"])}</label><select id=\"return-reason\" name=\"reason\" required><option value=\"\"></option>");
            foreach (var reason in Reasons())
                html.Append($"<option value=\"{E(reason)}\">{E(reason)}</option>");
            html.Append($"</select></div><div class=\"shop-field\"><label for=\"return-comment\">{E(_t["returnsdesk.form.comment"])}</label><textarea id=\"return-comment\" name=\"comment\" rows=\"3\" maxlength=\"1000\" dir=\"auto\"></textarea></div>");
            return html.Append($"<button type=\"submit\" class=\"shop-button\">{E(_t["returnsdesk.form.send"])}</button></form></details></section>").ToString();
        }

        public async Task<string> AccountHtmlAsync(HttpContext http, string username)
        {
            var requests = (await _db.WhereAsync<ReturnRequest>(request => request.Username == username)).OrderByDescending(request => request.Id).Take(100).ToList();
            var html = new StringBuilder($"<header class=\"shop-head\"><h1>{E(_t["returnsdesk.title"])}</h1></header>");
            if (requests.Count == 0)
                return html.Append($"<p class=\"shop-help\">{E(_t["returnsdesk.account.empty"])}</p>").ToString();
            html.Append("<ul class=\"shop-account-list\">");
            foreach (var request in requests)
                html.Append($"<li class=\"shop-account-row\"><div><a href=\"{E($"{http.Request.PathBase}/shop/account/order/{Uri.EscapeDataString(request.OrderNumber)}")}#returns\">{E(_t.Get("returnsdesk.account.order", new { number = request.OrderNumber }))}</a>{await RequestHtmlAsync(request)}</div></li>");
            return html.Append("</ul>").ToString();
        }

        public async Task<string> HtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var requests = await ForOrderAsync(order.Number);
            return requests.Count == 0 ? string.Empty
                : $"<p class=\"form-actions\">{string.Concat(requests.Select(request => $"<a class=\"btn\" href=\"{E(http.Request.PathBase + AdminUrl)}?id={request.Id}\">{E(_t["returnsdesk.title"])}: {E(_t["returnsdesk.state." + request.State])}</a> "))}</p>";
        }

        public static string BadgeOf(ReturnState state) => state switch
        {
            ReturnState.Requested => "badge-warning",
            ReturnState.Refunded => "badge-success",
            ReturnState.Rejected or ReturnState.Cancelled => "badge-danger",
            _ => "badge-primary"
        };
    }
}
