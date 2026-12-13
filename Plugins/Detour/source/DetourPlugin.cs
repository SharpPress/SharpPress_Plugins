using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace Detour
{
    public class DetourPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string RedirectIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 7h8a4 4 0 0 1 4 4v7\"/><path d=\"M13.5 15.5 16 18l2.5-2.5\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "Detour";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(DetourPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "detour.description";

        public static RedirectStore? Store { get; private set; }

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<Redirect>();
                await db.CreateIndexAsync<Redirect>(nameof(Redirect.SourcePath), unique: true);
                await db.CreateTableAsync<PostPath>();
                await db.CreateIndexAsync<PostPath>(nameof(PostPath.PostId), unique: true);
            });

            context.Settings.Expose<DetourSettings>("detour.settings.title");
            var store = new RedirectStore(db, () => DateTime.UtcNow);
            Store = store;
            await store.LoadAsync();

            var posts = context.ServiceProvider.GetRequiredService<IPostService>();
            foreach (var post in await posts.GetAllPostsAsync())
                await store.SyncPostAsync(post, context.Settings.Get<DetourSettings>());

            context.Events.On<PostCreatedEvent>(async evt => await store.SyncPostAsync(evt.Post, context.Settings.Get<DetourSettings>()));
            context.Events.On<PostUpdatedEvent>(async evt => await store.SyncPostAsync(evt.Post, context.Settings.Get<DetourSettings>()));

            context.UseMiddleware(RedirectAsync, -100);

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("detour.menu", RedirectIcon, "/admin/detour", 17, "site-tools");
            context.Logger.Log("Detour: redirects are active.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Store = null;
            return Task.CompletedTask;
        }

        private static async Task RedirectAsync(HttpContext http, Func<Task> next)
        {
            var store = Store;
            if (store != null && (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)))
            {
                var redirect = store.Find(http.Request.Path.Value ?? "/");
                if (redirect != null)
                {
                    await store.RecordHitAsync(redirect);
                    var target = redirect.TargetUrl + http.Request.QueryString.Value;
                    http.Response.Redirect(target, permanent: redirect.StatusCode == 301);
                    return;
                }
            }

            await next();
        }
    }
}
