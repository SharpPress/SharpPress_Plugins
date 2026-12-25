using DigiShop.Tests;
using SharpPress.Models;
using Xunit;

namespace Forum.Tests
{
    public class ForumServiceTests
    {
        private static readonly User Sara = new() { Username = "sara" };
        private static readonly User Ali = new() { Username = "ali" };
        private static readonly User Mod = new() { Username = "mod", Roles = UserRole.User | UserRole.Moderator };

        private readonly ForumSettings _settings = new() { ApproveFirst = 0, SecondsBetweenPosts = 0, PerPage = 5 };
        private readonly List<ForumNotice> _notices = new();
        private readonly ForumService _forum;
        private DateTime _now = DateTime.UtcNow;

        public ForumServiceTests()
            => _forum = new ForumService(new MemoryDatabase(), () => _settings, notice => { _notices.Add(notice); return Task.CompletedTask; }, () => _now);

        private async Task<ForumBoard> Board(string name = "General", BoardAccess reading = BoardAccess.Everyone, bool staffTopics = false)
        {
            var board = new ForumBoard { Name = name, Reading = reading, StaffTopics = staffTopics };
            Assert.Null(await _forum.SaveBoardAsync(board));
            return board;
        }

        private async Task<ForumTopic> Topic(ForumBoard board, User? user = null)
        {
            var posted = await _forum.StartAsync(board.Id, user ?? Sara, "Hello", "First");
            Assert.Null(posted.Problem);
            return posted.Topic!;
        }

        [Fact]
        public async Task RepliesAreCountedOnTheTopicAndTheBoard()
        {
            var board = await Board();
            var topic = await Topic(board);
            _now = _now.AddMinutes(1);
            var reply = await _forum.ReplyAsync(topic.Id, Ali, "Hi");
            var saved = (await _forum.TopicAsync(topic.Id, null))!.Value;
            Assert.Equal((1, "ali"), (saved.Topic.Replies, saved.Topic.LastAuthor));
            Assert.Equal((1, 2, topic.Id), (saved.Board.Topics, saved.Board.Posts, saved.Board.LastTopicId));

            await _forum.DeletePostAsync(reply.Post!.Id);
            saved = (await _forum.TopicAsync(topic.Id, null))!.Value;
            Assert.Equal((0, "sara"), (saved.Topic.Replies, saved.Topic.LastAuthor));
        }

        [Fact]
        public async Task TheLatestTopicsAreOnlyThoseEveryoneCanRead()
        {
            Assert.Empty(await _forum.LatestAsync(5));
            var open = await Board();
            var first = await Topic(open);
            _now = _now.AddDays(-90);
            var old = await Topic(open, Ali);
            _now = _now.AddDays(90).AddMinutes(1);
            await Topic(await Board("Members", BoardAccess.SignedIn));
            _settings.ApproveFirst = 5;
            await _forum.StartAsync(open.Id, new User { Username = "new" }, "Waiting", "x");

            Assert.Equal(new[] { first.Id, old.Id }, (await _forum.LatestAsync(5)).Select(item => item.Topic.Id));
            Assert.Equal("General", Assert.Single(await _forum.LatestAsync(1)).Board.Name);
        }

        [Fact]
        public async Task BoardsAreOnlyOpenToThoseWhoMayReadThem()
        {
            var members = await Board("Members", BoardAccess.SignedIn);
            var staff = await Board("Staff", BoardAccess.Staff);
            var topic = await Topic(staff, Mod);
            Assert.Empty(await _forum.BoardsAsync(null));
            Assert.Equal(members.Id, Assert.Single(await _forum.BoardsAsync(Sara)).Id);
            Assert.Equal(2, (await _forum.BoardsAsync(Mod)).Count);
            Assert.Null(await _forum.TopicAsync(topic.Id, Sara));
            Assert.Equal("missing", (await _forum.ReplyAsync(topic.Id, Sara, "x")).Problem);
            Assert.Equal("missing", (await _forum.StartAsync(staff.Id, Sara, "x", "x")).Problem);
            Assert.Empty(await _forum.SearchAsync("hello", Sara, 10));
            Assert.Single(await _forum.SearchAsync("hello", Mod, 10));
        }

        [Fact]
        public async Task ANewsBoardTakesTopicsFromStaffOnly()
        {
            var news = await Board("News", staffTopics: true);
            Assert.Equal("missing", (await _forum.StartAsync(news.Id, Sara, "x", "x")).Problem);
            var topic = await Topic(news, Mod);
            Assert.Null((await _forum.ReplyAsync(topic.Id, Sara, "Nice")).Problem);
        }

