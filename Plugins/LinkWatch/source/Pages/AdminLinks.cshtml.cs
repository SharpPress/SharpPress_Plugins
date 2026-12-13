using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace LinkWatch.Pages
{
    public class AdminLinksModel : PageModel
    {
        private readonly IUserService _users;

        public AdminLinksModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => LinkWatchPlugin.Context!.Translations;
        private IPluginDatabase Db => LinkWatchPlugin.Context!.Database;

        public IReadOnlyList<LinkCheck> Links { get; private set; } = Array.Empty<LinkCheck>();
        public string Filter { get; private set; } = "broken";
        public int BrokenCount { get; private set; }
        public int TotalCount { get; private set; }
        public bool Running => LinkWatchPlugin.Running;
        public DateTime? LastFinishedUtc => LinkWatchPlugin.LastFinishedUtc;

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        public async Task<IActionResult> OnGetAsync(string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Filter = status == "all" ? "all" : "broken";
            var all = await Db.GetAllAsync<LinkCheck>();
            TotalCount = all.Count;
            BrokenCount = all.Count(link => link.Broken);
            Links = all
                .Where(link => Filter == "all" || link.Broken)
                .OrderByDescending(link => link.Broken)
                .ThenBy(link => link.Url, StringComparer.Ordinal)
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostCheckAsync(string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (LinkWatchPlugin.StartInBackground())
                Flash = T["linkwatch.admin.started"];
            else
                FlashError = T["linkwatch.admin.busy"];
            return RedirectToPage(new { status });
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
