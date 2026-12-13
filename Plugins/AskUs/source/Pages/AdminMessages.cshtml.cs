using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace AskUs.Pages
{
    public class AdminMessagesModel : PageModel
    {
        private readonly IUserService _users;

        public AdminMessagesModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => AskUsPlugin.Context!.Translations;
        private IPluginDatabase Db => AskUsPlugin.Context!.Database;

        public IReadOnlyList<ContactMessage> Messages { get; private set; } = Array.Empty<ContactMessage>();
        public string Filter { get; private set; } = "all";

        [TempData]
        public string? Flash { get; set; }

        public async Task<IActionResult> OnGetAsync(string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Filter = status == "unread" ? "unread" : "all";
            var all = await Db.GetAllAsync<ContactMessage>();
            Messages = all
                .Where(message => Filter == "all" || !message.IsRead)
                .OrderByDescending(message => message.CreatedAt)
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostReadAsync(int id, bool read, string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var message = await Db.GetAsync<ContactMessage>(id);
            if (message != null)
            {
                message.IsRead = read;
                await Db.SaveAsync(message);
                TempData["Flash"] = T["askus.admin.saved"];
            }

            return RedirectToPage(new { status });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id, string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Db.DeleteAsync<ContactMessage>(id);
            TempData["Flash"] = T["askus.admin.deleted"];
            return RedirectToPage(new { status });
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