        [Fact]
        public async Task FirstPostsWaitUntilAModeratorApprovesThem()
        {
            _settings.ApproveFirst = 1;
            var board = await Board();
            var topic = await Topic(board);
            Assert.True(topic.Waiting);
            Assert.Null(await _forum.TopicAsync(topic.Id, null));
            Assert.Null(await _forum.TopicAsync(topic.Id, Ali));
            Assert.NotNull(await _forum.TopicAsync(topic.Id, Sara));
            Assert.Empty(await _forum.TopicsAsync(board, null));
            Assert.Empty(await _forum.SearchAsync("hello", null, 10));
            Assert.Equal("locked", (await _forum.ReplyAsync(topic.Id, Sara, "x")).Problem);

            var (post, _) = Assert.Single(await _forum.WaitingAsync());
            await _forum.ApproveAsync(post.Id);
            Assert.NotNull(await _forum.TopicAsync(topic.Id, null));
            Assert.False((await _forum.ReplyAsync(topic.Id, Sara, "Again")).Post!.Waiting);
            Assert.Equal(new[] { "waiting", "approved", "reply" }, _notices.Select(notice => notice.Kind));
        }

        [Fact]
        public async Task AnUnapprovedMemberCannotPileUpPosts()
        {
            _settings.ApproveFirst = 1;
            var board = await Board();
            for (var i = 0; i < 5; i++)
                await Topic(board);
            Assert.Equal("waiting", (await _forum.StartAsync(board.Id, Sara, "x", "x")).Problem);
        }

        [Fact]
        public async Task LockedTopicsMutedUsersAndFastPostersAreStopped()
        {
            var topic = await Topic(await Board());
            await _forum.ChangeTopicAsync(topic.Id, item => item.Locked = true);
            Assert.Equal("locked", (await _forum.ReplyAsync(topic.Id, Ali, "x")).Problem);
            Assert.Null((await _forum.ReplyAsync(topic.Id, Mod, "x")).Problem);
            await _forum.ChangeTopicAsync(topic.Id, item => item.Locked = false);

            await _forum.MuteAsync("ali", 2, "rude", "mod");
            Assert.Equal("muted", (await _forum.ReplyAsync(topic.Id, Ali, "x")).Problem);
            _now = _now.AddDays(3);
            Assert.Null((await _forum.ReplyAsync(topic.Id, Ali, "x")).Problem);

            _settings.SecondsBetweenPosts = 30;
            Assert.Equal("tooFast", (await _forum.ReplyAsync(topic.Id, Ali, "y")).Problem);
            _now = _now.AddSeconds(31);
            Assert.Null((await _forum.ReplyAsync(topic.Id, Ali, "y")).Problem);
        }

        [Fact]
        public async Task OnlyAuthorsAndStaffEditAndOnlyForAWhile()
        {
            var topic = await Topic(await Board());
            var post = (await _forum.PageAsync(topic, null, 1)).Posts[0].Post;
            Assert.Equal("missing", await _forum.EditAsync(post.Id, Ali, "x", "x"));
            Assert.Null(await _forum.EditAsync(post.Id, Sara, " New  title ", "Changed"));
            var found = (await _forum.PostAsync(post.Id, null))!.Value;
            Assert.Equal(("New title", "Changed", "sara"), (found.Topic.Title, found.Post.Body, found.Post.EditedBy));
            _now = _now.AddMinutes(61);
            Assert.Equal("missing", await _forum.EditAsync(post.Id, Sara, "x", "x"));
            Assert.Null(await _forum.EditAsync(post.Id, Mod, "x", "x"));
        }

        [Fact]
        public async Task ReportsReachTheModeratorsOncePerReader()
        {
            var topic = await Topic(await Board());
            var post = (await _forum.PageAsync(topic, null, 1)).Posts[0].Post;
            Assert.Equal("missing", await _forum.ReportAsync(post.Id, Sara, "mine"));
            Assert.Null(await _forum.ReportAsync(post.Id, Ali, "spam"));
            Assert.Null(await _forum.ReportAsync(post.Id, Ali, "spam"));
            Assert.Single(Assert.Single(await _forum.ReportsAsync()).Reports);
            Assert.Equal(1, await _forum.OpenWorkAsync());
            Assert.Single(_notices, notice => notice.Kind == "report");
            await _forum.DismissAsync(post.Id);
            Assert.Equal(0, await _forum.OpenWorkAsync());
        }

        [Fact]
        public async Task FollowersAreToldOnceUntilTheyComeBack()
        {
            var topic = await Topic(await Board());
            Assert.Equal(new[] { "sara" }, await _forum.TakeReadersAsync(topic.Id, "ali"));
            Assert.Empty(await _forum.TakeReadersAsync(topic.Id, "ali"));
            await _forum.SeenAsync(topic.Id, "sara");
            Assert.Empty(await _forum.TakeReadersAsync(topic.Id, "sara"));
            Assert.Single(await _forum.TakeReadersAsync(topic.Id, "ali"));
            await _forum.SeenAsync(topic.Id, "sara");
            await _forum.WatchAsync(topic.Id, "sara", false);
            Assert.Empty(await _forum.TakeReadersAsync(topic.Id, "ali"));
        }

