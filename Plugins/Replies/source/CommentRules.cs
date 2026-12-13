namespace Replies
{
    public sealed record ThreadItem(Comment Comment, int Depth);

    public static class CommentRules
    {
        public const int MaxNameLength = 100;
        public const int MaxEmailLength = 200;
        public const int MinBodyLength = 2;
        public const int MaxBodyLength = 2000;
        public const int MaxDepth = 3;

        public static IReadOnlyList<string> Validate(string name, string email, string body)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(name))
                problems.Add("replies.error.name");
            else if (name.Length > MaxNameLength)
                problems.Add("replies.error.nameLong");

            if (!string.IsNullOrWhiteSpace(email) && !IsEmail(email))
                problems.Add("replies.error.email");

            if (body.Trim().Length < MinBodyLength)
                problems.Add("replies.error.bodyShort");
            else if (body.Length > MaxBodyLength)
                problems.Add("replies.error.bodyLong");

            return problems;
        }

        public static bool IsEmail(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > MaxEmailLength || value.Any(char.IsWhiteSpace))
                return false;

            var at = value.IndexOf('@');
            if (at <= 0 || value.IndexOf('@', at + 1) >= 0)
                return false;

            var domain = value[(at + 1)..];
            return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
        }

        public static CommentStatus InitialStatus(bool holdForApproval) => holdForApproval ? CommentStatus.Pending : CommentStatus.Approved;

        public static IReadOnlyList<ThreadItem> BuildThread(IEnumerable<Comment> comments)
        {
            var list = comments.ToList();
            var byParent = list.GroupBy(comment => comment.ParentId).ToDictionary(group => group.Key, group => group.OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id).ToList());
            var result = new List<ThreadItem>();

            void Walk(int parent, int depth)
            {
                if (!byParent.TryGetValue(parent, out var children))
                    return;

                foreach (var child in children)
                {
                    result.Add(new ThreadItem(child, depth));
                    if (depth + 1 < MaxDepth)
                        Walk(child.Id, depth + 1);
                    else
                        Walk(child.Id, depth);
                }
            }

            Walk(0, 0);
            return result;
        }
    }

    public sealed class RateLimiter
    {
        private readonly Func<DateTime> _clock;
        private readonly Dictionary<string, List<DateTime>> _hits = new(StringComparer.Ordinal);
        private readonly object _lock = new();

        public RateLimiter(Func<DateTime> clock)
        {
            _clock = clock;
        }

        public bool TryHit(string key, int maxPerHour)
        {
            if (maxPerHour <= 0)
                return true;

            lock (_lock)
            {
                var now = _clock();
                var cutoff = now.AddHours(-1);
                if (!_hits.TryGetValue(key, out var times))
                {
                    times = new List<DateTime>();
                    _hits[key] = times;
                }

                times.RemoveAll(time => time < cutoff);
                if (times.Count >= maxPerHour)
                    return false;

                times.Add(now);
                return true;
            }
        }
    }
}
