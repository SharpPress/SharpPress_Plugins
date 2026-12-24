using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace InstantSearch
{
    public class InstantSearchPlugin : IPlugin
    {
        public const string Url = "/instant-search";
        private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

        private readonly SemaphoreSlim _gate = new(1, 1);
        private SearchIndex? _index;
        private DateTime _loadedAt;

        public string Name => "Instant Search";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(InstantSearchPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "instantsearch.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<SearchSettings>("instantsearch.settings.title");
            var css = Asset("search.css");
            var js = Asset("search.js");
            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();

            context.MapGet(Url + "/search.css", (HttpContext http) => WriteAsync(http, css, "text/css; charset=utf-8"));
            context.MapGet(Url + "/search.js", (HttpContext http) => WriteAsync(http, js, "text/javascript; charset=utf-8"));
            context.MapGet(Url + "/results", (HttpContext http) => ResultsAsync(context, http));
            context.Filters.Add<string>(FilterKeys.PageHead, head =>
            {
                static string E(string value) => HtmlEncoder.Default.Encode(value);
                var t = context.Translations;
                var window = context.Settings.Get<SearchSettings>().OpenWindow;
                return head + $"<link rel=\"stylesheet\" href=\"{Url}/search.css?v={AssetFingerprint.Of(css)}\" />"
                    + $"<script src=\"{Url}/search.js?v={AssetFingerprint.Of(js)}\" defer data-instant-search data-base=\"{E(accessor.HttpContext?.Request.PathBase.Value ?? string.Empty)}\" data-window=\"{(window ? "1" : "")}\""
                    + $" data-label=\"{E(t["instantsearch.label"])}\" data-close=\"{E(t["instantsearch.close"])}\" data-placeholder=\"{E(t["instantsearch.placeholder"])}\" data-results=\"{E(t["instantsearch.results"])}\"></script>";
            }, 40);

            context.Events.On<PostCreatedEvent>(_ => Forget());
            context.Events.On<PostUpdatedEvent>(_ => Forget());
            context.Events.On<PostDeletedEvent>(_ => Forget());
            context.Events.On<PostPublishedEvent>(_ => Forget());
            return Task.CompletedTask;
        }

        private void Forget() => _index = null;

        private static byte[] Asset(string name)
        {
            using var stream = typeof(InstantSearchPlugin).Assembly.GetManifestResourceStream("InstantSearch." + name) ?? throw new InvalidOperationException($"{name} is missing from the plugin.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        private static async Task WriteAsync(HttpContext http, byte[] bytes, string type)
        {
            http.Response.ContentType = type;
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            await http.Response.Body.WriteAsync(bytes);
        }

        private async Task<SearchIndex> IndexAsync(IPluginContext context)
        {
            if (_index is { } ready && DateTime.UtcNow - _loadedAt < Lifetime)
                return ready;
            await _gate.WaitAsync();
            try
            {
                if (_index is { } loaded && DateTime.UtcNow - _loadedAt < Lifetime)
                    return loaded;
                using var scope = context.ScopeFactory.CreateScope();
                var posts = await scope.ServiceProvider.GetRequiredService<IPostService>().GetPublishedPostsAsync();
                var locked = await context.Plugins.CallAsync<int[]>("membersonly.lockedPosts") ?? Array.Empty<int>();
                var index = new SearchIndex(posts, locked.ToHashSet());
                _loadedAt = DateTime.UtcNow;
                _index = index;
                return index;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task ResultsAsync(IPluginContext context, HttpContext http)
        {
            var t = context.Translations;
            var settings = context.Settings.Get<SearchSettings>();
            var limit = Math.Clamp(settings.ResultsPerGroup, 1, 12);
            var query = http.Request.Query["q"].ToString().Trim();
            if (query.Length > SearchIndex.MaxQuery)
                query = query[..SearchIndex.MaxQuery];
            var shop = http.Request.Query["scope"] == "shop";
            var groups = new List<FoundGroup>();
            if (SearchIndex.Words(query).Sum(word => word.Length) >= 2)
            {
                var index = await IndexAsync(context);
                var all = "/search?q=" + Uri.EscapeDataString(query);
                if (settings.Posts && index.Find(query, false, limit) is { Count: > 0 } posts)
                    groups.Add(new FoundGroup { Label = t["instantsearch.posts"], Order = 20, More = all, Items = posts.ToList() });
                if (settings.Pages && index.Find(query, true, limit) is { Count: > 0 } pages)
                    groups.Add(new FoundGroup { Label = t["instantsearch.pages"], Order = 30, More = all, Items = pages.ToList() });
                if (settings.Others || shop)
                {
                    try
                    {
                        foreach (var answer in await context.Plugins.BroadcastAsync("site.search", new { query, limit }))
                            if (FoundGroup.From(answer, limit) is { } group)
                                groups.Add(group);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        context.Logger.LogWarning($"Instant Search: another plugin's results were left out: {ex.Message}");
                    }
                }
            }

            var root = http.Request.PathBase.Value ?? string.Empty;
            string Local(string url) => url.StartsWith('/') ? root + url : url;
            http.Response.Headers.CacheControl = "private, max-age=30";
            http.Response.Headers["X-Robots-Tag"] = "noindex";
            await http.Response.WriteAsJsonAsync(new
            {
                empty = t["instantsearch.empty"],
                all = t["instantsearch.all"],
                groups = groups.OrderBy(group => group.Order).Select(group => new
                {
                    label = group.Label,
                    more = group.More.Length > 0 ? Local(group.More) : string.Empty,
                    items = group.Items.Select(item => new { title = item.Title, url = Local(item.Url), image = item.Image, detail = item.Detail })
                })
            });
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
