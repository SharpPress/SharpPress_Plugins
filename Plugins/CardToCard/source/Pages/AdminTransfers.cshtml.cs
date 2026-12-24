using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace CardToCard.Pages
{
    public class AdminTransfersModel : PageModel
    {
        public const int MaxRows = 200;

        private readonly IUserService _users;

        public AdminTransfersModel(IUserService users) => _users = users;

        public ITranslator T => CardToCardPlugin.Context!.Translations;
        public TransferService Transfers => CardToCardPlugin.Transfers!;
        public IReadOnlyList<CardTransfer> Rows { get; private set; } = Array.Empty<CardTransfer>();
        public string Order { get; private set; } = string.Empty;
        public bool All { get; private set; }
        public int Waiting { get; private set; }
        public bool CardIsWrong { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
        {
            if (CardToCardPlugin.Transfers == null)
                return null;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public async Task<IActionResult> OnGetAsync(string? order, string? show)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            Order = (order ?? string.Empty).Trim();
            All = show == "all" || Order.Length > 0;
            CardIsWrong = !TransferService.CardLooksRight(CardToCardPlugin.Context!.Settings.Get<CardToCardSettings>().CardNumber);
            var rows = await CardToCardPlugin.Context.Database.GetAllAsync<CardTransfer>();
            Waiting = rows.Count(row => row.State == TransferState.Waiting);
            Rows = rows.Where(row => Order.Length > 0 ? row.OrderNumber == Order : All || row.State == TransferState.Waiting).OrderByDescending(row => row.Id).Take(MaxRows).ToList();
            return Page();
        }

        private IActionResult Back(string? order) => RedirectToPage(string.IsNullOrEmpty(order) ? null : new { order });

        public async Task<IActionResult> OnPostApproveAsync(int id, string? order)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            if (await Transfers.ApproveAsync(id, admin.Username) is { } problem)
                FlashError = T["cardtocard.admin.problem." + problem];
            else
                Flash = T["cardtocard.admin.approved"];
            return Back(order);
        }

        public async Task<IActionResult> OnPostRejectAsync(int id, string? note, string? order)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            if (await Transfers.RejectAsync(id, note, admin.Username) is { } problem)
                FlashError = T["cardtocard.admin.problem." + problem];
            else
                Flash = T["cardtocard.admin.rejected"];
            return Back(order);
        }
    }
}
