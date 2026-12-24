using DigiShop.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace CartRescue.Pages
{
    public class AdminCartRescueModel : PageModel
    {
        public const int MaxRows = 200;

        private readonly IUserService _users;

        public AdminCartRescueModel(IUserService users) => _users = users;

        public ITranslator T => CartRescuePlugin.Context!.Translations;
        public IShop? Shop => CartRescuePlugin.Context!.Plugins.Get<IShop>();
        public CartRescueSettings Settings => CartRescuePlugin.Context!.Settings.Get<CartRescueSettings>();
        public RescueNumbers Numbers { get; private set; } = new(0, 0, 0, 0, 0);
        public IReadOnlyList<RescueCart> Rows { get; private set; } = Array.Empty<RescueCart>();

        [TempData]
        public string? Flash { get; set; }

        private async Task<bool> IsAdminAsync()
        {
            if (CartRescuePlugin.Store == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public string Money(decimal amount) => Shop?.FormatMoney(amount) ?? T.Number(amount);

        public static (string Key, string Style) StatusOf(RescueCart row)
        {
            if (row.PaidTotal > 0)
                return ("cartrescue.admin.recovered", "badge-success");
            if (row.OpenedAt != null)
                return ("cartrescue.admin.opened", "badge-primary");
            if (row.SentAt != null)
                return ("cartrescue.admin.sent", "badge-primary");
            return row.Attempts >= RescueStore.MaxAttempts ? ("cartrescue.admin.failed", "badge-danger") : ("cartrescue.admin.waiting", "badge-warning");
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Numbers = await CartRescuePlugin.Store!.NumbersAsync(Shop?.Currency ?? string.Empty);
            Rows = (await CartRescuePlugin.Context!.Database.GetAllAsync<RescueCart>()).OrderByDescending(row => row.SavedAt).Take(MaxRows).ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await CartRescuePlugin.Context!.Database.DeleteAsync<RescueCart>(id);
            TempData["Flash"] = T["cartrescue.admin.removed"];
            return RedirectToPage();
        }
    }
}