        [Fact]
        public async Task PagesFollowThePostThatWasAskedFor()
        {
            var topic = await Topic(await Board());
            ForumPost last = null!;
            for (var i = 0; i < 6; i++)
                last = (await _forum.ReplyAsync(topic.Id, Ali, "r" + i)).Post!;
            var page = await _forum.PageAsync(topic, null, 1, last.Id);
            Assert.Equal((2, 2, 2), (page.Page, page.Pages, page.Posts.Count));
            Assert.Equal(7, page.Posts[^1].Number);
            Assert.Equal(2, (await _forum.PageAsync(topic, null, 99)).Page);
        }

        [Fact]
        public async Task MovingAndDeletingKeepTheCountsRight()
        {
            var first = await Board("One");
            var second = await Board("Two");
            var topic = await Topic(first);
            Assert.False(await _forum.DeleteBoardAsync(first.Id));
            await _forum.MoveAsync(topic.Id, second.Id);
            Assert.Equal((0, 1), ((await _forum.BoardAsync("one", null))!.Topics, (await _forum.BoardAsync("two", null))!.Topics));
            Assert.True(await _forum.DeleteBoardAsync(first.Id));
            await _forum.DeletePostAsync((await _forum.PageAsync(topic, null, 1)).Posts[0].Post.Id);
            Assert.Null(await _forum.TopicAsync(topic.Id, null));
            Assert.Equal(0, (await _forum.BoardAsync("two", null))!.LastTopicId);
        }

        [Fact]
        public async Task ADeletedUserLosesTheirNameButNotTheThread()
        {
            var topic = await Topic(await Board());
            await _forum.ForgetAsync("sara");
            Assert.Equal(string.Empty, (await _forum.TopicAsync(topic.Id, null))!.Value.Topic.Author);
            Assert.Empty(await _forum.TakeReadersAsync(topic.Id, "ali"));
        }

        [Fact]
        public async Task BoardAddressesAreCheckedAndSearchIgnoresLetterVariants()
        {
            await Board();
            Assert.Equal("slugTaken", await _forum.SaveBoardAsync(new ForumBoard { Name = "general" }));
            Assert.Equal("slug", await _forum.SaveBoardAsync(new ForumBoard { Name = "Search" }));
            Assert.Equal("name", await _forum.SaveBoardAsync(new ForumBoard { Name = " " }));
            await _forum.StartAsync((await _forum.BoardAsync("general", null))!.Id, Sara, "کتاب خوب", "متنی دربارهٔ بازی");
            Assert.Single(await _forum.SearchAsync("كتاب", null, 5));
            Assert.NotNull(Assert.Single(await _forum.SearchAsync("بازي", null, 5)).Post);
        }
    }

    public class PostTextTests
    {
        [Fact]
        public void NothingFromAPostBecomesHtml()
        {
            foreach (var text in new[] { "<script>x</script>", "**<b>**", "`<i>`", "```\n<img src=x>\n```", "> <a>", "- <u>", "https://x.test/\"onclick=\"a" })
            {
                var html = PostText.Html(text);
                foreach (var tag in new[] { "<script", "<b>", "<i>", "<img", "<a>", "<u>", "\"onclick" })
                    Assert.DoesNotContain(tag, html);
            }
        }

        [Fact]
        public void TheLightMarkupWorks()
        {
            Assert.Equal("<p dir=\"auto\">a<br /><strong>b</strong> <code dir=\"ltr\">c</code></p>", PostText.Html("a\n**b** `c`"));
            Assert.Equal("<blockquote dir=\"auto\">q</blockquote><p dir=\"auto\">x</p>", PostText.Html("> q\nx"));
            Assert.Equal("<ul><li dir=\"auto\">1</li><li dir=\"auto\">2</li></ul>", PostText.Html("- 1\n- 2"));
            Assert.Equal("<pre dir=\"ltr\"><code>**a**\n\n&gt; b</code></pre>", PostText.Html("```\n**a**\n\n> b"));
            Assert.Contains("href=\"https://x.test/a?b=1&amp;c=2\" rel=\"nofollow ugc noopener\"", PostText.Html("see https://x.test/a?b=1&c=2."));
            Assert.DoesNotContain("<a", PostText.Html("javascript:alert(1)"));
        }

        [Fact]
        public void AQuoteLeavesOutOlderQuotes() => Assert.Equal("> **sara**\n> new\n\n", PostText.Quote("sara", "> old\nnew"));
    }
}
