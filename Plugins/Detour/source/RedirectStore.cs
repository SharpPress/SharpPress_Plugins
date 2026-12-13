using SharpPress.Models;
using SharpPress.Plugins;

namespace Detour
{
    public sealed class RedirectStore
    {
        private readonly IPluginDatabase _db;
        private readonly Func<DateTime> _clock;
        private readonly object _lock = new();
        private Dictionary<string, Redirect> _bySource = new(StringComparer.Ordinal);

        public RedirectStore(IPluginDatabase db, Func<DateTime> clock)
        {
            _db = db;
            _clock = clock;
        }

        public async Task LoadAsync()
        {
            var rows = await _db.GetAllAsync<Redirect>();
            lock (_lock)
            {
                _bySource = rows.GroupBy(row => row.SourcePath, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            }
        }

        public Redirect? Find(string path)
        {
            lock (_lock)
            {
                return _bySource.TryGetValue(DetourRules.NormalizePath(path), out var redirect) ? redirect : null;
            }
        }

        public async Task<List<Redirect>> AllAsync()
        {
            var rows = await _db.GetAllAsync<Redirect>();
            return rows.OrderByDescending(row => row.CreatedAt).ToList();
        }

        public async Task<Redirect> SaveAsync(string source, string target, int statusCode, bool automatic)
        {
            var from = DetourRules.NormalizePath(source);
            var redirect = await _db.FindAsync<Redirect>(row => row.SourcePath == from) ?? new Redirect { SourcePath = from, CreatedAt = _clock() };
            redirect.TargetUrl = target.Trim();
            redirect.StatusCode = statusCode;
            redirect.IsAutomatic = automatic;
            await _db.SaveAsync(redirect);

            lock (_lock)
            {
                _bySource[from] = redirect;
            }

            return redirect;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var redirect = await _db.GetAsync<Redirect>(id);
            if (redirect == null)
                return false;

            await _db.DeleteAsync<Redirect>(id);
            lock (_lock)
            {
                _bySource.Remove(redirect.SourcePath);
            }

            return true;
        }

        public async Task RecordHitAsync(Redirect redirect)
        {
            redirect.Hits++;
            redirect.LastHitAt = _clock();
            await _db.SaveAsync(redirect);
        }

        public async Task SyncPostAsync(Post post, DetourSettings settings)
        {
            var path = DetourRules.PostPath(post, settings.PostPattern);
            var record = await _db.FindAsync<PostPath>(item => item.PostId == post.Id);
            if (record == null)
            {
                await _db.SaveAsync(new PostPath { PostId = post.Id, Path = path });
                return;
            }

            if (record.Path == path)
                return;

            var old = record.Path;
            if (settings.AutoRedirect && old.Length > 0 && DetourRules.NormalizePath(old) != DetourRules.NormalizePath(path) && Find(old) == null)
                await SaveAsync(old, path, 301, automatic: true);

            record.Path = path;
            await _db.SaveAsync(record);
        }
    }
}
