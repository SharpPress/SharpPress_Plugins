using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace Forum
{
    public class ForumPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 5h11a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H8l-4 3z\"/><path d=\"M19 9a1 1 0 0 1 1 1v9l-3.500-3H11\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static ForumService? Service { get; private set; }

        private string _site = string.Empty;

        public string Name => "Forum";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ForumPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "forum.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<ForumBoard>();
                await db.CreateTableAsync<ForumTopic>();
                await db.CreateTableAsync<ForumPost>();
                await db.CreateTableAsync<ForumReport>();
                await db.CreateTableAsync<ForumMute>();
                await db.CreateTableAsync<ForumWatch>();
                await db.CreateIndexAsync<ForumBoard>(nameof(ForumBoard.Slug), unique: true);
                await db.CreateIndexAsync<ForumTopic>(nameof(ForumTopic.BoardId));
                await db.CreateIndexAsync<ForumPost>(nameof(ForumPost.TopicId));
                await db.CreateIndexAsync<ForumPost>(nameof(ForumPost.Author));
                await db.CreateIndexAsync<ForumPost>(nameof(ForumPost.Waiting));
                await db.CreateIndexAsync<ForumReport>(nameof(ForumReport.PostId));
                await db.CreateIndexAsync<ForumMute>(nameof(ForumMute.Username));
                await db.CreateIndexAsync<ForumWatch>(nameof(ForumWatch.TopicId));
            });
            context.Settings.Expose<ForumSettings>("forum.settings.heading");

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var forum = new ForumService(db, () => context.Settings.Get<ForumSettings>(), notice => NotifyAsync(context, accessor.HttpContext, notice), () => DateTime.UtcNow);
            Service = forum;
            new ForumPages(context, forum).Map();
            context.Templates.OnApply(template => forum.ImportAsync(template.Data, template.User));

            context.Plugins.Handle("site.search", async payload => await FindAsync(context, forum, payload));
            context.Events.On<UserDeletedEvent>(deleted => forum.ForgetAsync(deleted.User.Username));
            context.Filters.Add<List<string>>(FilterKeys.SitemapUrls, list =>
            {
                list.AddRange(SitemapAsync(forum).GetAwaiter().GetResult());
                return list;
            });
            context.RegisterAdminMenuItem("forum.title", Icon, "/admin/forum", 23);
            context.RegisterDashboardWidget("forum.title", async () => $"<p><a href=\"{ForumPages.Url}/moderate\" hx-boost=\"false\">{WebUtility.HtmlEncode(context.Translations.Get("forum.dashboard", new { count = await forum.OpenWorkAsync() }))}</a></p>", 22);
        }

        private static async Task<IReadOnlyList<string>> SitemapAsync(ForumService forum)
        {
            var urls = new List<string> { ForumPages.Url };
            foreach (var board in await forum.BoardsAsync(null))
            {
                urls.Add(ForumPages.BoardUrl(board));
                urls.AddRange((await forum.TopicsAsync(board, null)).Take(2000).Select(topic => ForumPages.TopicUrl(topic)));
            }

            return urls;
        }

        private static async Task<object?> FindAsync(IPluginContext context, ForumService forum, object? payload)
        {
            var ask = payload == null ? default : JsonSerializer.SerializeToElement(payload);
            if (ask.ValueKind != JsonValueKind.Object || !ask.TryGetProperty("query", out var query) || query.GetString() is not { Length: > 0 } text)
                return null;
            var limit = ask.TryGetProperty("limit", out var wanted) && wanted.TryGetInt32(out var number) ? Math.Clamp(number, 1, 12) : 5;
            var found = await forum.SearchAsync(text, null, limit);
            var t = context.Translations;
            return found.Count == 0 ? null : new
            {
                label = t["forum.title"],
                order = 25,
                more = $"{ForumPages.Url}/search?q={Uri.EscapeDataString(text)}",
                items = found.Select(pair => new
                {
                    title = pair.Topic.Title,
                    url = pair.Post == null ? ForumPages.TopicUrl(pair.Topic) : ForumPages.PostUrl(pair.Topic, pair.Post.Id),
                    image = string.Empty,
                    detail = t.Plural("forum.replies", pair.Topic.Replies, new { count = t.Number(pair.Topic.Replies) })
                }).ToList()
            };
        }

        private async Task NotifyAsync(IPluginContext context, HttpContext? http, ForumNotice notice)
        {
            if (http != null)
                _site = context.Pages.SiteUrl(http).TrimEnd('/');
            var t = context.Translations;
            var (kind, topic, post, reason) = notice;
            var link = _site + ForumPages.PostUrl(topic, post.Id);
            if (kind is "report" or "waiting" or "topic")
            {
                try
                {
                    await context.Plugins.BroadcastAsync("site.alert", new
                    {
                        kind = "forum",
                        title = t["forum.alert." + kind],
                        lines = new[] { topic.Title, post.Author, reason, PostText.Excerpt(post.Body, 300) }.Where(line => line.Length > 0).ToArray(),
                        url = kind == "topic" ? link : $"{_site}{ForumPages.Url}/moderate"
                    });
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    context.Logger.LogWarning($"Forum: an alert was not passed on: {ex.Message}");
                }
            }

            if (kind != "reply" || !context.Settings.Get<ForumSettings>().MailReplies || Service is not { } forum || context.ServiceProvider.GetService<IEmailService>() is not { } email)
                return;
            var readers = await forum.TakeReadersAsync(topic.Id, post.Author);
            if (readers.Count == 0)
                return;
            var subject = t.Get("forum.mail.subject", new { title = topic.Title });
            var body = MailBody(t, topic, post, link);
            _ = Task.Run(async () =>
            {
                using var scope = context.ScopeFactory.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<IUserService>();
                foreach (var name in readers)
                {
                    try
                    {
                        if (await users.GetUserByUsername(name) is { Email.Length: > 0 } reader && await forum.TopicAsync(topic.Id, reader) != null)
                            await email.SendAsync(reader.Email, subject, body, true).WaitAsync(TimeSpan.FromSeconds(10));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        context.Logger.LogWarning($"Forum: an email was not sent: {ex.Message}");
                    }
                }
            });
        }

        public static string MailBody(ITranslator t, ForumTopic topic, ForumPost post, string link)
        {
            static string E(string value) => WebUtility.HtmlEncode(value);
            return $"<div dir=\"{(t.IsRightToLeft ? "rtl" : "ltr")}\" style=\"font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;\"><p>{E(t.Get("forum.mail.body", new { name = post.Author, title = topic.Title }))}</p><p dir=\"auto\" style=\"padding:14px;border:1px solid #dddddd;border-radius:6px;\">{E(PostText.Excerpt(post.Body, 500))}</p><p><a href=\"{E(link)}\">{E(t["forum.mail.open"])}</a></p><p style=\"color:#666666;font-size:13px;\">{E(t["forum.mail.stop"])}</p></div>";
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            return Task.CompletedTask;
        }
    }
}
