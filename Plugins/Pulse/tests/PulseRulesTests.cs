using Xunit;

namespace Pulse.Tests
{
    public class PulseRulesTests
    {
        [Theory]
        [InlineData("GET", "/", 200, "text/html; charset=utf-8", true)]
        [InlineData("GET", "/blog/hello", 200, "text/html", true)]
        [InlineData("POST", "/shop/cart/add", 200, "text/html", false)]
        [InlineData("GET", "/blog/hello", 404, "text/html", false)]
        [InlineData("GET", "/blog/hello", 302, "text/html", false)]
        [InlineData("GET", "/feed.json", 200, "application/json", false)]
        [InlineData("GET", "/assets/app.css", 200, "text/css", false)]
        [InlineData("GET", "/admin/posts", 200, "text/html", false)]
        [InlineData("GET", "/api/status", 200, "text/html", false)]
        [InlineData("GET", "/logo.png", 200, "text/html", false)]
        [InlineData("GET", "/uploads/photo.jpg", 200, "text/html", false)]
        [InlineData("GET", "/administrator", 200, "text/html", true)]
        public void OnlyPublicHtmlPageViewsAreCounted(string method, string path, int status, string contentType, bool expected)
        {
            Assert.Equal(expected, PulseRules.ShouldCount(method, path, status, contentType));
        }

        [Fact]
        public void MissingContentTypeIsNotCounted()
        {
            Assert.False(PulseRules.ShouldCount("GET", "/", 200, null));
        }

        [Fact]
        public void VisitorHashIsStableWithinADayAndChangesNextDay()
        {
            var today = PulseRules.VisitorHash("secret", "2026-03-01", "10.0.0.5", "Firefox");
            Assert.Equal(today, PulseRules.VisitorHash("secret", "2026-03-01", "10.0.0.5", "Firefox"));
            Assert.NotEqual(today, PulseRules.VisitorHash("secret", "2026-03-02", "10.0.0.5", "Firefox"));
        }

        [Fact]
        public void VisitorHashDependsOnTheSecretAndNeverShowsTheAddress()
        {
            var one = PulseRules.VisitorHash("secret-a", "2026-03-01", "10.0.0.5", "Firefox");
            var two = PulseRules.VisitorHash("secret-b", "2026-03-01", "10.0.0.5", "Firefox");

            Assert.NotEqual(one, two);
            Assert.DoesNotContain("10.0.0.5", one);
            Assert.DoesNotContain("+", one);
            Assert.DoesNotContain("/", one);
        }

        [Fact]
        public void DifferentBrowsersFromTheSameAddressAreDifferentVisitors()
        {
            Assert.NotEqual(
                PulseRules.VisitorHash("s", "2026-03-01", "10.0.0.5", "Firefox"),
                PulseRules.VisitorHash("s", "2026-03-01", "10.0.0.5", "Chrome"));
        }

        [Fact]
        public void NormalizePathDropsTheTrailingSlash()
        {
            Assert.Equal("/blog/hello", PulseRules.NormalizePath("/blog/hello/"));
            Assert.Equal("/", PulseRules.NormalizePath("/"));
            Assert.Equal("/", PulseRules.NormalizePath(string.Empty));
        }

        [Fact]
        public void LastDaysFillsMissingDaysWithZero()
        {
            var today = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
            var totals = new[]
            {
                new DailyTotal { Day = "2026-03-10", Views = 7, Visitors = 3 },
                new DailyTotal { Day = "2026-03-08", Views = 2, Visitors = 1 }
            };

            var rows = PulseRules.LastDays(4, today, totals);

            Assert.Equal(4, rows.Count);
            Assert.Equal(("2026-03-07", 0, 0), rows[0]);
            Assert.Equal(("2026-03-08", 2, 1), rows[1]);
            Assert.Equal(("2026-03-09", 0, 0), rows[2]);
            Assert.Equal(("2026-03-10", 7, 3), rows[3]);
        }

        [Fact]
        public void TopPathsAddsUpDaysAndSortsByViews()
        {
            var rows = new[]
            {
                new PathDay { Day = "2026-03-01", Path = "/a", Views = 3 },
                new PathDay { Day = "2026-03-02", Path = "/a", Views = 4 },
                new PathDay { Day = "2026-03-02", Path = "/b", Views = 9 },
                new PathDay { Day = "2026-03-02", Path = "/c", Views = 1 }
            };

            var top = PulseRules.TopPaths(rows, 2);

            Assert.Equal(new[] { ("/b", 9), ("/a", 7) }, top);
        }

        [Fact]
        public void CutoffDayIsEmptyWhenEverythingIsKept()
        {
            var now = new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
            Assert.Null(PulseRules.CutoffDay(now, 0));
            Assert.Equal("2026-02-08", PulseRules.CutoffDay(now, 30));
        }

        [Fact]
        public void DayUsesIsoFormat()
        {
            Assert.Equal("2026-01-05", PulseRules.Day(new DateTime(2026, 1, 5, 23, 59, 0, DateTimeKind.Utc)));
        }
    }
}
