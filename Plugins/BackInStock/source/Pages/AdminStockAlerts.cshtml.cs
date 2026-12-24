using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace BackInStock.Pages
{
    public sealed record WantedProduct(string Name, string Url, int Count);

    public class AdminStockAlertsModel : PageModel
    {
        public const int MaxRows = 300;

        private readonly IUserService _users;

        public AdminStockAlertsModel(IUserService users) => _users = users;

        public ITranslator T => BackInStockPlugin.Context!.Translations;
        public IReadOnlyList<WantedProduct> Wanted { get; private set; } = Array.Empty<WantedProduct>();
        public IReadOnlyList<StockAlert> Alerts { get; private set; } = Array.Empty<StockAlert>();
        public IReadOnlyDictionary<int, ProductInfo> Products { get; private set; } = new Dictionary<int, ProductInfo>();
        public int Waiting { get; private set; }
        public int Sent { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        private async Task<bool> IsAdminAsync()
        {
            if (BackInStockPlugin.Context == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public string NameOf(StockAlert alert)
            => Products.TryGetValue(alert.ProductId, out var product) ? StockAlerts.NameOf(product, alert.VariantId) : T["backinstock.admin.deleted"];

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var all = await BackInStockPlugin.Context!.Database.GetAllAsync<StockAlert>();
            if (BackInStockPlugin.Context.Plugins.Get<IShop>() is { } shop)
                Products = (await shop.ProductInfoAsync(all.Select(alert => alert.ProductId).Distinct().ToList())).ToDictionary(product => product.Id);
            Waiting = all.Count(alert => alert.SentAt == null);
            Sent = all.Count - Waiting;
            Wanted = all.Where(alert => alert.SentAt == null)
                .GroupBy(alert => (alert.ProductId, alert.VariantId))
                .Select(group => new WantedProduct(NameOf(group.First()), Products.TryGetValue(group.Key.ProductId, out var product) ? product.Url : string.Empty, group.Count()))
                .OrderByDescending(product => product.Count)
                .Take(20)
                .ToList();
            Alerts = all.OrderBy(alert => alert.SentAt != null).ThenByDescending(alert => alert.CreatedAt).Take(MaxRows).ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await BackInStockPlugin.Context!.Database.DeleteAsync<StockAlert>(id);
            TempData["Flash"] = T["backinstock.admin.removed"];
            return RedirectToPage();
        }
    }
}
