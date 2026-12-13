using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace Replies
{
    public class RepliesPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string CommentIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 5h11a1 1 0 0 1 1 1v7a1 1 0 0 1-1 1H9l-4 3v-3H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z\"/><rect x=\"13\" y=\"11\" width=\"8\" height=\"7\" rx=\"1\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static CommentService? Service { get; private set; }

        public string Name => "Replies";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(RepliesPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "replies.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<Comment>();
                await db.CreateIndexAsync<Comment>(nameof(Comment.PostId));
            });

            context.Settings.Expose<RepliesSettings>("replies.settings.title");

            var service = new CommentService(db);
            Service = service;
            new RepliesEndpoints(context, service, new RateLimiter(() => DateTime.UtcNow)).Map();

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var posts = context.ServiceProvider.GetRequiredService<IPostService>();
            var users = context.ServiceProvider.GetRequiredService<IUserService>();
            context.Filters.AddShortcode("replies", shortcode =>
            {
                var slug = shortcode.Attributes.TryGetValue("post", out var value) ? value : string.Empty;
                var post = posts.GetPostBySlugAsync(slug).GetAwaiter().GetResult();
                if (post == null || post.Status != PostStatus.Published)
                    return string.Empty;

                var http = accessor.HttpContext;
                var signedIn = http == null ? null : users.GetUserAsync(http.User).GetAwaiter().GetResult();
                var approved = service.ApprovedForPostAsync(post.Id).GetAwaiter().GetResult();
                return RepliesEndpoints.Render(context.Translations, http, post.Id, approved, signedIn?.Username);
            });

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("replies.menu", CommentIcon, "/admin/replies", 21, "site-tools");
            context.RegisterDashboardWidget("replies.dashboard.title", DashboardAsync, 29);

            context.Logger.Log("Replies: place [replies post=\"your-post-slug\"] in a post to show its comments.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            return Task.CompletedTask;
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var pending = (await context.Database.WhereAsync<Comment>(comment => comment.Status == CommentStatus.Pending)).Count;
            var text = WebUtility.HtmlEncode(context.Translations.Get("replies.dashboard.count", new { count = pending }));
            return $"<p><a href=\"/admin/replies?status=pending\">{text}</a></p>";
        }
    }
}
