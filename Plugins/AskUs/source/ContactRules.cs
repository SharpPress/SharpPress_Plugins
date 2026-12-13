namespace AskUs
{
    public static class ContactRules
    {
        public const int MaxNameLength = 100;
        public const int MaxEmailLength = 200;
        public const int MinBodyLength = 10;
        public const int MaxBodyLength = 4000;

        public static IReadOnlyList<string> Validate(string name, string email, string body)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(name))
                problems.Add("askus.error.name");
            else if (name.Length > MaxNameLength)
                problems.Add("askus.error.nameLong");

            if (!IsEmail(email))
                problems.Add("askus.error.email");

            if (body.Trim().Length < MinBodyLength)
                problems.Add("askus.error.bodyShort");
            else if (body.Length > MaxBodyLength)
                problems.Add("askus.error.bodyLong");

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
