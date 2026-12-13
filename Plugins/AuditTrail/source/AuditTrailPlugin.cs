using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace AuditTrail
{
    public class AuditTrailPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string ShieldIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M12 3l7 3v5c0 4.5-3 8.3-7 10-4-1.7-7-5.5-7-10V6z\"/><path d=\"M9 12l2 2 4-4\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "AuditTrail";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(AuditTrailPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "audit.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<AuditEntry>();
                await db.CreateIndexAsync<AuditEntry>(nameof(AuditEntry.At));
            });

            context.Settings.Expose<AuditSettings>("audit.settings.title");

            context.Events.On<UserLoggedInEvent>(evt => Record(db, evt.User.Username, "login", evt.User.Username, string.Empty, evt.IpAddress));
            context.Events.On<FailedLoginAttemptEvent>(evt => Record(db, evt.Username, "login.failed", evt.Username, string.Empty, evt.IpAddress));
            context.Events.On<UserRoleChangedEvent>(evt => Record(db, evt.ChangedBy, "role.changed", evt.User.Username, $"{evt.OldRole} → {evt.NewRole}", string.Empty));
            context.Events.On<UserBannedEvent>(evt => Record(db, evt.BannedBy, "user.banned", evt.User.Username, string.Empty, string.Empty));
            context.Events.On<UserLockedEvent>(evt => Record(db, evt.LockedBy, "user.locked", evt.User.Username, $"{evt.LockDurationMinutes} min", string.Empty));
            context.Events.On<UserDeletedEvent>(evt => Record(db, evt.DeletedBy, "user.deleted", evt.User.Username, string.Empty, string.Empty));
            context.Events.On<PasswordChangedEvent>(evt => Record(db, evt.User.Username, "password.changed", evt.User.Username, string.Empty, string.Empty));
            context.Events.On<PluginEnabledEvent>(evt => Record(db, "admin", "plugin.enabled", evt.Plugin.Name, string.Empty, string.Empty));
            context.Events.On<PluginDisabledEvent>(evt => Record(db, "admin", "plugin.disabled", evt.PluginName, string.Empty, string.Empty));
            context.Events.On<SettingsUpdatedEvent>(evt => Record(db, evt.UpdatedBy, "settings.updated", "site settings", string.Empty, string.Empty));
            context.Events.On<PostDeletedEvent>(evt => Record(db, "admin", "post.deleted", evt.Post.Title, string.Empty, string.Empty));

            context.Scheduler.DailyAt("audit-prune", new TimeOnly(4, 30), async _ => await PruneAsync(db, context.Settings.Get<AuditSettings>().RetentionDays));

            new AuditEndpoints(context, db).Map();

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("audit.menu", ShieldIcon, "/admin/audit", 23, "site-tools");
            context.RegisterDashboardWidget("audit.dashboard.title", DashboardAsync, 30);

            context.Logger.Log("AuditTrail: sign-ins, role changes, bans and plugin changes are recorded.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }

        private static async Task Record(IPluginDatabase db, string actor, string action, string target, string detail, string ip)
        {
            await db.SaveAsync(new AuditEntry
            {
                At = DateTime.UtcNow,
                Actor = Trim(actor, 60),
                Action = action,
                Target = Trim(target, 200),
                Detail = Trim(detail, 500),
                Ip = Trim(ip, 45)
            });
        }

        private static string Trim(string? value, int max)
        {
            var text = value ?? string.Empty;
            return text.Length > max ? text[..max] : text;
        }

        private static async Task PruneAsync(IPluginDatabase db, int retentionDays)
        {
            var cutoff = AuditRules.CutoffUtc(DateTime.UtcNow, retentionDays);
            if (cutoff == null)
                return;

            foreach (var entry in (await db.GetAllAsync<AuditEntry>()).Where(entry => entry.At < cutoff.Value))
                await db.DeleteAsync<AuditEntry>(entry.Id);
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var since = DateTime.UtcNow.AddDays(-1);
            var count = (await context.Database.WhereAsync<AuditEntry>(entry => entry.At >= since)).Count;
            var text = WebUtility.HtmlEncode(context.Translations.Get("audit.dashboard.count", new { count }));
            return $"<p><a href=\"/admin/audit\">{text}</a></p>";
        }
    }
}
