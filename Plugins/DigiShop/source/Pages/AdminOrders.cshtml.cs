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
        public OrderStatus? Filter { get; private set; }
        public static readonly string[] OrderTabs = { "details", "items", "status" };
        public string ActiveTab { get; private set; } = "details";

        public async Task<IActionResult> OnGetAsync(string? number, OrderStatus? status, string? tab = null)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!string.IsNullOrEmpty(number))
            {
                Order = await Shop.FindOrderAsync(number);
                if (Order != null)
                    Items = await Shop.OrderItemsAsync(Order.Id);
            }

            ActiveTab = AdminTabs.Pick(tab, "details", OrderTabs);
            Filter = status;
            Orders = (await Db.GetAllAsync<ShopOrder>())
                .Where(order => status == null || order.Status == status)
                .OrderByDescending(order => order.CreatedAt)
                .Take(500)
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostStatusAsync(string number, OrderStatus status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!Enum.IsDefined(status) || !await Shop.SetStatusAsync(number, status))
                FlashError = T["digishop.orders.notFound"];
            else
                Flash = T["digishop.orders.updated"];
            return RedirectToPage(new { number, tab = "status" });
        }
    }
}
