using System.Collections.Concurrent;
using SharpPress.Plugins;

namespace Pulse
{
    public sealed class PulseCollector
    {
        public sealed record Hit(string Day, string Path, string Visitor);

        private readonly ConcurrentQueue<Hit> _queue = new();

        public void Add(Hit hit) => _queue.Enqueue(hit);

        public int Pending => _queue.Count;

        public async Task<int> FlushAsync(IPluginDatabase db, bool countVisitors)
        {
            var batch = new List<Hit>();
            while (_queue.TryDequeue(out var hit))
                batch.Add(hit);

            if (batch.Count == 0)
                return 0;

            foreach (var group in batch.GroupBy(hit => (hit.Day, hit.Path)))
            {
                var (day, path) = group.Key;
                var row = await db.FindAsync<PathDay>(item => item.Day == day && item.Path == path) ?? new PathDay { Day = day, Path = path };
                row.Views += group.Count();
                await db.SaveAsync(row);
            }

            foreach (var byDay in batch.GroupBy(hit => hit.Day))
            {
                var day = byDay.Key;
                var newVisitors = 0;
                if (countVisitors)
                {
                    foreach (var visitor in byDay.Select(hit => hit.Visitor).Where(visitor => visitor.Length > 0).Distinct())
                    {
                        var known = await db.FindAsync<VisitorDay>(item => item.Day == day && item.Hash == visitor);
                        if (known == null)
                        {
                            await db.SaveAsync(new VisitorDay { Day = day, Hash = visitor });
                            newVisitors++;
                        }
                    }
                }

                var total = await db.FindAsync<DailyTotal>(item => item.Day == day) ?? new DailyTotal { Day = day };
                total.Views += byDay.Count();
                total.Visitors += newVisitors;
                await db.SaveAsync(total);
            }

            return batch.Count;
        }
    }
}
