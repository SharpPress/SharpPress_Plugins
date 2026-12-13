using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace BackupKeeper
{
    public class BackupKeeperPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string ArchiveIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"4\" width=\"18\" height=\"5\" rx=\"1\"/><path d=\"M5 9v9a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V9\"/><path d=\"M10 13h4\"/></svg>";

        private static readonly SemaphoreSlim Gate = new(1, 1);

        public static IPluginContext? Context { get; private set; }
        public static BackupService? Service { get; private set; }

        public string Name => "BackupKeeper";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(BackupKeeperPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "backupkeeper.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, () => db.CreateTableAsync<BackupRun>());

            context.Settings.Expose<BackupSettings>("backupkeeper.settings.title");

            Service = new BackupService(context.DataDirectory);

            context.Scheduler.Every("backupkeeper-check", TimeSpan.FromHours(1), async _ =>
            {
                var settings = context.Settings.Get<BackupSettings>();
                var runs = await db.WhereAsync<BackupRun>(run => run.Succeeded);
                var last = runs.Count == 0 ? (DateTime?)null : runs.Max(run => run.RunAt);
                if (BackupRules.IsDue(DateTime.UtcNow, settings.HourUtc, last))
                    await RunAsync(automatic: true);
            });

            context.MapRoute("GET", "/admin/backups/download", DownloadAsync, new PluginRouteOptions { RequiredRole = SharpPress.Models.UserRole.Admin });

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("backupkeeper.menu", ArchiveIcon, "/admin/backups", 19, "site-tools");
            context.RegisterDashboardWidget("backupkeeper.dashboard.title", DashboardAsync, 27);

            context.Logger.Log("BackupKeeper: database backups run daily at the hour set in the settings.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            return Task.CompletedTask;
        }

        public static async Task<BackupRun> RunAsync(bool automatic)
        {
            var context = Context!;
            var db = context.Database;
            await Gate.WaitAsync();
            try
            {
                var run = new BackupRun { RunAt = DateTime.UtcNow, Automatic = automatic };
                try
                {
                    var configFile = BackupService.FindConfigFile(AppContext.BaseDirectory);
                    var database = configFile == null ? null : BackupRules.ParseDatabase(await File.ReadAllTextAsync(configFile));
                    if (database == null)
                        throw new InvalidOperationException("The database settings of the site could not be read.");

                    var settings = context.Settings.Get<BackupSettings>();
                    var result = await Service!.CreateAsync(database, settings.DumpProgram, DateTime.UtcNow, settings.KeepCount);
                    run.Succeeded = true;
                    run.FileName = result.FileName;
                    run.Bytes = result.Bytes;
                    run.Message = string.Empty;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || ex is TimeoutException)
                {
                    run.Succeeded = false;
                    run.Message = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                    context.Logger.LogWarning("BackupKeeper: the backup failed: " + run.Message);
                }

                await db.SaveAsync(run);
                return run;
            }
            finally
            {
                Gate.Release();
            }
        }

        private static async Task DownloadAsync(HttpContext http)
        {
            var path = Service?.PathFor(http.Request.Query["name"].ToString());
            if (path == null || !File.Exists(path))
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            http.Response.ContentType = "application/gzip";
            http.Response.Headers.ContentDisposition = "attachment; filename=\"" + Path.GetFileName(path) + "\"";
            await http.Response.SendFileAsync(path);
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var runs = await context.Database.GetAllAsync<BackupRun>();
            var last = runs.OrderByDescending(run => run.RunAt).FirstOrDefault();
            var text = last == null
                ? context.Translations["backupkeeper.dashboard.never"]
                : context.Translations.Get(last.Succeeded ? "backupkeeper.dashboard.ok" : "backupkeeper.dashboard.failed", new { when = SharpPress.Localization.SiteTime.ToSite(last.RunAt).ToString("g", System.Globalization.CultureInfo.InvariantCulture) });
            return $"<p><a href=\"/admin/backups\">{System.Net.WebUtility.HtmlEncode(text)}</a></p>";
        }
    }
}
