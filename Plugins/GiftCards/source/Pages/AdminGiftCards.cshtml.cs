using System.Globalization;
using DigiShop.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace GiftCards.Pages
{
    public class AdminGiftCardsModel : PageModel
    {
        public const int MaxRows = 300;

        private readonly IUserService _users;

        public AdminGiftCardsModel(IUserService users) => _users = users;

        public ITranslator T => GiftCardsPlugin.Context!.Translations;
        public GiftCardService Cards => GiftCardsPlugin.Cards!;
        public IReadOnlyList<GiftCard> Rows { get; private set; } = Array.Empty<GiftCard>();
        public IReadOnlyDictionary<string, decimal> Balances { get; private set; } = new Dictionary<string, decimal>();
        public decimal Open { get; private set; }
        public string Search { get; private set; } = string.Empty;

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
        {
            if (GiftCardsPlugin.Cards == null)
                return null;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public string Money(decimal amount) => GiftCardsPlugin.Context!.Plugins.Get<IShop>()?.FormatMoney(amount) ?? T.Number(amount);

        public decimal BalanceOf(GiftCard card) => Math.Max(0m, Balances.GetValueOrDefault(card.Account()));

        public async Task<IActionResult> OnGetAsync(string? q)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            Search = (q ?? string.Empty).Trim();
            var code = GiftCardService.Normalize(Search);
            var all = await GiftCardsPlugin.Context!.Database.GetAllAsync<GiftCard>();
            Balances = (await Cards.Ledger.BalancesAsync()).ToDictionary(pair => pair.Account, pair => pair.Balance);
            Open = all.Where(card => !card.Disabled && !(card.ExpiresAt <= DateTime.UtcNow)).Sum(BalanceOf);
            Rows = all.Where(card => Search.Length == 0 || (code.Length > 0 && card.Code.Contains(code)) || card.OrderNumber.Contains(Search, StringComparison.OrdinalIgnoreCase) || card.Note.Contains(Search, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(card => card.Id).Take(MaxRows).ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostCreateAsync(string? value, int days, string? note)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0 || amount > 1_000_000_000m)
            {
                FlashError = T["giftcards.admin.badValue"];
                return RedirectToPage();
            }

            var card = await Cards.CreateAsync(amount, Math.Clamp(days, 0, 3650), (note ?? string.Empty).Trim(), admin.Username);
            Flash = T.Get("giftcards.admin.created", new { code = GiftCardService.Show(card.Code) });
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostToggleAsync(int id)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");
            var db = GiftCardsPlugin.Context!.Database;
            if (await db.GetAsync<GiftCard>(id) is { } card)
            {
                card.Disabled = !card.Disabled;
                await db.SaveAsync(card);
                Flash = T[card.Disabled ? "giftcards.admin.turnedOff" : "giftcards.admin.turnedOn"];
            }
            return RedirectToPage();
        }
    }
}
