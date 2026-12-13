using SharpPress.Models;
using SharpPress.Plugins;

namespace LinkWatch
{
    public sealed record CheckOutcome(int StatusCode, string Error);

    public sealed class LinkWatchService
    {
        private readonly IPluginDatabase _db;
        private readonly Func<Task<IReadOnlyList<Post>>> _publishedPosts;
        private readonly Func<string, Task<CheckOutcome>> _check;
        private readonly Func<DateTime> _clock;

        public LinkWatchService(IPluginDatabase db, Func<Task<IReadOnlyList<Post>>> publishedPosts, Func<string, Task<CheckOutcome>> check, Func<DateTime> clock)
        {
            _db = db;
            _publishedPosts = publishedPosts;
            _check = check;
            _clock = clock;
        }

        public async Task<int> RunAsync(int parallel)
        {
            var found = new List<FoundLink>();
            foreach (var post in await _publishedPosts())
            {
                foreach (var url in LinkRules.ExtractUrls(post.Content))
                    found.Add(new FoundLink(url, post.Id, post.Title ?? string.Empty));
            }

            var outcomes = new Dictionary<string, CheckOutcome>(StringComparer.Ordinal);
            var gate = new SemaphoreSlim(Math.Max(1, parallel));
            var tasks = found.Select(link => link.Url).Distinct(StringComparer.Ordinal).Select(async url =>
            {
                await gate.WaitAsync();
                try
                {
                    var outcome = await _check(url);
                    lock (outcomes)
                    {
                        outcomes[url] = outcome;
                    }
                }
                finally
                {
                    gate.Release();
                }
            }).ToList();
            await Task.WhenAll(tasks);

            foreach (var old in await _db.GetAllAsync<LinkCheck>())
                await _db.DeleteAsync<LinkCheck>(old.Id);

            var now = _clock();
            foreach (var link in found)
            {
                var outcome = outcomes[link.Url];
                await _db.SaveAsync(new LinkCheck
                {
                    Url = link.Url,
                    PostId = link.PostId,
                    PostTitle = link.PostTitle,
                    StatusCode = outcome.StatusCode,
                    Error = outcome.Error,
                    Broken = LinkRules.IsBroken(outcome.StatusCode, outcome.Error),
                    CheckedAt = now
                });
            }

            return found.Count;
        }
    }
}
