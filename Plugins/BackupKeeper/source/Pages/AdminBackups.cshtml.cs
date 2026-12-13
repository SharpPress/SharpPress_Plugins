using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace BackupKeeper.Pages
{
    public class AdminBackupsModel : PageModel
    {
        private readonly IUserService _users;

        public AdminBackupsModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => BackupKeeperPlugin.Context!.Translations;
        private IPluginDatabase Db => BackupKeeperPlugin.Context!.Database;

        public IReadOnlyList<(string Name, long Bytes, DateTime WrittenUtc)> Files { get; private set; } = Array.Empty<(string, long, DateTime)>();
        public IReadOnlyList<BackupRun> Runs { get; private set; } = Array.Empty<BackupRun>();
        public int Hour { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostRunAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var run = await BackupKeeperPlugin.RunAsync(automatic: false);
            if (run.Succeeded)
                Flash = T.Get("backupkeeper.admin.created", new { name = Isolate(run.FileName) });
            else
                FlashError = T.Get("backupkeeper.admin.failed", new { message = Isolate(run.Message) });
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(string name)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var path = BackupKeeperPlugin.Service?.PathFor(name);
            if (path != null && System.IO.File.Exists(path))
            {
                System.IO.File.Delete(path);
                Flash = T["backupkeeper.admin.deleted"];
            }

            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Files = (BackupKeeperPlugin.Service?.Files() ?? Array.Empty<System.IO.FileInfo>())
                .OrderByDescending(file => file.Name, StringComparer.Ordinal)
                .Select(file => (file.Name, file.Length, file.LastWriteTimeUtc))
                .ToList();
            Runs = (await Db.GetAllAsync<BackupRun>()).OrderByDescending(run => run.RunAt).Take(10).ToList();
            Hour = BackupKeeperPlugin.Context!.Settings.Get<BackupSettings>().HourUtc;
        }

        private static string Isolate(string value) => "⁦" + value + "⁩";

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
