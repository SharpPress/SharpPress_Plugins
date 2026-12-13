using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Newsletter.Pages
{
    public class AdminSubscribersModel : PageModel
    {
        private readonly IUserService _users;

        public AdminSubscribersModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => NewsletterPlugin.Context!.Translations;
        private IPluginDatabase Db => NewsletterPlugin.Context!.Database;

        public IReadOnlyList<Subscriber> Subscribers { get; private set; } = Array.Empty<Subscriber>();
        public string Filter { get; private set; } = "all";
        public int ConfirmedCount { get; private set; }
        public int PendingCount { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        public async Task<IActionResult> OnGetAsync(string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Filter = status is "confirmed" or "pending" ? status : "all";
            var all = await Db.GetAllAsync<Subscriber>();
            ConfirmedCount = all.Count(item => item.ConfirmedAt != null);
            PendingCount = all.Count - ConfirmedCount;
            Subscribers = all
                .Where(item => Filter == "all" || (Filter == "confirmed") == (item.ConfirmedAt != null))
                .OrderByDescending(item => item.CreatedAt)
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id, string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Db.DeleteAsync<Subscriber>(id);
            TempData["Flash"] = T["newsletter.admin.removed"];
            return RedirectToPage(new { status });
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
