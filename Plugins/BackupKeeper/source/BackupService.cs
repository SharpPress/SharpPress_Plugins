using System.Diagnostics;
using System.IO.Compression;

namespace BackupKeeper
{
    public sealed record BackupResult(string FileName, long Bytes);

    public sealed class BackupService
    {
        private static readonly TimeSpan DumpTimeout = TimeSpan.FromMinutes(15);

        private readonly string _folder;

        public BackupService(string dataDirectory)
        {
            _folder = Path.Combine(dataDirectory, "backups");
        }

        public string Folder => _folder;

        public static string? FindConfigFile(string startDirectory)
        {
            var directory = new DirectoryInfo(startDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "config.json");
                if (File.Exists(candidate) && File.ReadAllText(candidate).Contains("MySQL_Config", StringComparison.Ordinal))
                    return candidate;
                directory = directory.Parent;
            }

            return null;
        }

        public IEnumerable<FileInfo> Files()
        {
            if (!Directory.Exists(_folder))
                return Array.Empty<FileInfo>();

            return new DirectoryInfo(_folder).GetFiles().Where(file => BackupRules.IsBackupName(file.Name));
        }

        public string? PathFor(string? name)
            => BackupRules.IsBackupName(name) ? Path.Combine(_folder, name!) : null;

        public async Task<BackupResult> CreateAsync(DatabaseConfig database, string dumpProgram, DateTime nowUtc, int keep)
        {
            if (!BackupRules.IsSafeDumpProgram(dumpProgram))
                throw new InvalidOperationException("The dump program path is not valid.");

            Directory.CreateDirectory(_folder);
            var name = BackupRules.FileName(nowUtc);
            var sqlPath = Path.Combine(_folder, name[..^3] + ".tmp");
            var finalPath = Path.Combine(_folder, name);

            try
            {
                await RunDumpAsync(database, dumpProgram, sqlPath);
                await using (var source = File.OpenRead(sqlPath))
                await using (var target = File.Create(finalPath))
                await using (var gzip = new GZipStream(target, CompressionLevel.Optimal))
                {
                    await source.CopyToAsync(gzip);
                }
            }
            finally
            {
                if (File.Exists(sqlPath))
                    File.Delete(sqlPath);
            }

            foreach (var old in BackupRules.NamesToRemove(Files().Select(file => file.Name), keep))
                File.Delete(Path.Combine(_folder, old));

            return new BackupResult(name, new FileInfo(finalPath).Length);
        }

        private static async Task RunDumpAsync(DatabaseConfig database, string program, string resultFile)
        {
            var start = new ProcessStartInfo(program)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in BackupRules.DumpArguments(database, resultFile))
                start.ArgumentList.Add(argument);
            start.Environment["MYSQL_PWD"] = database.Password;

            using var process = Process.Start(start) ?? throw new InvalidOperationException("The dump program could not be started.");
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(DumpTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The database dump took too long and was stopped.");
            }

            if (process.ExitCode != 0)
                throw new InvalidOperationException("The database dump failed: " + (await errors).Trim());
        }
    }
}
