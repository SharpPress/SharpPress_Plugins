using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace SpamGuard
{
    public sealed record Submission(string Path, IReadOnlyDictionary<string, string> Fields, DateTime? IssuedAt, bool HasToken, DateTime Now);

    public static class SpamRules
    {
        public const string TrapField = "sg_hp";
        public const string TokenField = "sg_t";
        public static readonly TimeSpan MaxTokenAge = TimeSpan.FromDays(2);

        public static readonly string[] DefaultPaths =
        {
            "/contact",
            "/newsletter/subscribe",
            "/replies/submit",
            "/shop/product/*/review",
            "/register",
            "/book"
        };

        private static readonly Regex Link = new(@"(https?://|www\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static IReadOnlyList<string> Lines(string? text)
            => (text ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

        public static bool IsGuarded(string path, IEnumerable<string> patterns)
        {
            var clean = "/" + (path ?? "").Trim('/');
            return patterns.Any(pattern => Matches(clean, "/" + pattern.Trim().Trim('/')));
        }

        private static bool Matches(string path, string pattern)
        {
            var pathParts = path.Split('/');
            var patternParts = pattern.Split('/');
            if (pathParts.Length != patternParts.Length)
                return false;
            for (var i = 0; i < pathParts.Length; i++)
            {
                if (patternParts[i] != "*" && !string.Equals(pathParts[i], patternParts[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        public static string? Check(Submission submission, SpamGuardSettings settings)
        {
            if (submission.Fields.TryGetValue(TrapField, out var trap) && trap.Length > 0)
                return "trap";

            if (!submission.HasToken)
            {
                if (settings.RequireScript)
                    return "noToken";
            }
            else if (submission.IssuedAt is not { } issued)
            {
                return "badToken";
            }
            else
            {
                var age = submission.Now - issued;
                if (age < TimeSpan.FromSeconds(Math.Clamp(settings.MinSeconds, 0, 120)))
                    return "tooFast";
                if (age > MaxTokenAge)
                    return "expired";
            }

            var text = string.Join("\n", submission.Fields.Where(field => field.Key is not TrapField and not TokenField && !field.Key.StartsWith("__", StringComparison.Ordinal)).Select(field => field.Value));
            if (settings.MaxLinks >= 0 && Link.Matches(text).Count > settings.MaxLinks)
                return "links";

            foreach (var word in Lines(settings.BlockedWords))
            {
                if (text.Contains(word, StringComparison.OrdinalIgnoreCase))
                    return "words";
            }

            return null;
        }
    }

    public sealed class HourlyLimiter
    {
        private readonly Func<DateTime> _clock;
        private readonly ConcurrentDictionary<string, List<DateTime>> _hits = new();

        public HourlyLimiter(Func<DateTime> clock) => _clock = clock;

        public bool TryHit(string key, int max)
        {
            if (max <= 0)
                return true;

            var now = _clock();
            var list = _hits.GetOrAdd(key, _ => new List<DateTime>());
            lock (list)
            {
                list.RemoveAll(time => now - time >= TimeSpan.FromHours(1));
                if (list.Count >= max)
                    return false;
                list.Add(now);
                return true;
            }
        }
    }
}
