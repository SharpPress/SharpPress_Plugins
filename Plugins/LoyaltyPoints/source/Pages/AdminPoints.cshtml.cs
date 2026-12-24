using DigiShop.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace LoyaltyPoints.Pages
{
    public class AdminPointsModel : PageModel
    {
        public const int MaxRows = 200;

        private readonly IUserService _users;

        public AdminPointsModel(IUserService users) => _users = users;

        public ITranslator T => LoyaltyPointsPlugin.Context!.Translations;
        public PointsService Points => LoyaltyPointsPlugin.Points!;
        public IReadOnlyList<(string Account, decimal Balance)> Balances { get; private set; } = Array.Empty<(string, decimal)>();
        public IReadOnlyList<LoyaltyEntry> Entries { get; private set; } = Array.Empty<LoyaltyEntry>();
        public string Account { get; private set; } = string.Empty;
        public decimal Balance { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
        {
            if (LoyaltyPointsPlugin.Points == null)
                return null;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public async Task<IActionResult> OnGetAsync(string? user)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            Account = Ledger<LoyaltyEntry>.AccountOf(user ?? string.Empty);
            if (Account.Length > 0)
            {
                Entries = (await Points.Ledger.EntriesAsync(Account)).Take(MaxRows).ToList();
                Balance = await Points.Ledger.BalanceAsync(Account);
            }
            else
            {
                Balances = (await Points.Ledger.BalancesAsync()).Take(MaxRows).ToList();
            }
            return Page();
        }

        public async Task<IActionResult> OnPostAdjustAsync(string? user, int points, string? note)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");

            var found = string.IsNullOrWhiteSpace(user) ? null : await _users.GetUserByUsername(user.Trim());
            if (found == null)
                FlashError = T["loyaltypoints.admin.noUser"];
            else if (!await Points.Ledger.AdjustAsync(Ledger<LoyaltyEntry>.AccountOf(found.Username), points, (note ?? string.Empty).Trim(), admin.Username))
                FlashError = T["loyaltypoints.admin.notChanged"];
            else
                Flash = T["loyaltypoints.admin.changed"];
            return RedirectToPage(new { user = found?.Username });
        }
    }
}
