using System.Globalization;
using System.Text;

namespace AuditTrail
{
    public static class AuditRules
    {
        public static readonly string[] Actions =
        {
            "login", "login.failed", "user.locked", "user.banned", "user.deleted", "role.changed",
            "password.changed", "plugin.enabled", "plugin.disabled", "settings.updated", "post.deleted"
        };

        public static string CsvCell(string? value)
        {
            var text = value ?? string.Empty;
            if (text.Length > 0 && (text[0] == '=' || text[0] == '+' || text[0] == '-' || text[0] == '@'))
                text = "'" + text;
            return text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r')
                ? "\"" + text.Replace("\"", "\"\"") + "\""
                : text;
        }

        public static DateTime? CutoffUtc(DateTime now, int retentionDays)
            => retentionDays <= 0 ? null : now.AddDays(-retentionDays);

        public static IReadOnlyList<AuditEntry> Filter(IEnumerable<AuditEntry> entries, string? action, string? text)
        {
            var needle = (text ?? string.Empty).Trim();
            return entries
                .Where(entry => string.IsNullOrEmpty(action) || entry.Action == action)
                .Where(entry => needle.Length == 0
                    || entry.Actor.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || entry.Target.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || entry.Detail.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || entry.Ip.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(entry => entry.At)
                .ThenByDescending(entry => entry.Id)
                .ToList();
        }

        public static IReadOnlyList<(DateTime Day, int Count)> PerDay(IEnumerable<AuditEntry> entries, DateTime today, int days)
        {
            var start = today.Date.AddDays(-(days - 1));
            var counts = entries
                .Where(entry => entry.At.Date >= start && entry.At.Date <= today.Date)
                .GroupBy(entry => entry.At.Date)
                .ToDictionary(group => group.Key, group => group.Count());
            return Enumerable.Range(0, days)
                .Select(offset => start.AddDays(offset))
                .Select(day => (day, counts.TryGetValue(day, out var count) ? count : 0))
                .ToList();
        }

        public static string CsvLine(AuditEntry entry)
            => string.Join(',',
                CsvCell(entry.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                CsvCell(entry.Actor),
                CsvCell(entry.Action),
                CsvCell(entry.Target),
                CsvCell(entry.Detail),
                CsvCell(entry.Ip));

        public static string Csv(IEnumerable<AuditEntry> entries)
        {
            var builder = new StringBuilder("time_utc,actor,action,target,detail,ip\n");
            foreach (var entry in entries)
                builder.Append(CsvLine(entry)).Append('\n');
            return builder.ToString();
        }
    }
}
