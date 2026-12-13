using System.Security.Cryptography;
using System.Net;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace Pulse
{
    public class PulsePlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string ChartIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 20h16\"/><rect x=\"5\" y=\"12\" width=\"3\" height=\"6\" rx=\"0.5\"/><rect x=\"10.5\" y=\"8\" width=\"3\" height=\"10\" rx=\"0.5\"/><rect x=\"16\" y=\"4.5\" width=\"3\" height=\"13.5\" rx=\"0.5\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static PulseCollector? Collector { get; private set; }
        public static string? Secret { get; private set; }

        public string Name => "Pulse";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(PulsePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "pulse.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<DailyTotal>();
                await db.CreateIndexAsync<DailyTotal>(nameof(DailyTotal.Day), unique: true);
                await db.CreateTableAsync<PathDay>();
                await db.CreateIndexAsync<PathDay>(nameof(PathDay.Day));
                await db.CreateTableAsync<VisitorDay>();
                await db.CreateIndexAsync<VisitorDay>(nameof(VisitorDay.Day));
                await db.CreateTableAsync<PulseSecret>();
            });

            context.Settings.Expose<PulseSettings>("pulse.settings.title");

            var secret = (await db.GetAllAsync<PulseSecret>()).FirstOrDefault();
            if (secret == null)
            {
                secret = new PulseSecret { Value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
                await db.SaveAsync(secret);
            }

            Secret = secret.Value;
            Collector = new PulseCollector();

            context.UseMiddleware(RecordAsync, 1000);

            context.Scheduler.Every("pulse-flush", TimeSpan.FromMinutes(1), async _ =>
            {
                await Collector!.FlushAsync(db, context.Settings.Get<PulseSettings>().CountUniqueVisitors);
            });

            context.Scheduler.DailyAt("pulse-prune", new TimeOnly(4, 15), async _ => await PruneAsync(db, context.Settings.Get<PulseSettings>().KeepDays));

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("pulse.menu", ChartIcon, "/admin/pulse", 18, "site-tools");
            context.RegisterDashboardWidget("pulse.dashboard.title", DashboardAsync, 24);

            context.Logger.Log("Pulse: counting page views. Visitors are stored only as salted daily hashes.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Collector = null;
            Secret = null;
            return Task.CompletedTask;
        }

        private static async Task RecordAsync(HttpContext http, Func<Task> next)
        {
            await next();

            var collector = Collector;
            var secret = Secret;
            if (collector == null || string.IsNullOrEmpty(secret))
                return;

            var path = http.Items.TryGetValue("OriginalPath", out var original) && original is string originalPath ? originalPath : http.Request.Path.Value ?? "/";
            if (!PulseRules.ShouldCount(http.Request.Method, path, http.Response.StatusCode, http.Response.ContentType))
                return;

            var day = PulseRules.Day(DateTime.UtcNow);
            var countUnique = Context!.Settings.Get<PulseSettings>().CountUniqueVisitors;
            var visitor = countUnique
                ? PulseRules.VisitorHash(secret, day, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString())
                : string.Empty;
            collector.Add(new PulseCollector.Hit(day, PulseRules.NormalizePath(path), visitor));
        }

        private static async Task PruneAsync(SharpPress.Plugins.IPluginDatabase db, int keepDays)
        {
            var cutoff = PulseRules.CutoffDay(DateTime.UtcNow, keepDays);
            if (cutoff == null)
                return;

            foreach (var row in (await db.GetAllAsync<PathDay>()).Where(item => string.CompareOrdinal(item.Day, cutoff) < 0))
                await db.DeleteAsync<PathDay>(row.Id);
            foreach (var row in (await db.GetAllAsync<VisitorDay>()).Where(item => string.CompareOrdinal(item.Day, cutoff) < 0))
                await db.DeleteAsync<VisitorDay>(row.Id);
            foreach (var row in (await db.GetAllAsync<DailyTotal>()).Where(item => string.CompareOrdinal(item.Day, cutoff) < 0))
                await db.DeleteAsync<DailyTotal>(row.Id);
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var today = PulseRules.Day(DateTime.UtcNow);
            var row = await context.Database.FindAsync<DailyTotal>(item => item.Day == today);
            var views = row?.Views ?? 0;
            var visitors = row?.Visitors ?? 0;
            var text = System.Net.WebUtility.HtmlEncode(context.Translations.Get("pulse.dashboard.today", new { views, visitors }));
            return $"<p><a href=\"/admin/pulse\">{text}</a></p>";
        }
    }
}
