using DigiShop.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace ReturnsDesk.Pages
{
    public class AdminReturnsModel : PageModel
    {
        public const int MaxRows = 200;

        private readonly IUserService _users;

        public AdminReturnsModel(IUserService users) => _users = users;

        public ITranslator T => ReturnsDeskPlugin.Context!.Translations;
        public ReturnService Returns => ReturnsDeskPlugin.Returns!;
        public IReadOnlyList<ReturnRequest> Rows { get; private set; } = Array.Empty<ReturnRequest>();
        public IReadOnlyList<(string Key, int Count)> Tabs { get; private set; } = Array.Empty<(string, int)>();
        public ReturnRequest? Selected { get; private set; }
        public IReadOnlyList<ReturnLine> Lines { get; private set; } = Array.Empty<ReturnLine>();
        public bool CoversOrder { get; private set; }
        public string Show { get; private set; } = "open";

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
        {
            if (ReturnsDeskPlugin.Returns == null)
                return null;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public string Money(decimal amount) => ReturnsDeskPlugin.Context!.Plugins.Get<IShop>()?.FormatMoney(amount) ?? T.Number(amount);

        public static bool IsOpen(ReturnState state) => state is ReturnState.Requested or ReturnState.Approved or ReturnState.Received;

        public async Task<IActionResult> OnGetAsync(int id, string? show)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");

            var db = ReturnsDeskPlugin.Context!.Database;
            if (id > 0 && await db.GetAsync<ReturnRequest>(id) is { } found)
            {
                Selected = found;
                Lines = await Returns.LinesAsync(id);
                CoversOrder = await Returns.CoversOrderAsync(found);
                return Page();
            }

            Show = show == "all" ? "all" : "open";
            var rows = await db.GetAllAsync<ReturnRequest>();
            Tabs = new[] { ("open", rows.Count(row => IsOpen(row.State))), ("all", rows.Count) };
            Rows = rows.Where(row => Show == "all" || IsOpen(row.State)).OrderByDescending(row => row.Id).Take(MaxRows).ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(int id, ReturnState next, string? note, bool refundOrder)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            if (await Returns.MoveAsync(id, next, note, refundOrder, admin.Username) is { } problem)
                FlashError = T["returnsdesk.admin.problem." + problem];
            else
                Flash = T["returnsdesk.admin.saved"];
            return RedirectToPage(new { id });
        }
    }
}
