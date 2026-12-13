using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Pulse
{
    public static class PulseRules
    {
        private static readonly string[] SkippedPrefixes = { "/admin", "/api", "/assets", "/static", "/fa/admin", "/files", "/uploads" };

        public static bool ShouldCount(string method, string path, int status, string? contentType)
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) || status != 200)
                return false;

            if (string.IsNullOrEmpty(contentType) || !contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                return false;

            var clean = (path ?? string.Empty).ToLowerInvariant();
            if (SkippedPrefixes.Any(prefix => clean == prefix || clean.StartsWith(prefix + "/", StringComparison.Ordinal)))
                return false;

            var last = clean.Split('/').LastOrDefault() ?? string.Empty;
            return !last.Contains('.');
        }

        public static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static string NormalizePath(string? path)
        {
            var value = string.IsNullOrEmpty(path) ? "/" : path.Trim();
            if (value.Length > 1)
                value = value.TrimEnd('/');
            return value.Length > 300 ? value[..300] : value;
        }

        public static string VisitorHash(string secret, string day, string? address, string? userAgent)
        {
            var key = Encoding.UTF8.GetBytes(secret);
            var data = Encoding.UTF8.GetBytes(day + "|" + (address ?? string.Empty) + "|" + (userAgent ?? string.Empty));
            var digest = HMACSHA256.HashData(key, data);
            return Convert.ToBase64String(digest.AsSpan(0, 16)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        public static IReadOnlyList<(string Day, int Views, int Visitors)> LastDays(int count, DateTime today, IEnumerable<DailyTotal> totals)
        {
            var byDay = totals.GroupBy(total => total.Day).ToDictionary(group => group.Key, group => (Views: group.Sum(total => total.Views), Visitors: group.Sum(total => total.Visitors)));
            var rows = new List<(string Day, int Views, int Visitors)>();
            for (var offset = count - 1; offset >= 0; offset--)
            {
                var day = Day(today.AddDays(-offset));
                var values = byDay.TryGetValue(day, out var found) ? found : (Views: 0, Visitors: 0);
                rows.Add((day, values.Views, values.Visitors));
            }

            return rows;
        }

        public static IReadOnlyList<(string Path, int Views)> TopPaths(IEnumerable<PathDay> rows, int take)
            => rows.GroupBy(row => row.Path)
                .Select(group => (Path: group.Key, Views: group.Sum(row => row.Views)))
                .OrderByDescending(item => item.Views)
                .ThenBy(item => item.Path, StringComparer.Ordinal)
                .Take(take)
                .ToList();

        public static string? CutoffDay(DateTime today, int keepDays)
            => keepDays <= 0 ? null : Day(today.AddDays(-keepDays));
    }
}
