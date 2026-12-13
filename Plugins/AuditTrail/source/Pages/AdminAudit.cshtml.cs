using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace AuditTrail.Pages
{
    public class AdminAuditModel : PageModel
    {
        private const int PageSize = 50;

        private readonly IUserService _users;

        public AdminAuditModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => AuditTrailPlugin.Context!.Translations;
        private IPluginDatabase Db => AuditTrailPlugin.Context!.Database;

        public IReadOnlyList<AuditEntry> Entries { get; private set; } = Array.Empty<AuditEntry>();
        public IReadOnlyList<(DateTime Day, int Count)> Days { get; private set; } = Array.Empty<(DateTime, int)>();
        public string Action { get; private set; } = string.Empty;
        public string Text { get; private set; } = string.Empty;
        public int Page { get; private set; } = 1;
        public int TotalMatches { get; private set; }
        public int PageCount => Math.Max(1, (int)Math.Ceiling(TotalMatches / (double)PageSize));

        public async Task<IActionResult> OnGetAsync(string? action, string? q, int page = 1)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Action = action ?? string.Empty;
            Text = q ?? string.Empty;
            var all = await Db.GetAllAsync<AuditEntry>();
            Days = AuditRules.PerDay(all, DateTime.UtcNow, 14);
            var matches = AuditRules.Filter(all, Action, Text);
            TotalMatches = matches.Count;
            Page = Math.Clamp(page, 1, PageCount);
            Entries = matches.Skip((Page - 1) * PageSize).Take(PageSize).ToList();
            return Page();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
