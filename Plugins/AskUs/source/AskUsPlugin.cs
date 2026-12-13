using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace AskUs
{
    public class AskUsPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string MailIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 5h16a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1h-8l-5 4v-4H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z\"/><circle cx=\"8.5\" cy=\"11\" r=\"1\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"12\" cy=\"11\" r=\"1\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"15.5\" cy=\"11\" r=\"1\" fill=\"currentColor\" stroke=\"none\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "AskUs";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(AskUsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "askus.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, () => db.CreateTableAsync<ContactMessage>());
            await db.MigrateAsync(2, () => db.CreateIndexAsync<ContactMessage>(nameof(ContactMessage.IsRead)));

            context.Settings.Expose<AskUsSettings>("askus.settings.title");

            new ContactEndpoints(context, new RateLimiter(() => DateTime.UtcNow)).Map();

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context.Filters.AddShortcode("contact", _ => ContactEndpoints.Form(context.Translations, accessor.HttpContext));

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("askus.menu", MailIcon, "/admin/askus", 15, "site-tools");
            context.RegisterDashboardWidget("askus.dashboard.title", DashboardAsync, 25);

            context.Logger.Log("AskUs: place [contact] in a page to show the form.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var unread = (await context.Database.WhereAsync<ContactMessage>(message => !message.IsRead)).Count;
            var text = WebUtility.HtmlEncode(context.Translations.Get("askus.dashboard.unread", new { count = unread }));
            return $"<p><a href=\"/admin/askus?status=unread\">{text}</a></p>";
        }
    }
}
