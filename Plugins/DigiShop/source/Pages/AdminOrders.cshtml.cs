using Microsoft.Extensions.DependencyInjection;
using SharpPress.Pages;
using Microsoft.AspNetCore.Mvc;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public class AdminOrdersModel : ShopPageModel
    {
        public AdminOrdersModel(IUserService users) : base(users)
        {
        }

        public IReadOnlyList<ShopOrder> Orders { get; private set; } = Array.Empty<ShopOrder>();
        public ShopOrder? Order { get; private set; }
        public IReadOnlyList<ShopOrderItem> Items { get; private set; } = Array.Empty<ShopOrderItem>();
        public IReadOnlyList<DigiShop.Extensions.ShopOrderField> Fields { get; private set; } = Array.Empty<DigiShop.Extensions.ShopOrderField>();
        public IReadOnlyList<DigiShop.Extensions.ShopOrderCredit> Credits { get; private set; } = Array.Empty<DigiShop.Extensions.ShopOrderCredit>();
        public string Sections { get; private set; } = string.Empty;
        public OrderStatus? Filter { get; private set; }
        public static readonly string[] OrderTabs = { "details", "items", "status" };
        public string ActiveTab { get; private set; } = "details";

        public async Task<IActionResult> OnGetAsync(string? number, OrderStatus? status, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Shop.RememberSite(DigiShopPlugin.Context!.Pages.SiteUrl(HttpContext));
            if (!string.IsNullOrEmpty(number))
            {
                Order = await Shop.FindOrderAsync(number);
                if (Order != null)
                {
                    Items = await Shop.OrderItemsAsync(Order.Id);
                    Fields = await Shop.OrderFieldRowsAsync(Order.Number);
                    Credits = await Shop.OrderCreditsAsync(Order.Number);
                    Sections = await Shop.AdminSectionsAsync(HttpContext, Order, Items);
                }
            }

            ActiveTab = AdminTabs.Pick(tab, "details", OrderTabs);
            Filter = status;
            var options = HttpContext.RequestServices.GetService<IScreenOptionsStore>()?.Get(User.Identity?.Name, Screen) ?? ScreenOptions.Default;
            var result = ListTable.Apply(await Db.GetAllAsync<ShopOrder>(), ListQuery.From(Request.Query), Definition(T), Request.PathBase + "/admin/shop/orders", options);
            Orders = result.Rows;
            List = result.View.With(BulkStatuses.Select(next => new ListBulkAction(next.ToString(), T.Get("digishop.orders.bulkSet", new { status = T["digishop.status." + next] }))).ToList(),
                T["digishop.orders.search"], T["digishop.orders.noneFound"]);
            return Page();
        }

        public const string Screen = "digishop-orders";

        public static readonly OrderStatus[] BulkStatuses = { OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Completed, OrderStatus.Cancelled };

        public ListView List { get; private set; } = null!;

        public static ListDefinition<ShopOrder> Definition(SharpPress.Localization.ITranslator t)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<ShopOrder>("number", t["digishop.orders.number"], order => order.Number, Primary: true),
                    new ListColumn<ShopOrder>("customer", t["digishop.checkout.name"], order => order.CustomerName.ToLowerInvariant()),
                    new ListColumn<ShopOrder>("total", t["digishop.totals.total"], order => order.Total, DescendingFirst: true),
                    new ListColumn<ShopOrder>("status", t["digishop.common.status"]),
                    new ListColumn<ShopOrder>("placed", t["digishop.orders.placed"], order => order.CreatedAt, DescendingFirst: true)
                },
                Statuses = new[] { new ListStatus<ShopOrder>("all", t["digishop.orders.all"], _ => true) }
                    .Concat(Enum.GetValues<OrderStatus>().Select(status => new ListStatus<ShopOrder>(status.ToString(), t["digishop.status." + status], order => order.Status == status)))
                    .ToList(),
                Search = (order, text) => ListTable.Contains(order.Number, text) || ListTable.Contains(order.CustomerName, text) || ListTable.Contains(order.Email, text),
                DefaultOrderBy = "placed",
                DefaultOrder = "desc"
            };

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, string[]? ids)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var done = 0;
            if (Enum.TryParse<OrderStatus>(bulkAction, out var next) && BulkStatuses.Contains(next))
            {
                foreach (var number in (ids ?? Array.Empty<string>()).Distinct())
                    if (await Shop.SetStatusAsync(number, next))
                        done++;
            }
            if (done > 0)
                Flash = T.Plural("digishop.orders.bulkUpdated", done);
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostStatusAsync(string number, OrderStatus status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!Enum.IsDefined(status) || !await Shop.SetStatusAsync(number, status))
                FlashError = T[await Shop.FindOrderAsync(number) == null ? "digishop.orders.notFound" : "digishop.credit.short"];
            else
                Flash = T["digishop.orders.updated"];
            return RedirectToPage(new { number, tab = "status" });
        }
    }
}
