using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace TranslationMap
{
    public class TranslationPlugin : IPlugin
    {
        private const string SiteToolsIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.8-.7-.7-2.8z\"/></svg>";

        private const string GlobeIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M3 12h18\"/><path d=\"M12 3c2.8 3.2 2.8 14.8 0 18\"/><path d=\"M12 3c-2.8 3.2-2.8 14.8 0 18\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "TranslationMap";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(TranslationPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "translations.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<TranslationLink>();
                await db.CreateIndexAsync<TranslationLink>(nameof(TranslationLink.PostId), unique: true);
            });

            context.Settings.Expose<TranslationSettings>("translations.settings.title");

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var posts = context.ServiceProvider.GetRequiredService<IPostService>();
            context.Filters.AddShortcode("translations", shortcode =>
            {
                var slug = shortcode.Attributes.TryGetValue("post", out var value) ? value : string.Empty;
                var post = posts.GetPostBySlugAsync(slug).GetAwaiter().GetResult();
                if (post == null || post.Status != PostStatus.Published)
                    return string.Empty;

                var links = LoadLinks(db);
                var group = TranslationRules.GroupOf(post.Id, links);
                if (group.Count < 2)
                    return string.Empty;

                var pattern = context.Settings.Get<TranslationSettings>().PostPattern;
                var builder = new StringBuilder("<nav class=\"tm-list\" aria-label=\"")
                    .Append(WebUtility.HtmlEncode(context.Translations["translations.public.label"]))
                    .Append("\"><ul>");
                foreach (var memberId in group)
                {
                    var member = posts.GetPostByIdAsync(memberId).GetAwaiter().GetResult();
                    if (member == null || member.Status != PostStatus.Published)
                        continue;

                    var language = links.TryGetValue(memberId, out var link) && link.Language.Length > 0 ? link.Language : "—";
                    var current = memberId == post.Id ? " aria-current=\"page\"" : string.Empty;
                    builder.Append("<li><span class=\"tm-lang\">").Append(WebUtility.HtmlEncode(language.ToUpperInvariant())).Append("</span> ")
                        .Append("<a dir=\"ltr\" href=\"").Append(WebUtility.HtmlEncode(TranslationRules.PostPath(member, pattern))).Append("\"").Append(current).Append('>')
                        .Append(WebUtility.HtmlEncode(member.Title)).Append("</a></li>");
                }

                builder.Append("</ul></nav>");
                return builder.ToString();
            });

            context.RegisterAdminMenuGroup("site-tools", "adminmenu.siteTools", SiteToolsIcon, 40);
            context.RegisterAdminMenuItem("translations.menu", GlobeIcon, "/admin/translations", 22, "site-tools");

            context.Logger.Log("TranslationMap: place [translations post=\"your-post-slug\"] in a post to list its translations.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }

        public static Dictionary<int, TranslationLink> LoadLinks(IPluginDatabase db)
            => db.GetAllAsync<TranslationLink>().GetAwaiter().GetResult().ToDictionary(link => link.PostId);
    }
}
