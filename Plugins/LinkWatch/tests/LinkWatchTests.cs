using SharpPress.Models;
using Xunit;

namespace LinkWatch.Tests
{
    public class LinkRulesTests
    {
        [Fact]
        public void ExtractsHttpLinksFromHrefAndSrcAndSkipsTheRest()
        {
            var html = "<a href=\"https://example.com/a\">a</a><img src='http://example.org/b.png'><a href=\"/relative\">r</a><a href=\"mailto:x@example.com\">m</a><a href=\"javascript:alert(1)\">j</a>";

            var urls = LinkRules.ExtractUrls(html);

            Assert.Equal(new[] { "https://example.com/a", "http://example.org/b.png" }, urls);
        }

        [Fact]
        public void DuplicatesAreReportedOnce()
        {
            var html = "<a href=\"https://example.com/a\">1</a><a href=\"https://example.com/a\">2</a>";

            Assert.Single(LinkRules.ExtractUrls(html));
        }

        [Fact]
        public void EncodedAmpersandsAreDecoded()
        {
            var urls = LinkRules.ExtractUrls("<a href=\"https://example.com/?a=1&amp;b=2\">x</a>");

            Assert.Equal("https://example.com/?a=1&b=2", urls[0]);
        }

        [Theory]
        [InlineData("http://localhost/x", false)]
        [InlineData("http://printer.local/x", false)]
        [InlineData("http://127.0.0.1/x", false)]
        [InlineData("http://10.1.2.3/x", false)]
        [InlineData("http://192.168.0.5/x", false)]
        [InlineData("http://172.20.0.1/x", false)]
        [InlineData("http://172.40.0.1/x", true)]
        [InlineData("http://169.254.1.1/x", false)]
        [InlineData("https://example.com/x", true)]
        [InlineData("ftp://example.com/x", false)]
        public void PrivateAndNonWebAddressesAreNotChecked(string url, bool expected)
        {
            Assert.Equal(expected, LinkRules.IsCheckable(url));
        }

        [Theory]
        [InlineData(200, "", false)]
        [InlineData(301, "", false)]
        [InlineData(404, "", true)]
        [InlineData(500, "", true)]
        [InlineData(0, "TaskCanceledException", true)]
        [InlineData(0, "", true)]
        public void BrokenLinksAreClassified(int status, string error, bool expected)
        {
            Assert.Equal(expected, LinkRules.IsBroken(status, error));
        }
    }

    public class LinkWatchServiceTests
    {
        private static Post Post(int id, string title, string content) => new() { Id = id, Title = title, Content = content, Status = PostStatus.Published };

        [Fact]
        public async Task EachLinkIsCheckedOnceAndStoredPerPost()
        {
            var db = new MemoryDatabase();
            var checkedUrls = new List<string>();
            var posts = new List<Post>
            {
                Post(1, "First", "<a href=\"https://ok.example/a\">a</a><a href=\"https://bad.example/b\">b</a>"),
                Post(2, "Second", "<a href=\"https://ok.example/a\">a</a>")
            };
            var service = new LinkWatchService(
                db,
                () => Task.FromResult<IReadOnlyList<Post>>(posts),
                url =>
                {
                    checkedUrls.Add(url);
                    return Task.FromResult(url.Contains("bad") ? new CheckOutcome(404, string.Empty) : new CheckOutcome(200, string.Empty));
                },
                () => new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));

            var total = await service.RunAsync(parallel: 2);

            Assert.Equal(3, total);
            Assert.Equal(2, checkedUrls.Distinct().Count());
            Assert.Single(checkedUrls.Where(url => url.Contains("ok.example")));
            var rows = await db.GetAllAsync<LinkCheck>();
            Assert.Equal(3, rows.Count);
            Assert.Single(rows.Where(row => row.Broken));
            Assert.Equal(2, rows.Count(row => row.PostId == 1));
            Assert.Equal(1, rows.Count(row => row.PostId == 2));
        }

        [Fact]
        public async Task ASecondRunReplacesTheOldResults()
        {
            var db = new MemoryDatabase();
            var posts = new List<Post> { Post(1, "First", "<a href=\"https://bad.example/b\">b</a>") };
            var service = new LinkWatchService(
                db,
                () => Task.FromResult<IReadOnlyList<Post>>(posts),
                _ => Task.FromResult(new CheckOutcome(404, string.Empty)),
                () => DateTime.UtcNow);

            await service.RunAsync(parallel: 1);
            await service.RunAsync(parallel: 1);

            Assert.Equal(1, await db.CountAsync<LinkCheck>());
        }

        [Fact]
        public async Task PostsWithoutLinksLeaveNoRows()
        {
            var db = new MemoryDatabase();
            var service = new LinkWatchService(
                db,
                () => Task.FromResult<IReadOnlyList<Post>>(new List<Post> { Post(1, "Plain", "<p>no links</p>") }),
                _ => Task.FromResult(new CheckOutcome(200, string.Empty)),
                () => DateTime.UtcNow);

            Assert.Equal(0, await service.RunAsync(parallel: 1));
            Assert.Equal(0, await db.CountAsync<LinkCheck>());
        }
    }
}
