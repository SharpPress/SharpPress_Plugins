using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace LinkWatch
{
    public class LinkWatchPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string LinkIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1\"/><path d=\"M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1\"/></svg>";

        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 });

        public static IPluginContext? Context { get; private set; }
        public static bool Running { get; private set; }
        public static DateTime? LastFinishedUtc { get; private set; }
        public static int LastChecked { get; private set; }

        public string Name => "LinkWatch";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(LinkWatchPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "linkwatch.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, () => db.CreateTableAsync<LinkCheck>());

            context.Settings.Expose<LinkWatchSettings>("linkwatch.settings.title");

            context.Scheduler.Every("linkwatch-weekly", TimeSpan.FromDays(7), async _ => await RunAsync());

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("linkwatch.menu", LinkIcon, "/admin/linkwatch", 20, "site-tools");
            context.RegisterDashboardWidget("linkwatch.dashboard.title", DashboardAsync, 28);

            context.Logger.Log("LinkWatch: links in published posts are checked every week.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }

        public static bool StartInBackground()
        {
            if (Running)
                return false;

            _ = Task.Run(RunAsync);
            return true;
        }

        public static async Task<int> RunAsync()
        {
            if (!await Gate.WaitAsync(0))
                return -1;

            Running = true;
            try
            {
                var context = Context!;
                var settings = context.Settings.Get<LinkWatchSettings>();
                var timeout = TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 2, 60));
                var posts = context.ServiceProvider.GetRequiredService<IPostService>();
                var service = new LinkWatchService(
                    context.Database,
                    async () => (await posts.GetPublishedPostsAsync()).Cast<Post>().ToList(),
                    url => LinkChecker.CheckAsync(Http, url, timeout),
                    () => DateTime.UtcNow);

                LastChecked = await service.RunAsync(settings.Parallel);
                LastFinishedUtc = DateTime.UtcNow;
                return LastChecked;
            }
            finally
            {
                Running = false;
                Gate.Release();
            }
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var broken = (await context.Database.WhereAsync<LinkCheck>(link => link.Broken)).Count;
            var text = System.Net.WebUtility.HtmlEncode(context.Translations.Get("linkwatch.dashboard.count", new { count = broken }));
            return $"<p><a href=\"/admin/linkwatch\">{text}</a></p>";
        }
    }
}
