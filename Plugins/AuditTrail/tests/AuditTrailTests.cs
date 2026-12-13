using Xunit;

namespace AuditTrail.Tests
{
    public class AuditRulesTests
    {
        private static AuditEntry Entry(int id, DateTime at, string actor, string action, string target = "", string detail = "", string ip = "") => new()
        {
            Id = id,
            At = at,
            Actor = actor,
            Action = action,
            Target = target,
            Detail = detail,
            Ip = ip
        };

        [Theory]
        [InlineData("plain", "plain")]
        [InlineData("a,b", "\"a,b\"")]
        [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
        [InlineData("=SUM(1,1)", "\"'=SUM(1,1)\"")]
        [InlineData("+1", "'+1")]
        [InlineData("line\nbreak", "\"line\nbreak\"")]
        public void CsvCellsAreQuotedAndFormulasNeutralised(string value, string expected)
        {
            Assert.Equal(expected, AuditRules.CsvCell(value));
        }

        [Fact]
        public void CsvHasAHeaderAndOneLinePerEntry()
        {
            var at = new DateTime(2026, 5, 3, 10, 0, 0, DateTimeKind.Utc);
            var csv = AuditRules.Csv(new[] { Entry(1, at, "ana", "login", "ana", "", "10.0.0.1") });

            Assert.Equal("time_utc,actor,action,target,detail,ip\n2026-05-03 10:00:00,ana,login,ana,,10.0.0.1\n", csv);
        }

        [Fact]
        public void RetentionCutoffIsNullWhenEverythingIsKept()
        {
            var now = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc);

            Assert.Null(AuditRules.CutoffUtc(now, 0));
            Assert.Equal(now.AddDays(-90), AuditRules.CutoffUtc(now, 90));
        }

        [Fact]
        public void FilterByActionAndTextNewestFirst()
        {
            var t = new DateTime(2026, 5, 3, 10, 0, 0, DateTimeKind.Utc);
            var entries = new[]
            {
                Entry(1, t.AddMinutes(-5), "ana", "login", "ana", "", "10.0.0.1"),
                Entry(2, t, "root", "role.changed", "ben", "User → Admin", "10.0.0.2"),
                Entry(3, t.AddMinutes(-1), "ana", "login.failed", "ana", "", "10.0.0.9")
            };

            Assert.Equal(new[] { 2, 3, 1 }, AuditRules.Filter(entries, string.Empty, string.Empty).Select(entry => entry.Id));
            Assert.Equal(new[] { 3 }, AuditRules.Filter(entries, "login.failed", string.Empty).Select(entry => entry.Id));
            Assert.Equal(new[] { 2 }, AuditRules.Filter(entries, string.Empty, "BEN").Select(entry => entry.Id));
            Assert.Equal(new[] { 1 }, AuditRules.Filter(entries, string.Empty, "10.0.0.1").Select(entry => entry.Id));
            Assert.Empty(AuditRules.Filter(entries, "plugin.enabled", string.Empty));
        }

        [Fact]
        public void PerDayFillsEveryDayAndCountsEntries()
        {
            var today = new DateTime(2026, 5, 3, 15, 0, 0, DateTimeKind.Utc);
            var entries = new[]
            {
                Entry(1, new DateTime(2026, 5, 3, 1, 0, 0, DateTimeKind.Utc), "a", "login"),
                Entry(2, new DateTime(2026, 5, 3, 2, 0, 0, DateTimeKind.Utc), "a", "login"),
                Entry(3, new DateTime(2026, 5, 1, 2, 0, 0, DateTimeKind.Utc), "a", "login"),
                Entry(4, new DateTime(2026, 4, 1, 2, 0, 0, DateTimeKind.Utc), "a", "login")
            };

            var days = AuditRules.PerDay(entries, today, 3);

            Assert.Equal(3, days.Count);
            Assert.Equal((new DateTime(2026, 5, 1), 1), days[0]);
            Assert.Equal((new DateTime(2026, 5, 2), 0), days[1]);
            Assert.Equal((new DateTime(2026, 5, 3), 2), days[2]);
        }

        [Fact]
        public void ChartTicksAreWholeNumbers()
        {
            Assert.Equal(1, AuditChart.TickStep(0));
            Assert.Equal(2, AuditChart.TickStep(5));
            Assert.Equal(5, AuditChart.TickStep(17));
        }

        [Fact]
        public void ChartDrawsOneBarPerDay()
        {
            var days = AuditRules.PerDay(Array.Empty<AuditEntry>(), new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc), 14);
            var svg = AuditChart.Svg(days, value => value.ToString(System.Globalization.CultureInfo.InvariantCulture), "Events", "Events");

            Assert.Equal(14, CountOccurrences(svg, "class=\"au-bar\""));
            Assert.Contains("<svg", svg);
        }

        private static int CountOccurrences(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }
    }
}
