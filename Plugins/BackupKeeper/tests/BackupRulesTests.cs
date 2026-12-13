using Xunit;

namespace BackupKeeper.Tests
{
    public class BackupRulesTests
    {
        [Fact]
        public void FileNameIsSortableAndCompressed()
        {
            var name = BackupRules.FileName(new DateTime(2026, 4, 9, 3, 5, 7, DateTimeKind.Utc));
            Assert.Equal("backup-20260409-030507.sql.gz", name);
            Assert.True(BackupRules.IsBackupName(name));
        }

        [Theory]
        [InlineData("backup-20260409-030507.sql.gz", true)]
        [InlineData("backup-20260409-030507.sql", false)]
        [InlineData("../backup-20260409-030507.sql.gz", false)]
        [InlineData("backup-2026-04-09.sql.gz", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyGeneratedNamesAreAccepted(string? name, bool expected)
        {
            Assert.Equal(expected, BackupRules.IsBackupName(name));
        }

        [Fact]
        public void TheNewestBackupsAreKeptAndTheRestAreListed()
        {
            var names = new[]
            {
                "backup-20260101-030000.sql.gz",
                "backup-20260103-030000.sql.gz",
                "backup-20260102-030000.sql.gz",
                "notes.txt",
                "backup-20260104-030000.sql.gz"
            };

            var remove = BackupRules.NamesToRemove(names, 2);

            Assert.Equal(new[] { "backup-20260102-030000.sql.gz", "backup-20260101-030000.sql.gz" }, remove);
        }

        [Fact]
        public void ZeroMeansKeepEverything()
        {
            Assert.Empty(BackupRules.NamesToRemove(new[] { "backup-20260101-030000.sql.gz" }, 0));
        }

        [Fact]
        public void ADailyBackupIsDueOnlyAtTheChosenHourAndOnlyOncePerDay()
        {
            var last = new DateTime(2026, 4, 8, 3, 0, 0, DateTimeKind.Utc);

            Assert.True(BackupRules.IsDue(new DateTime(2026, 4, 9, 3, 30, 0, DateTimeKind.Utc), 3, last));
            Assert.False(BackupRules.IsDue(new DateTime(2026, 4, 9, 4, 0, 0, DateTimeKind.Utc), 3, last));
            Assert.False(BackupRules.IsDue(new DateTime(2026, 4, 8, 15, 0, 0, DateTimeKind.Utc), 15, last));
            Assert.True(BackupRules.IsDue(new DateTime(2026, 4, 9, 3, 0, 0, DateTimeKind.Utc), 3, null));
        }

        [Fact]
        public void DumpArgumentsNeverContainThePassword()
        {
            var database = new DatabaseConfig("127.0.0.1", 3306, "sharppress", "root", "secret-value");

            var arguments = BackupRules.DumpArguments(database, "/tmp/out.sql");

            Assert.DoesNotContain(arguments, argument => argument.Contains("secret-value"));
            Assert.Contains("--result-file=/tmp/out.sql", arguments);
            Assert.Equal("sharppress", arguments[^1]);
        }

        [Fact]
        public void DatabaseSettingsAreReadFromTheSiteConfig()
        {
            const string json = "{\"DebugMode\":false,\"MySQL_Config\":{\"host\":\"127.0.0.1\",\"port\":3307,\"database_name\":\"blog\",\"database_username\":\"app\",\"database_password\":\"pw\"}}";

            var database = BackupRules.ParseDatabase(json);

            Assert.NotNull(database);
            Assert.Equal(new DatabaseConfig("127.0.0.1", 3307, "blog", "app", "pw"), database);
        }

        [Fact]
        public void MissingDatabaseSettingsAreNotGuessed()
        {
            Assert.Null(BackupRules.ParseDatabase("{\"DebugMode\":false}"));
            Assert.Null(BackupRules.ParseDatabase("{\"MySQL_Config\":{\"host\":\"\",\"database_name\":\"x\",\"database_username\":\"y\"}}"));
        }

        [Theory]
        [InlineData("mysqldump", true)]
        [InlineData("C:\\Program Files\\MariaDB\\bin\\mariadb-dump.exe", true)]
        [InlineData("", false)]
        [InlineData("tool\"; rm -rf /", false)]
        [InlineData("tool\nname", false)]
        public void DumpProgramMustBeASimplePath(string program, bool expected)
        {
            Assert.Equal(expected, BackupRules.IsSafeDumpProgram(program));
        }
    }
}
