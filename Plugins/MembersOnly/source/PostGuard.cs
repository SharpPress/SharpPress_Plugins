using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace MembersOnly
{
    public sealed class ProductLink
    {
        public string Name { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Price { get; set; } = string.Empty;
    }

    public sealed class PostGuard
    {
        private const string ViewerItem = "MembersOnly.Viewer";
        private const string StyleItem = "MembersOnly.Style";
        private const string Style = "<style>.mo-lock{display:grid;gap:12px;justify-items:start;margin:24px 0;padding:20px;border:1px solid var(--border,color-mix(in srgb,currentColor 20%,transparent));border-radius:var(--radius,10px);background:var(--surface,color-mix(in srgb,currentColor 4%,transparent))}.mo-lock p{margin:0}.mo-lock ul{margin:0;padding-inline-start:20px}.mo-actions{display:flex;flex-wrap:wrap;gap:10px 16px;align-items:center}.mo-lock a.mo-button{display:inline-block;padding:10px 20px;color:var(--on-accent,#fff);background:var(--accent,var(--site-accent,#2f5f98));border-radius:var(--radius-small,8px);font-weight:600;text-decoration:none}</style>";

        private readonly Func<Task<IReadOnlyDictionary<int, Gate>>> _locks;
        private readonly Func<int, Task<Post?>> _post;
        private readonly ITranslator _t;
        private readonly Func<MembersOnlySettings> _settings;
        private readonly Func<string, IReadOnlyList<string>, Task<bool>> _bought;
        private readonly Func<IReadOnlyList<string>, Task<IReadOnlyList<ProductLink>>> _products;
        private readonly Action<string> _error;

        public PostGuard(Func<Task<IReadOnlyDictionary<int, Gate>>> locks, Func<int, Task<Post?>> post, ITranslator translations, Func<MembersOnlySettings> settings,
            Func<string, IReadOnlyList<string>, Task<bool>> bought, Func<IReadOnlyList<string>, Task<IReadOnlyList<ProductLink>>> products, Action<string> error)
        {
            _locks = locks;
            _post = post;
            _t = translations;
            _settings = settings;
            _bought = bought;
            _products = products;
            _error = error;
        }

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static async Task<Viewer> ViewerAsync(HttpContext? http)
        {
            if (http == null)
                return new Viewer((User?)null);
            if (http.Items.TryGetValue(ViewerItem, out var known) && known is Viewer remembered)
                return remembered;
            var user = http.User.Identity?.IsAuthenticated == true ? await http.RequestServices.GetRequiredService<IUserService>().GetUserAsync(http.User) : null;
            var viewer = new Viewer(user);
            http.Items[ViewerItem] = viewer;
            return viewer;
        }

        public async Task<string> ContentAsync(HttpContext? http, string html)
        {
            if (string.IsNullOrEmpty(html))
                return html;
            try
            {
                var locks = await _locks();
                return await RenderAsync(http, html, await PostOfAsync(http, html, locks), locks, (gate, viewer) => BlockAsync(http, gate, viewer));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _error($"Members Only: a post was kept locked because its access could not be checked: {ex.Message}");
                return $"<p>{E(_t["membersonly.lock.failed"])}</p>";
            }
        }

        public async Task<string> PlainAsync(HttpContext http, Post post)
            => await RenderAsync(http, post.Content, post, await _locks(), (_, _) => Task.FromResult(string.Empty));

        private async Task<Post?> PostOfAsync(HttpContext? http, string html, IReadOnlyDictionary<int, Gate> locks)
        {
            if (http?.Items["ResolvedPost"] is Post resolved && resolved.Content == html)
                return resolved;
            foreach (var id in locks.Keys)
                if (await _post(id) is { } post && post.Content == html)
                    return post;
            return null;
        }

        private async Task<string> RenderAsync(HttpContext? http, string html, Post? post, IReadOnlyDictionary<int, Gate> locks, Func<Gate, Viewer, Task<string>> block)
        {
            var gate = post != null && locks.TryGetValue(post.Id, out var found) ? found : null;
            var parts = LockedParts.Has(html);
            if (gate == null && !parts)
                return html;

            if (http is { Response.HasStarted: false })
                http.Response.Headers.CacheControl = "private, no-store";
            var viewer = await ViewerAsync(http);
            var author = post != null && viewer.SignedIn && viewer.Name.Equals(post.AuthorUsername, StringComparison.OrdinalIgnoreCase);
            if (gate != null && !author && !await gate.AllowsAsync(viewer, _bought))
                return await block(gate, viewer);
            return parts ? await LockedParts.RenderAsync(html, async part => author || await part.AllowsAsync(viewer, _bought), part => block(part, viewer)) : html;
        }

        private async Task<string> BlockAsync(HttpContext? http, Gate gate, Viewer viewer)
        {
            var html = new StringBuilder();
            if (http == null || http.Items.TryAdd(StyleItem, true))
                html.Append(Style);
            var settings = _settings();
            var products = gate.Products.Count > 0 ? await _products(gate.Products) : Array.Empty<ProductLink>();
            var reason = products.Count > 0 ? "buyers" : gate.Roles.Count > 0 || gate.Products.Count > 0 || gate.Broken ? "group" : "members";
            var message = settings.Message.Trim();
            html.Append($"<div class=\"mo-lock\" role=\"note\"><p><strong>{E(_t["membersonly.lock.title"])}</strong></p><p dir=\"auto\">{E(message.Length > 0 ? message : _t["membersonly.lock." + reason])}</p>");
            if (products.Count > 0)
            {
                html.Append("<ul>");
                foreach (var product in products.Where(product => product.Url.StartsWith('/')))
                    html.Append($"<li><a href=\"{E(product.Url)}\"><bdi>{E(product.Name)}</bdi></a> <bdi>{E(product.Price)}</bdi></li>");
                html.Append("</ul>");
            }

            if (viewer.SignedIn)
                return html.Append("</div>").ToString();
            var root = http?.Request.PathBase.Value ?? string.Empty;
            var path = http?.Items["OriginalPath"] as string ?? http?.Request.Path.Value ?? "/";
            html.Append($"<p class=\"mo-actions\"><a class=\"mo-button\" href=\"{E($"{root}/login?returnUrl={Uri.EscapeDataString(root + path)}")}\" rel=\"nofollow\">{E(_t["membersonly.lock.signIn"])}</a>");
            if (settings.ShowRegister)
                html.Append($"<a href=\"{E(root)}/register\" rel=\"nofollow\">{E(_t["membersonly.lock.register"])}</a>");
            return html.Append("</p></div>").ToString();
        }
    }
}
