using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Pulse.Pages
{
    public class AdminPulseModel : PageModel
    {
        private readonly IUserService _users;

        public AdminPulseModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => PulsePlugin.Context!.Translations;

        public IReadOnlyList<(string Day, int Views, int Visitors)> Days { get; private set; } = Array.Empty<(string, int, int)>();
        public IReadOnlyList<(string Path, int Views)> TopPaths { get; private set; } = Array.Empty<(string, int)>();
        public int TodayViews { get; private set; }
        public int TodayVisitors { get; private set; }
        public int MonthViews { get; private set; }
        public int MonthVisitors { get; private set; }
        public bool CountsVisitors { get; private set; }
        public string PeakDay { get; private set; } = string.Empty;
        public int PeakViews { get; private set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var db = PulsePlugin.Context!.Database;
            var today = DateTime.UtcNow;
            var totals = await db.GetAllAsync<DailyTotal>();
            Days = PulseRules.LastDays(30, today, totals);
            TodayViews = Days[^1].Views;
            TodayVisitors = Days[^1].Visitors;
            MonthViews = Days.Sum(day => day.Views);
            MonthVisitors = Days.Sum(day => day.Visitors);
            var peak = Days.OrderByDescending(day => day.Views).First();
            PeakDay = peak.Day;
            PeakViews = peak.Views;

            var cutoff = PulseRules.Day(today.AddDays(-29));
            var paths = (await db.GetAllAsync<PathDay>()).Where(row => string.CompareOrdinal(row.Day, cutoff) >= 0);
            TopPaths = PulseRules.TopPaths(paths, 10);
            CountsVisitors = PulsePlugin.Context.Settings.Get<PulseSettings>().CountUniqueVisitors;
            return Page();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
