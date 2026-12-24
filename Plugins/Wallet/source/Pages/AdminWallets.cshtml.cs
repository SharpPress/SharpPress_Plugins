using System.Globalization;
using DigiShop.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace Wallet.Pages
{
    public class AdminWalletsModel : PageModel
    {
        public const int MaxRows = 200;

        private readonly IUserService _users;

        public AdminWalletsModel(IUserService users) => _users = users;

        public ITranslator T => WalletPlugin.Context!.Translations;
        public WalletService Service => WalletPlugin.Service!;
        public IReadOnlyList<(string Account, decimal Balance)> Balances { get; private set; } = Array.Empty<(string, decimal)>();
        public IReadOnlyList<WalletEntry> Entries { get; private set; } = Array.Empty<WalletEntry>();
        public string Account { get; private set; } = string.Empty;
        public decimal Balance { get; private set; }
        public decimal Total { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
        {
            if (WalletPlugin.Service == null)
                return null;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public async Task<IActionResult> OnGetAsync(string? user)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            Account = Ledger<WalletEntry>.AccountOf(user ?? string.Empty);
            var all = await Service.Ledger.BalancesAsync();
            Total = all.Where(pair => pair.Balance > 0).Sum(pair => pair.Balance);
            Balances = all.Take(MaxRows).ToList();
            if (Account.Length > 0)
            {
                Entries = (await Service.Ledger.EntriesAsync(Account)).Take(MaxRows).ToList();
                Balance = await Service.Ledger.BalanceAsync(Account);
            }
            return Page();
        }

        public async Task<IActionResult> OnPostAdjustAsync(string? user, string? amount, string? note)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");

            var found = string.IsNullOrWhiteSpace(user) ? null : await _users.GetUserByUsername(user.Trim());
            var valid = decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && Math.Abs(value) <= 1_000_000_000m;
            if (found == null)
                FlashError = T["wallet.admin.noUser"];
            else if (!valid || !await Service.Ledger.AdjustAsync(Ledger<WalletEntry>.AccountOf(found.Username), value, (note ?? string.Empty).Trim(), admin.Username))
                FlashError = T["wallet.admin.notChanged"];
            else
                Flash = T["wallet.admin.changed"];
            return RedirectToPage(new { user = found?.Username });
        }
    }
}
