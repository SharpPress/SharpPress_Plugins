using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Forum
{
    public sealed class ForumPages
    {
        public const string Url = "/forum";
        private const int TopicsPerPage = 30;

        private const string Style = """
            <style>
            .fo{--fo-accent:var(--accent,var(--site-accent,#2f5f98));--fo-line:var(--border,color-mix(in srgb,currentColor 18%,transparent));--fo-soft:color-mix(in srgb,currentColor 6%,transparent);box-sizing:border-box;width:min(100%,62rem);margin:0 auto;padding:24px 16px 48px;display:grid;gap:20px}
            .fo *{box-sizing:border-box}
            .fo :is(h1,h2,h3,p,ul,ol,blockquote,pre){margin:0}
            .fo-crumbs{display:flex;flex-wrap:wrap;gap:4px 10px;font-size:.92rem}
            .fo-crumbs>*+*::before{content:"/";margin-inline-end:10px;opacity:.5}
            .fo-head{display:flex;flex-wrap:wrap;gap:12px;align-items:center;justify-content:space-between}
            .fo-tools{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
            .fo-list{padding:0;list-style:none;border:1px solid var(--fo-line);border-radius:var(--radius,10px);background:var(--surface,transparent);overflow:hidden}
            .fo-list>li{display:grid;grid-template-columns:minmax(0,1fr) auto minmax(0,15rem);gap:4px 20px;align-items:center;padding:14px 18px;border-block-start:1px solid var(--fo-line)}
            .fo-list>li:first-child{border-block-start:0}
            .fo-name{font-weight:650;overflow-wrap:anywhere}
            .fo-muted{font-size:.9rem;opacity:.8;overflow-wrap:anywhere}
            .fo-count{text-align:center;font-size:.9rem;white-space:nowrap}
            .fo-tag{display:inline-block;padding:1px 10px;border:1px solid var(--fo-line);border-radius:999px;font-size:.78rem;font-weight:600;white-space:nowrap}
            .fo-tag-strong{color:var(--fo-accent);border-color:currentColor}
            .fo-posts{padding:0;list-style:none;display:grid;gap:14px}
            .fo-post{border:1px solid var(--fo-line);border-radius:var(--radius,10px);background:var(--surface,transparent);min-width:0;scroll-margin-top:6rem}
            .fo-post:target{border-color:var(--fo-accent)}
            .fo-post>header{display:flex;flex-wrap:wrap;gap:4px 12px;align-items:center;padding:10px 18px;border-block-end:1px solid var(--fo-line);background:var(--fo-soft);border-radius:var(--radius,10px) var(--radius,10px) 0 0}
            .fo-post>header a:last-child{margin-inline-start:auto}
            .fo-post>footer{display:flex;flex-wrap:wrap;gap:4px 16px;align-items:center;padding:0 18px 12px;font-size:.9rem}
            .fo-text{display:grid;gap:12px;padding:16px 18px;line-height:1.75;overflow-wrap:anywhere;min-width:0}
            .fo-text ul{padding-inline-start:1.4rem}
            .fo-text blockquote{padding:8px 14px;border-inline-start:4px solid var(--fo-line);background:var(--fo-soft)}
            .fo-text pre{padding:12px;overflow:auto;background:var(--fo-soft);border-radius:var(--radius-small,8px)}
            .fo-form{display:grid;gap:14px}
            .fo-field{display:grid;gap:6px;min-width:0}
            .fo-field label{font-weight:600}
            .fo :is(input[type=text],input[type=search],input[type=number],select,textarea){width:100%;min-height:44px;padding:10px 12px;font:inherit;color:inherit;background:var(--surface,transparent);border:1px solid var(--fo-line);border-radius:var(--radius-small,8px)}
            .fo textarea{min-height:10rem;resize:vertical;line-height:1.7}
            .fo a.fo-button,.fo button{display:inline-block;min-height:44px;padding:9px 18px;color:var(--on-accent,#fff);background:var(--fo-accent);border:1px solid var(--fo-accent);border-radius:var(--radius-small,8px);font:inherit;font-weight:600;text-decoration:none;cursor:pointer;justify-self:start}
            .fo button.fo-quiet{color:inherit;background:transparent;border-color:var(--fo-line)}
            .fo button.fo-link{min-height:0;padding:0;color:inherit;background:none;border:0;font-weight:400;text-decoration:underline}
            .fo button.fo-danger{color:#fff;background:#b3261e;border-color:#b3261e}
            .fo details>summary{cursor:pointer}
            .fo-box{display:grid;gap:14px;padding:16px 18px;border:1px solid var(--fo-line);border-radius:var(--radius,10px);background:var(--surface,transparent)}
            .fo-inline{display:flex;flex-wrap:wrap;gap:10px;align-items:end}
            .fo-inline .fo-field{flex:1 1 12rem}
            .fo-notice{padding:12px 16px;border:1px solid var(--fo-line);border-inline-start:4px solid var(--fo-accent);border-radius:var(--radius-small,8px)}
            .fo-error{border-inline-start-color:#c62f2f}
            .fo-pages{display:flex;flex-wrap:wrap;gap:6px}
            .fo-pages :is(a,span){min-width:40px;min-height:40px;display:inline-flex;align-items:center;justify-content:center;padding:4px 10px;border:1px solid var(--fo-line);border-radius:var(--radius-small,8px);text-decoration:none}
            .fo-pages [aria-current]{border-color:var(--fo-accent);font-weight:700}
            @media (max-width:640px){.fo-list>li{grid-template-columns:minmax(0,1fr) auto}.fo-list>li>.fo-last{grid-column:1/-1}}
            </style>
            """;

        private static readonly string[] Problems = { "title", "empty", "long", "muted", "tooFast", "waiting", "locked", "missing" };
        private static readonly string[] Notices = { "sent", "waiting", "saved", "reported", "deleted" };

        private readonly IPluginContext _context;
        private readonly ForumService _forum;

        public ForumPages(IPluginContext context, ForumService forum)
        {
            _context = context;
            _forum = forum;
        }

        private ITranslator T => _context.Translations;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static string TopicUrl(ForumTopic topic, int page = 1)
        {
            var slug = PostText.Slug(topic.Title);
            return $"{Url}/topic/{topic.Id}{(slug.Length > 0 ? "/" + Uri.EscapeDataString(slug) : "")}{(page > 1 ? "?page=" + page.ToString(CultureInfo.InvariantCulture) : "")}";
        }

        public static string PostUrl(ForumTopic topic, int postId) => $"{TopicUrl(topic)}?post={postId}#post-{postId}";

        public static string BoardUrl(ForumBoard board) => $"{Url}/{Uri.EscapeDataString(board.Slug)}";

        private string Title => _context.Settings.Get<ForumSettings>().Title.Trim() is { Length: > 0 } title ? title : T["forum.title"];

        private string Name(string username) => username.Length > 0 ? username : T["forum.deletedUser"];

        public void Map()
        {
            _context.MapGet(Url, IndexAsync);
            _context.MapGet(Url + "/search", SearchAsync);
            _context.MapGet(Url + "/moderate", ModerateAsync);
            _context.MapPost(Url + "/moderate", ModeratePostAsync);
            _context.MapGet(Url + "/topic/{id:int}/{name?}", (HttpContext http, int id) => TopicAsync(http, id, null, null));
            _context.MapPost(Url + "/topic/{id:int}/reply", ReplyAsync);
            _context.MapPost(Url + "/topic/{id:int}/watch", WatchAsync);
            _context.MapPost(Url + "/topic/{id:int}/manage", ManageAsync);
            _context.MapGet(Url + "/post/{id:int}/edit", (HttpContext http, int id) => EditAsync(http, id, null, null, null));
            _context.MapPost(Url + "/post/{id:int}/edit", SaveEditAsync);
            _context.MapGet(Url + "/post/{id:int}/report", ReportFormAsync);
            _context.MapPost(Url + "/post/{id:int}/report", ReportAsync);
            _context.MapPost(Url + "/post/{id:int}/delete", DeletePostAsync);
            _context.MapGet(Url + "/{board}", BoardAsync);
            _context.MapGet(Url + "/{board}/new", (HttpContext http, string board) => NewAsync(http, board, string.Empty, string.Empty, null));
            _context.MapPost(Url + "/{board}/new", StartAsync);
            _context.Pages.Share("forum", async http => await SharedAsync(http.Request.PathBase.Value ?? string.Empty));
        }

        private async Task<IReadOnlyDictionary<string, object?>> SharedAsync(string root) => new Dictionary<string, object?>
        {
            ["title"] = Title,
            ["url"] = root + Url,
            ["topics"] = (await _forum.LatestAsync(10)).Select(item => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["title"] = item.Topic.Title,
                ["url"] = root + TopicUrl(item.Topic),
                ["author"] = Name(item.Topic.Author),
                ["lastAuthor"] = Name(item.Topic.LastAuthor),
                ["replies"] = item.Topic.Replies,
                ["repliesText"] = T.Plural("forum.replies", item.Topic.Replies, new { count = T.Number(item.Topic.Replies) }),
                ["board"] = item.Board.Name,
                ["boardUrl"] = root + BoardUrl(item.Board),
                ["date"] = T.Date(item.Topic.LastPostAt, "g")
            }).ToList()
        };

        private static async Task<User?> UserAsync(HttpContext http)
            => http.User.Identity?.IsAuthenticated == true ? await http.RequestServices.GetRequiredService<IUserService>().GetUserAsync(http.User) is { } user && user.Roles != UserRole.Banned ? user : null : null;

        private static string Token(HttpContext http)
        {
            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            return $"<input type=\"hidden\" name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\" />";
        }

        private Task WriteAsync(HttpContext http, string title, string body, string? canonical = null, string? description = null, int status = StatusCodes.Status200OK, IReadOnlyList<PageLink>? crumbs = null, IReadOnlyList<object>? data = null)
        {
            if (http.User.Identity?.IsAuthenticated == true)
                http.Response.Headers.CacheControl = "private, no-store";
            var notice = string.Empty;
            var done = http.Request.Query["done"].ToString();
            if (Notices.Contains(done))
                notice = $"<p class=\"fo-notice\" role=\"status\">{E(T["forum.done." + done])}</p>";
            var problem = http.Request.Query["problem"].ToString();
            if (Problems.Contains(problem))
                notice += Problem(problem);
            return _context.Pages.WritePageAsync(http, new PluginPage
            {
                Title = title,
                Body = Style + $"<div class=\"fo\">{Crumbs(http, crumbs)}{notice}{body}</div>",
                StatusCode = status,
                BodyClass = "forum-page",
                CanonicalPath = canonical,
                Description = description,
                Robots = canonical == null ? "noindex,follow" : null,
                Breadcrumbs = crumbs ?? Array.Empty<PageLink>(),
                StructuredData = data ?? Array.Empty<object>()
            });
        }

        private string Problem(string problem) => $"<p class=\"fo-notice fo-error\" role=\"alert\">{E(T["forum.problem." + problem])}</p>";

        private string Crumbs(HttpContext http, IReadOnlyList<PageLink>? crumbs)
            => crumbs is not { Count: > 0 } ? string.Empty : $"<nav class=\"fo-crumbs\" aria-label=\"{E(T["forum.crumbs"])}\">{string.Concat(crumbs.Select(crumb => $"<a href=\"{E(http.Request.PathBase + crumb.Url)}\"><bdi>{E(crumb.Label)}</bdi></a>"))}</nav>";

        private static string SignInUrl(HttpContext http, string back) => $"{http.Request.PathBase}/login?returnUrl={Uri.EscapeDataString(http.Request.PathBase + back)}";

        private Task MissingAsync(HttpContext http)
            => WriteAsync(http, Title, $"<h1>{E(Title)}</h1><p>{E(T["forum.problem.missing"])}</p>", status: StatusCodes.Status404NotFound, crumbs: new[] { new PageLink(Title, Url) });

        private string SearchBox(HttpContext http, string query = "")
            => $"<form method=\"get\" action=\"{E(http.Request.PathBase + Url)}/search\" role=\"search\" class=\"fo-inline\"><div class=\"fo-field\"><input type=\"search\" name=\"q\" value=\"{E(query)}\" maxlength=\"100\" dir=\"auto\" aria-label=\"{E(T["forum.search.label"])}\" placeholder=\"{E(T["forum.search.label"])}\" /></div><button type=\"submit\" class=\"fo-quiet\">{E(T["forum.search.button"])}</button></form>";

        private async Task IndexAsync(HttpContext http)
        {
            var user = await UserAsync(http);
            var root = http.Request.PathBase.Value ?? string.Empty;
            var html = new StringBuilder($"<div class=\"fo-head\"><h1>{E(Title)}</h1><div class=\"fo-tools\">");
            if (ForumService.IsStaff(user))
                html.Append($"<a class=\"fo-button\" href=\"{E(root + Url)}/moderate\">{E(T.Get("forum.moderate.link", new { count = T.Number(await _forum.OpenWorkAsync()) }))}</a>");
            if (user == null)
                html.Append($"<a class=\"fo-button\" href=\"{E(SignInUrl(http, Url))}\">{E(T["forum.signIn"])}</a>");
            html.Append("</div></div>").Append(SearchBox(http));
            var boards = await _forum.BoardsAsync(user);
            if (boards.Count == 0)
                html.Append($"<p>{E(T["forum.noBoards"])}</p>");
            foreach (var section in boards.GroupBy(board => board.Section))
            {
                if (section.Key.Length > 0)
                    html.Append($"<h2><bdi>{E(section.Key)}</bdi></h2>");
                html.Append("<ul class=\"fo-list\">");
                foreach (var board in section)
                {
                    html.Append($"<li><div><a class=\"fo-name\" href=\"{E(root + BoardUrl(board))}\"><bdi>{E(board.Name)}</bdi></a>{(board.Reading == BoardAccess.Staff ? $" <span class=\"fo-tag\">{E(T["forum.tag.staff"])}</span>" : "")}{(board.Description.Length > 0 ? $"<p class=\"fo-muted\"><bdi>{E(board.Description)}</bdi></p>" : "")}</div>");
                    html.Append($"<p class=\"fo-count\">{E(T.Plural("forum.topics", board.Topics, new { count = T.Number(board.Topics) }))}<br />{E(T.Plural("forum.posts", board.Posts, new { count = T.Number(board.Posts) }))}</p>");
                    html.Append(await _forum.LastTopicAsync(board) is { } last
                        ? $"<p class=\"fo-last fo-muted\"><a href=\"{E(root + TopicUrl(last))}\"><bdi>{E(PostText.Excerpt(last.Title, 60))}</bdi></a><br /><bdi>{E(Name(last.LastAuthor))}</bdi> · {E(T.Date(last.LastPostAt, "g"))}</p></li>"
                        : $"<p class=\"fo-last fo-muted\">{E(T["forum.noTopics"])}</p></li>");
                }

                html.Append("</ul>");
            }

            var rules = _context.Settings.Get<ForumSettings>().Rules.Trim();
            if (rules.Length > 0)
                html.Append($"<section class=\"fo-box\"><h2>{E(T["forum.rules"])}</h2><div class=\"fo-text\" style=\"padding:0\">{PostText.Html(rules)}</div></section>");
            await WriteAsync(http, Title, html.ToString(), Url);
        }

        private string Pages(string url, int page, int pages)
        {
            if (pages <= 1)
                return string.Empty;
            var join = url.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            var html = new StringBuilder($"<nav class=\"fo-pages\" aria-label=\"{E(T["forum.pages"])}\">");
            var previous = 0;
            for (var number = 1; number <= pages; number++)
            {
                if (number != 1 && number != pages && Math.Abs(number - page) > 2)
                    continue;
                if (previous > 0 && number - previous > 1)
                    html.Append("<span aria-hidden=\"true\">…</span>");
                html.Append(number == page
                    ? $"<span aria-current=\"page\">{E(T.Number(number))}</span>"
                    : $"<a href=\"{E(url + (number > 1 ? join + "page=" + number.ToString(CultureInfo.InvariantCulture) : ""))}\">{E(T.Number(number))}</a>");
                previous = number;
            }

            return html.Append("</nav>").ToString();
        }

        private static int PageOf(HttpContext http) => int.TryParse(http.Request.Query["page"], NumberStyles.None, CultureInfo.InvariantCulture, out var page) ? Math.Max(1, page) : 1;

        private string Tags(ForumTopic topic)
            => (topic.Pinned ? $" <span class=\"fo-tag fo-tag-strong\">{E(T["forum.tag.pinned"])}</span>" : "") + (topic.Locked ? $" <span class=\"fo-tag\">{E(T["forum.tag.locked"])}</span>" : "") + (topic.Waiting ? $" <span class=\"fo-tag\">{E(T["forum.tag.waiting"])}</span>" : "");

        private async Task BoardAsync(HttpContext http, string board)
        {
            var user = await UserAsync(http);
            if (await _forum.BoardAsync(board, user) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            var root = http.Request.PathBase.Value ?? string.Empty;
            var topics = await _forum.TopicsAsync(found, user);
            var pages = ForumService.PagesFor(topics.Count, TopicsPerPage);
            var page = Math.Min(PageOf(http), pages);
            var html = new StringBuilder($"<div class=\"fo-head\"><h1><bdi>{E(found.Name)}</bdi></h1>");
            if (ForumService.CanStart(found, user))
                html.Append($"<a class=\"fo-button\" href=\"{E(root + BoardUrl(found))}/new\">{E(T["forum.new"])}</a>");
            else if (user == null && !found.StaffTopics)
                html.Append($"<a class=\"fo-button\" href=\"{E(SignInUrl(http, BoardUrl(found) + "/new"))}\">{E(T["forum.signInToStart"])}</a>");
            html.Append("</div>");
            if (found.Description.Length > 0)
                html.Append($"<p><bdi>{E(found.Description)}</bdi></p>");
            if (topics.Count == 0)
                html.Append($"<p>{E(T["forum.noTopics"])}</p>");
            else
            {
                html.Append("<ul class=\"fo-list\">");
                foreach (var topic in topics.Skip((page - 1) * TopicsPerPage).Take(TopicsPerPage))
                    html.Append($"<li><div><a class=\"fo-name\" href=\"{E(root + TopicUrl(topic))}\"><bdi>{E(topic.Title)}</bdi></a>{Tags(topic)}<p class=\"fo-muted\"><bdi>{E(Name(topic.Author))}</bdi> · {E(T.Date(topic.CreatedAt, "d"))}</p></div>"
                        + $"<p class=\"fo-count\">{E(T.Plural("forum.replies", topic.Replies, new { count = T.Number(topic.Replies) }))}</p><p class=\"fo-last fo-muted\"><bdi>{E(Name(topic.LastAuthor))}</bdi><br />{E(T.Date(topic.LastPostAt, "g"))}</p></li>");
                html.Append("</ul>").Append(Pages(root + BoardUrl(found), page, pages));
            }

            await WriteAsync(http, found.Name, html.ToString(), found.Reading == BoardAccess.Everyone ? BoardUrl(found) + (page > 1 ? "?page=" + page.ToString(CultureInfo.InvariantCulture) : "") : null, found.Description.Length > 0 ? found.Description : null,
                crumbs: new[] { new PageLink(Title, Url), new PageLink(found.Name, BoardUrl(found)) });
        }

        private string Editor(string id, string body, string label)
            => $"<div class=\"fo-field\"><label for=\"{id}\">{E(label)}</label><textarea id=\"{id}\" name=\"body\" required maxlength=\"{ForumService.MaxBody}\" dir=\"auto\">{E(body)}</textarea><span class=\"fo-muted\">{E(T["forum.form.help"])}</span></div>";

        private async Task NewAsync(HttpContext http, string board, string title, string body, string? problem)
        {
            var user = await UserAsync(http);
            if (await _forum.BoardAsync(board, user) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            if (user == null)
            {
                http.Response.Redirect(SignInUrl(http, BoardUrl(found) + "/new"));
                return;
            }

            if (!ForumService.CanStart(found, user))
            {
                http.Response.Redirect(http.Request.PathBase + BoardUrl(found));
                return;
            }

            var html = $"<h1>{E(T["forum.new"])}</h1>{(problem != null ? Problem(problem) : "")}<form class=\"fo-form\" method=\"post\" action=\"{E(http.Request.PathBase + BoardUrl(found))}/new\" hx-boost=\"false\">{Token(http)}"
                + $"<div class=\"fo-field\"><label for=\"fo-title\">{E(T["forum.form.title"])}</label><input id=\"fo-title\" type=\"text\" name=\"title\" required maxlength=\"{ForumService.MaxTitle}\" dir=\"auto\" value=\"{E(title)}\" /></div>{Editor("fo-body", body, T["forum.form.body"])}<button type=\"submit\">{E(T["forum.form.start"])}</button></form>";
            await WriteAsync(http, T["forum.new"], html, status: problem == null ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity,
                crumbs: new[] { new PageLink(Title, Url), new PageLink(found.Name, BoardUrl(found)) });
        }

        private async Task<(User User, IFormCollection Form)?> PostedAsync(HttpContext http)
        {
            try
            {
                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await WriteAsync(http, Title, $"<h1>{E(Title)}</h1><p class=\"fo-notice fo-error\" role=\"alert\">{E(T["forum.problem.expired"])}</p>", status: StatusCodes.Status400BadRequest);
                return null;
            }

            if (await UserAsync(http) is not { } user)
            {
                http.Response.Redirect(SignInUrl(http, Url));
                return null;
            }

            return (user, await http.Request.ReadFormAsync(http.RequestAborted));
        }

        private async Task StartAsync(HttpContext http, string board)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            var title = posted.Form["title"].ToString();
            var body = posted.Form["body"].ToString();
            var result = await _forum.BoardAsync(board, posted.User) is { } found ? await _forum.StartAsync(found.Id, posted.User, title, body) : Posted.Refused("missing");
            if (result.Topic is { } topic)
                http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(topic)}?done={(topic.Waiting ? "waiting" : "sent")}");
            else
                await NewAsync(http, board, title, body, result.Problem);
        }

        private async Task<HashSet<string>> StaffAsync(HttpContext http, IEnumerable<string> names)
        {
            var users = http.RequestServices.GetRequiredService<IUserService>();
            var staff = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ForumService.IsStaff(await users.GetUserByUsername(name)))
                    staff.Add(name);
            }

            return staff;
        }

        private async Task TopicAsync(HttpContext http, int id, string? problem, string? draft)
        {
            var user = await UserAsync(http);
            if (await _forum.TopicAsync(id, user) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            var (topic, board) = found;
            var root = http.Request.PathBase.Value ?? string.Empty;
            var isStaff = ForumService.IsStaff(user);
            _ = int.TryParse(http.Request.Query["post"], NumberStyles.None, CultureInfo.InvariantCulture, out var wanted);
            var page = await _forum.PageAsync(topic, user, draft != null ? int.MaxValue : PageOf(http), wanted);
            var staff = await StaffAsync(http, page.Posts.Select(view => view.Post.Author));
            var html = new StringBuilder($"<div class=\"fo-head\"><h1><bdi>{E(topic.Title)}</bdi>{Tags(topic)}</h1>");
            if (user != null)
            {
                await _forum.SeenAsync(id, user.Username);
                var watching = await _forum.IsWatchingAsync(id, user.Username);
                html.Append($"<form method=\"post\" action=\"{E(root + Url)}/topic/{id}/watch\" hx-boost=\"false\">{Token(http)}<input type=\"hidden\" name=\"on\" value=\"{(watching ? "" : "1")}\" /><button type=\"submit\" class=\"fo-quiet\">{E(T[watching ? "forum.unwatch" : "forum.watch"])}</button></form>");
            }

            html.Append("</div><ol class=\"fo-posts\">");
            foreach (var (post, number) in page.Posts)
            {
                html.Append($"<li class=\"fo-post\" id=\"post-{post.Id}\"><header><strong><bdi>{E(Name(post.Author))}</bdi></strong>{(staff.Contains(post.Author) ? $"<span class=\"fo-tag fo-tag-strong\">{E(T["forum.tag.staff"])}</span>" : "")}{(post.Waiting ? $"<span class=\"fo-tag\">{E(T["forum.tag.waiting"])}</span>" : "")}<span class=\"fo-muted\">{E(T.Date(post.CreatedAt, "g"))}</span><a href=\"{E(root + PostUrl(topic, post.Id))}\" rel=\"nofollow\"><bdi>#{E(T.Number(number))}</bdi></a></header>");
                html.Append($"<div class=\"fo-text\">{PostText.Html(post.Body)}{(post.EditedAt is { } edited ? $"<p class=\"fo-muted\">{E(T.Get("forum.edited", new { date = T.Date(edited, "g"), name = Name(post.EditedBy) }))}</p>" : "")}</div>");
                if (user != null)
                {
                    html.Append("<footer>");
                    if (!topic.Locked || isStaff)
                        html.Append($"<a href=\"{E(root + TopicUrl(topic))}?quote={post.Id}&amp;page={page.Pages}#fo-reply\" rel=\"nofollow\">{E(T["forum.quote"])}</a>");
                    if (_forum.CanEdit(post, topic, user))
                        html.Append($"<a href=\"{E(root + Url)}/post/{post.Id}/edit\">{E(T["forum.edit"])}</a>");
                    if (!post.Author.Equals(user.Username, StringComparison.OrdinalIgnoreCase))
                        html.Append($"<a href=\"{E(root + Url)}/post/{post.Id}/report\">{E(T["forum.report"])}</a>");
                    if (isStaff)
                    {
                        if (post.Waiting)
                            html.Append(StaffButton(http, post.Id, "approve", T["forum.approve"], "fo-link"));
                        if (!post.IsFirst)
                            html.Append(DeleteBox(http, post.Id));
                    }

                    html.Append("</footer>");
                }

                html.Append("</li>");
            }

            html.Append("</ol>").Append(Pages(root + TopicUrl(topic), page.Page, page.Pages));
            if (user == null)
                html.Append($"<p><a class=\"fo-button\" href=\"{E(SignInUrl(http, TopicUrl(topic)))}\">{E(T["forum.signInToReply"])}</a></p>");
            else if (topic.Locked && !isStaff)
                html.Append($"<p class=\"fo-notice\">{E(T["forum.problem.locked"])}</p>");
            else if (!topic.Waiting || isStaff)
            {
                draft ??= int.TryParse(http.Request.Query["quote"], NumberStyles.None, CultureInfo.InvariantCulture, out var quoted) && await _forum.PostAsync(quoted, user) is { } source && source.Topic.Id == id ? PostText.Quote(Name(source.Post.Author), source.Post.Body) : string.Empty;
                html.Append($"<form class=\"fo-form\" id=\"fo-reply\" method=\"post\" action=\"{E(root + Url)}/topic/{id}/reply\" hx-boost=\"false\">{(problem != null ? Problem(problem) : "")}{Token(http)}{Editor("fo-body", draft, T["forum.form.reply"])}<button type=\"submit\">{E(T["forum.form.send"])}</button></form>");
            }

            if (isStaff)
                html.Append(await ManageBoxAsync(http, topic, user!));

            var indexed = board.Reading == BoardAccess.Everyone && !topic.Waiting;
            var first = page.Posts.FirstOrDefault()?.Post;
            var data = indexed && first is { IsFirst: true }
                ? new object[]
                {
                    new Dictionary<string, object?>
                    {
                        ["@context"] = "https://schema.org",
                        ["@type"] = "DiscussionForumPosting",
                        ["headline"] = topic.Title,
                        ["text"] = PostText.Excerpt(first.Body, 1000),
                        ["url"] = _context.Pages.SiteUrl(http).TrimEnd('/') + TopicUrl(topic),
                        ["datePublished"] = DateTime.SpecifyKind(topic.CreatedAt, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture),
                        ["author"] = new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = Name(topic.Author) },
                        ["interactionStatistic"] = new Dictionary<string, object?> { ["@type"] = "InteractionCounter", ["interactionType"] = "https://schema.org/CommentAction", ["userInteractionCount"] = topic.Replies }
                    }
                }
                : null;
            await WriteAsync(http, topic.Title, html.ToString(), indexed ? TopicUrl(topic, page.Page) : null, first != null ? PostText.Excerpt(first.Body) : null, problem == null ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity,
                new[] { new PageLink(Title, Url), new PageLink(board.Name, BoardUrl(board)), new PageLink(topic.Title, TopicUrl(topic)) }, data);
        }

        private string StaffButton(HttpContext http, int postId, string action, string label, string style)
            => $"<form method=\"post\" action=\"{E(http.Request.PathBase + Url)}/moderate\" hx-boost=\"false\">{Token(http)}<input type=\"hidden\" name=\"post\" value=\"{postId}\" /><button type=\"submit\" name=\"action\" value=\"{action}\" class=\"{style}\">{E(label)}</button></form>";

        private string DeleteBox(HttpContext http, int postId)
            => $"<details><summary>{E(T["forum.delete"])}</summary><form method=\"post\" action=\"{E(http.Request.PathBase + Url)}/post/{postId}/delete\" hx-boost=\"false\">{Token(http)}<button type=\"submit\" class=\"fo-danger\">{E(T["forum.deleteSure"])}</button></form></details>";

        private async Task<string> ManageBoxAsync(HttpContext http, ForumTopic topic, User user)
        {
            var boards = await _forum.BoardsAsync(user);
            string Button(string action, string key, string style = "fo-quiet") => $"<button type=\"submit\" name=\"action\" value=\"{action}\" class=\"{style}\">{E(T[key])}</button>";
            var start = $"<form method=\"post\" action=\"{E(http.Request.PathBase + Url)}/topic/{topic.Id}/manage\" hx-boost=\"false\" class=\"fo-inline\">{Token(http)}";
            return $"<details class=\"fo-box\"><summary>{E(T["forum.manage.title"])}</summary>{start}{Button(topic.Pinned ? "unpin" : "pin", topic.Pinned ? "forum.manage.unpin" : "forum.manage.pin")}{Button(topic.Locked ? "unlock" : "lock", topic.Locked ? "forum.manage.unlock" : "forum.manage.lock")}</form>"
                + $"{start}<div class=\"fo-field\"><label for=\"fo-move\">{E(T["forum.manage.move"])}</label><select id=\"fo-move\" name=\"board\">{string.Concat(boards.Select(board => $"<option value=\"{board.Id}\"{(board.Id == topic.BoardId ? " selected" : "")}>{E(board.Name)}</option>"))}</select></div>{Button("move", "forum.manage.moveButton")}</form>"
                + $"<details><summary>{E(T["forum.manage.delete"])}</summary>{start}{Button("delete", "forum.manage.deleteSure", "fo-danger")}</form></details></details>";
        }

        private async Task ReplyAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            var body = posted.Form["body"].ToString();
            var result = await _forum.ReplyAsync(id, posted.User, body);
            if (result.Post is { } post)
                http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(result.Topic!)}?post={post.Id}&done={(post.Waiting ? "waiting" : "sent")}#post-{post.Id}");
            else
                await TopicAsync(http, id, result.Problem, body);
        }

        private async Task WatchAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            if (await _forum.TopicAsync(id, posted.User) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            await _forum.WatchAsync(id, posted.User.Username, posted.Form["on"].ToString() == "1");
            http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(found.Topic)}?done=saved");
        }

        private async Task<(User User, IFormCollection Form)?> StaffPostedAsync(HttpContext http)
        {
            if (await PostedAsync(http) is not { } posted)
                return null;
            if (ForumService.IsStaff(posted.User))
                return posted;
            await MissingAsync(http);
            return null;
        }

        private async Task ManageAsync(HttpContext http, int id)
        {
            if (await StaffPostedAsync(http) is not { } posted)
                return;
            if (await _forum.TopicAsync(id, posted.User) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            switch (posted.Form["action"].ToString())
            {
                case "pin":
                    await _forum.ChangeTopicAsync(id, topic => topic.Pinned = true);
                    break;
                case "unpin":
                    await _forum.ChangeTopicAsync(id, topic => topic.Pinned = false);
                    break;
                case "lock":
                    await _forum.ChangeTopicAsync(id, topic => topic.Locked = true);
                    break;
                case "unlock":
                    await _forum.ChangeTopicAsync(id, topic => topic.Locked = false);
                    break;
                case "move" when int.TryParse(posted.Form["board"], out var board):
                    await _forum.MoveAsync(id, board);
                    break;
                case "delete":
                    if ((await _forum.PageAsync(found.Topic, posted.User, 1)).Posts.FirstOrDefault(view => view.Post.IsFirst) is { } first)
                        await _forum.DeletePostAsync(first.Post.Id);
                    http.Response.Redirect($"{http.Request.PathBase}{BoardUrl(found.Board)}?done=deleted");
                    return;
            }

            http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(found.Topic)}?done=saved");
        }

        private async Task EditAsync(HttpContext http, int id, string? title, string? body, string? problem)
        {
            var user = await UserAsync(http);
            if (await _forum.PostAsync(id, user) is not { } found || !_forum.CanEdit(found.Post, found.Topic, user))
            {
                await MissingAsync(http);
                return;
            }

            var html = new StringBuilder($"<h1>{E(T["forum.form.edit"])}</h1>{(problem != null ? Problem(problem) : "")}<form class=\"fo-form\" method=\"post\" action=\"{E(http.Request.PathBase + Url)}/post/{id}/edit\" hx-boost=\"false\">{Token(http)}");
            if (found.Post.IsFirst)
                html.Append($"<div class=\"fo-field\"><label for=\"fo-title\">{E(T["forum.form.title"])}</label><input id=\"fo-title\" type=\"text\" name=\"title\" required maxlength=\"{ForumService.MaxTitle}\" dir=\"auto\" value=\"{E(title ?? found.Topic.Title)}\" /></div>");
            html.Append($"{Editor("fo-body", body ?? found.Post.Body, T["forum.form.body"])}<button type=\"submit\">{E(T["forum.form.save"])}</button></form>");
            await WriteAsync(http, T["forum.form.edit"], html.ToString(), status: problem == null ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity,
                crumbs: new[] { new PageLink(Title, Url), new PageLink(found.Board.Name, BoardUrl(found.Board)), new PageLink(found.Topic.Title, TopicUrl(found.Topic)) });
        }

        private async Task SaveEditAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            var title = posted.Form["title"].ToString();
            var body = posted.Form["body"].ToString();
            if (await _forum.EditAsync(id, posted.User, title, body) is { } problem)
                await EditAsync(http, id, title, body, problem);
            else if (await _forum.PostAsync(id, posted.User) is { } found)
                http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(found.Topic)}?post={id}&done=saved#post-{id}");
        }

        private async Task ReportFormAsync(HttpContext http, int id)
        {
            var user = await UserAsync(http);
            if (user == null || await _forum.PostAsync(id, user) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            await WriteAsync(http, T["forum.reportTitle"], $"<h1>{E(T["forum.reportTitle"])}</h1><div class=\"fo-box\"><p class=\"fo-muted\"><bdi>{E(Name(found.Post.Author))}</bdi></p><p dir=\"auto\">{E(PostText.Excerpt(found.Post.Body, 300))}</p></div><form class=\"fo-form\" method=\"post\" action=\"{E(http.Request.PathBase + Url)}/post/{id}/report\" hx-boost=\"false\">{Token(http)}<div class=\"fo-field\"><label for=\"fo-reason\">{E(T["forum.reason"])}</label><input id=\"fo-reason\" type=\"text\" name=\"reason\" required maxlength=\"300\" dir=\"auto\" /></div><button type=\"submit\">{E(T["forum.reportSend"])}</button></form>",
                crumbs: new[] { new PageLink(Title, Url), new PageLink(found.Board.Name, BoardUrl(found.Board)), new PageLink(found.Topic.Title, TopicUrl(found.Topic)) });
        }

        private async Task ReportAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            var problem = await _forum.ReportAsync(id, posted.User, posted.Form["reason"].ToString());
            if (problem == "missing" || await _forum.PostAsync(id, posted.User) is not { } found)
                await MissingAsync(http);
            else
                http.Response.Redirect($"{http.Request.PathBase}{TopicUrl(found.Topic)}?post={id}&{(problem == null ? "done=reported" : "problem=" + problem)}");
        }

        private async Task DeletePostAsync(HttpContext http, int id)
        {
            if (await StaffPostedAsync(http) is not { } posted)
                return;
            if (await _forum.PostAsync(id, posted.User) is not { } found)
            {
                await MissingAsync(http);
                return;
            }

            await _forum.DeletePostAsync(id);
            http.Response.Redirect($"{http.Request.PathBase}{(found.Post.IsFirst ? BoardUrl(found.Board) : TopicUrl(found.Topic))}?done=deleted");
        }

        private async Task SearchAsync(HttpContext http)
        {
            var user = await UserAsync(http);
            var query = http.Request.Query["q"].ToString().Trim();
            if (query.Length > 100)
                query = query[..100];
            var root = http.Request.PathBase.Value ?? string.Empty;
            var html = new StringBuilder($"<h1>{E(T["forum.search.title"])}</h1>{SearchBox(http, query)}");
            if (query.Length > 0)
            {
                var found = await _forum.SearchAsync(query, user, 50);
                if (found.Count == 0)
                    html.Append($"<p role=\"status\">{E(T["forum.search.none"])}</p>");
                else
                {
                    html.Append("<ul class=\"fo-list\">");
                    foreach (var (topic, post) in found)
                        html.Append($"<li><div><a class=\"fo-name\" href=\"{E(root + (post == null ? TopicUrl(topic) : PostUrl(topic, post.Id)))}\"><bdi>{E(topic.Title)}</bdi></a>{(post != null ? $"<p class=\"fo-muted\" dir=\"auto\">{E(PostText.Excerpt(post.Body))}</p>" : "")}</div><p class=\"fo-count\">{E(T.Plural("forum.replies", topic.Replies, new { count = T.Number(topic.Replies) }))}</p><p class=\"fo-last fo-muted\">{E(T.Date(topic.LastPostAt, "g"))}</p></li>");
                    html.Append("</ul>");
                }
            }

            await WriteAsync(http, T["forum.search.title"], html.ToString(), crumbs: new[] { new PageLink(Title, Url) });
        }

        private string WorkItem(HttpContext http, ForumPost post, ForumTopic topic, string extra, string buttons)
            => $"<li class=\"fo-post\"><header><strong><bdi>{E(Name(post.Author))}</bdi></strong><span class=\"fo-muted\">{E(T.Date(post.CreatedAt, "g"))}</span><a href=\"{E(http.Request.PathBase + PostUrl(topic, post.Id))}\"><bdi>{E(PostText.Excerpt(topic.Title, 60))}</bdi></a></header><div class=\"fo-text\">{PostText.Html(post.Body)}{extra}</div><footer>{buttons}{DeleteBox(http, post.Id)}{MuteBox(http, post.Author)}</footer></li>";

        private string MuteBox(HttpContext http, string username)
            => username.Length == 0 ? string.Empty : $"<details><summary>{E(T["forum.moderate.mute"])}</summary><form class=\"fo-inline\" method=\"post\" action=\"{E(http.Request.PathBase + Url)}/moderate\" hx-boost=\"false\">{Token(http)}<input type=\"hidden\" name=\"username\" value=\"{E(username)}\" />{MuteFields()}<button type=\"submit\" name=\"action\" value=\"mute\" class=\"fo-quiet\">{E(T["forum.moderate.muteButton"])}</button></form></details>";

        private string MuteFields()
            => $"<div class=\"fo-field\"><label>{E(T["forum.moderate.days"])} <input type=\"number\" name=\"days\" min=\"0\" max=\"3650\" value=\"7\" /></label></div><div class=\"fo-field\"><label>{E(T["forum.reason"])} <input type=\"text\" name=\"reason\" maxlength=\"300\" dir=\"auto\" /></label></div>";

        private async Task ModerateAsync(HttpContext http)
        {
            var user = await UserAsync(http);
            if (user == null)
            {
                http.Response.Redirect(SignInUrl(http, Url + "/moderate"));
                return;
            }

            if (!ForumService.IsStaff(user))
            {
                await MissingAsync(http);
                return;
            }

            var waiting = await _forum.WaitingAsync();
            var reports = await _forum.ReportsAsync();
            var html = new StringBuilder($"<h1>{E(T["forum.moderate.title"])}</h1><h2>{E(T["forum.moderate.waiting"])}</h2>");
            html.Append(waiting.Count == 0 ? $"<p>{E(T["forum.moderate.nothing"])}</p>" : $"<ul class=\"fo-posts\">{string.Concat(waiting.Select(item => WorkItem(http, item.Post, item.Topic, "", StaffButton(http, item.Post.Id, "approve", T["forum.approve"], ""))))}</ul>");
            html.Append($"<h2>{E(T["forum.moderate.reports"])}</h2>");
            html.Append(reports.Count == 0 ? $"<p>{E(T["forum.moderate.nothing"])}</p>" : $"<ul class=\"fo-posts\">{string.Concat(reports.Select(item => WorkItem(http, item.Post, item.Topic, string.Concat(item.Reports.Select(report => $"<p class=\"fo-notice fo-error\"><strong><bdi>{E(report.Reporter)}</bdi></strong>: <bdi>{E(report.Reason)}</bdi></p>")), StaffButton(http, item.Post.Id, "dismiss", T["forum.moderate.dismiss"], ""))))}</ul>");
            html.Append($"<h2>{E(T["forum.moderate.muted"])}</h2>");
            var mutes = await _forum.MutesAsync();
            if (mutes.Count > 0)
            {
                html.Append("<ul class=\"fo-list\">");
                foreach (var mute in mutes)
                    html.Append($"<li><div><strong><bdi>{E(mute.Username)}</bdi></strong><p class=\"fo-muted\" dir=\"auto\">{E(mute.Reason)}</p></div><p class=\"fo-count\">{E(mute.Until is { } until ? T.Get("forum.moderate.until", new { date = T.Date(until, "d") }) : T["forum.moderate.forever"])}</p><form method=\"post\" action=\"{E(http.Request.PathBase + Url)}/moderate\" hx-boost=\"false\">{Token(http)}<input type=\"hidden\" name=\"username\" value=\"{E(mute.Username)}\" /><button type=\"submit\" name=\"action\" value=\"unmute\" class=\"fo-quiet\">{E(T["forum.moderate.unmute"])}</button></form></li>");
                html.Append("</ul>");
            }

            html.Append($"<form class=\"fo-box fo-inline\" method=\"post\" action=\"{E(http.Request.PathBase + Url)}/moderate\" hx-boost=\"false\">{Token(http)}<div class=\"fo-field\"><label>{E(T["forum.moderate.username"])} <input type=\"text\" name=\"username\" required maxlength=\"96\" dir=\"ltr\" /></label></div>{MuteFields()}<button type=\"submit\" name=\"action\" value=\"mute\" class=\"fo-quiet\">{E(T["forum.moderate.muteButton"])}</button></form>");
            await WriteAsync(http, T["forum.moderate.title"], html.ToString(), crumbs: new[] { new PageLink(Title, Url) });
        }

        private async Task ModeratePostAsync(HttpContext http)
        {
            if (await StaffPostedAsync(http) is not { } posted)
                return;
            _ = int.TryParse(posted.Form["post"], NumberStyles.None, CultureInfo.InvariantCulture, out var post);
            var username = posted.Form["username"].ToString().Trim();
            var done = "?done=saved";
            switch (posted.Form["action"].ToString())
            {
                case "approve":
                    await _forum.ApproveAsync(post);
                    break;
                case "dismiss":
                    await _forum.DismissAsync(post);
                    break;
                case "mute":
                    var target = username.Length > 0 ? await http.RequestServices.GetRequiredService<IUserService>().GetUserByUsername(username) : null;
                    if (target == null || ForumService.IsStaff(target))
                        done = "?problem=missing";
                    else
                        await _forum.MuteAsync(target.Username, int.TryParse(posted.Form["days"], NumberStyles.None, CultureInfo.InvariantCulture, out var days) ? days : 7, posted.Form["reason"].ToString(), posted.User.Username);
                    break;
                case "unmute":
                    await _forum.UnmuteAsync(username);
                    break;
            }

            http.Response.Redirect($"{http.Request.PathBase}{Url}/moderate{done}");
        }
    }
}
