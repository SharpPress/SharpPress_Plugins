using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BackupKeeper
{
    public sealed record DatabaseConfig(string Host, int Port, string Database, string User, string Password);

    public static class BackupRules
    {
        private static readonly Regex NamePattern = new(@"^backup-\d{8}-\d{6}\.sql\.gz$", RegexOptions.CultureInvariant);

        public static string FileName(DateTime utc) => "backup-" + utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".sql.gz";

        public static bool IsBackupName(string? name) => name != null && NamePattern.IsMatch(name);

        public static IReadOnlyList<string> NamesToRemove(IEnumerable<string> names, int keep)
        {
            if (keep <= 0)
                return Array.Empty<string>();

            return names
                .Where(IsBackupName)
                .OrderByDescending(name => name, StringComparer.Ordinal)
                .Skip(keep)
                .ToList();
        }

        public static bool IsDue(DateTime nowUtc, int hourUtc, DateTime? lastSuccessUtc)
        {
            if (nowUtc.Hour != hourUtc)
                return false;

            return lastSuccessUtc == null || nowUtc - lastSuccessUtc.Value >= TimeSpan.FromHours(20);
        }

        public static IReadOnlyList<string> DumpArguments(DatabaseConfig database, string resultFile) => new[]
        {
            "--host=" + database.Host,
            "--port=" + database.Port.ToString(CultureInfo.InvariantCulture),
            "--user=" + database.User,
            "--single-transaction",
            "--routines",
            "--result-file=" + resultFile,
            database.Database
        };

        public static DatabaseConfig? ParseDatabase(string json)
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("MySQL_Config", out var section))
                return null;

            string Text(string name) => section.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
            var port = section.TryGetProperty("port", out var portValue) && portValue.ValueKind == JsonValueKind.Number && portValue.TryGetInt32(out var number) ? number : 3306;
            var host = Text("host");
            var database = Text("database_name");
            var user = Text("database_username");
            if (host.Length == 0 || database.Length == 0 || user.Length == 0)
                return null;

            return new DatabaseConfig(host, port, database, user, Text("database_password"));
        }

        public static bool IsSafeDumpProgram(string program)
            => program.Length > 0 && program.Length <= 260 && !program.Any(char.IsControl) && !program.Contains('"') && !program.Contains('\'');
    }
}
