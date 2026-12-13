using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace Newsletter
{
    public class NewsletterPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string MailIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"5\" width=\"18\" height=\"14\" rx=\"2\"/><path d=\"M3.5 6.5 12 13l8.5-6.5\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "Newsletter";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(NewsletterPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "newsletter.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<Subscriber>();
                await db.CreateIndexAsync<Subscriber>(nameof(Subscriber.Email), unique: true);
                await db.CreateIndexAsync<Subscriber>(nameof(Subscriber.Token), unique: true);
            });

            context.Settings.Expose<NewsletterSettings>("newsletter.settings.title");

            var service = new SubscriptionService(db, () => DateTime.UtcNow);
            new NewsletterEndpoints(context, service).Map();

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context.Filters.AddShortcode("newsletter", _ => NewsletterEndpoints.Form(context.Translations, accessor.HttpContext));

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("newsletter.menu", MailIcon, "/admin/newsletter", 16, "site-tools");
            context.RegisterDashboardWidget("newsletter.dashboard.title", DashboardAsync, 26);

            context.Logger.Log("Newsletter: place [newsletter] in a page to collect subscribers.");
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
            var confirmed = (await context.Database.WhereAsync<Subscriber>(item => item.ConfirmedAt != null)).Count;
            var text = WebUtility.HtmlEncode(context.Translations.Get("newsletter.dashboard.count", new { count = confirmed }));
            return $"<p><a href=\"/admin/newsletter\">{text}</a></p>";
        }
    }
}
