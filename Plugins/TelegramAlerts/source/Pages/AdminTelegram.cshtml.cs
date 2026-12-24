using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace TelegramAlerts.Pages
{
    public class AdminTelegramModel : PageModel
    {
        private readonly IUserService _users;

        public AdminTelegramModel(IUserService users) => _users = users;

        public ITranslator T => TelegramAlertsPlugin.Context!.Translations;
        public TelegramSettings Settings => TelegramAlertsPlugin.Context!.Settings.Get<TelegramSettings>();
        public IReadOnlyList<TelegramMessage> Rows { get; private set; } = Array.Empty<TelegramMessage>();
        public IReadOnlyList<FoundChat>? Chats { get; private set; }
        public bool HasFailed { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
            => TelegramAlertsPlugin.Queue != null && await _users.GetUserAsync(User) is { } user && user.HasRole(UserRole.Admin);

        public string Explain(string error) => error is "token" or "address" ? T["telegramalerts.error." + error] : error;

        private async Task LoadAsync()
        {
            var rows = await TelegramAlertsPlugin.Context!.Database.GetAllAsync<TelegramMessage>();
            Rows = rows.OrderByDescending(row => row.Id).Take(50).ToList();
            HasFailed = rows.Any(row => row.State == MessageState.Failed);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostTestAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            var chats = Settings.Chats();
            if (chats.Count == 0)
            {
                FlashError = T["telegramalerts.error.chats"];
                return RedirectToPage();
            }

            var problems = new List<string>();
            foreach (var chat in chats)
            {
                var result = await TelegramAlertsPlugin.Client!.SendAsync(Settings, chat, "<b>" + System.Net.WebUtility.HtmlEncode(T["telegramalerts.message.test"]) + "</b>", HttpContext.RequestAborted);
                if (!result.Ok)
                    problems.Add($"{chat}: {Explain(result.Error)}");
            }

            if (problems.Count > 0)
                FlashError = string.Join(" ", problems);
            else
                Flash = T["telegramalerts.admin.tested"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostFindAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            var (chats, error) = await TelegramAlertsPlugin.Client!.FindChatsAsync(Settings, HttpContext.RequestAborted);
            if (error.Length > 0)
            {
                FlashError = Explain(error);
                return RedirectToPage();
            }

            Chats = chats;
            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostRetryAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await TelegramAlertsPlugin.Queue!.RetryAsync();
            await TelegramAlertsPlugin.Queue.SendAsync(HttpContext.RequestAborted);
            Flash = T["telegramalerts.admin.retried"];
            return RedirectToPage();
        }
    }
}
