using SharpPress.Models;
using Xunit;

namespace Detour.Tests
{
    public class DetourRulesTests
    {
        [Theory]
        [InlineData("/Old-Page/", "/old-page")]
        [InlineData("/", "/")]
        [InlineData("", "/")]
        [InlineData("old", "/old")]
        [InlineData("/%D8%B3%D9%84%D8%A7%D9%85", "/سلام")]
        public void PathsAreNormalizedForComparison(string input, string expected)
        {
            Assert.Equal(expected, DetourRules.NormalizePath(input));
        }

        [Fact]
        public void ValidRedirectHasNoProblem()
        {
            Assert.Null(DetourRules.Validate("/old", "/page/new", 301));
            Assert.Null(DetourRules.Validate("/old", "https://example.com/new", 302));
        }

        [Theory]
        [InlineData("", "/x", "detour.error.source")]
        [InlineData("old", "/x", "detour.error.source")]
        [InlineData("/has space", "/x", "detour.error.source")]
        [InlineData("//evil", "/x", "detour.error.source")]
        [InlineData("/old", "", "detour.error.target")]
        [InlineData("/old", "javascript:alert(1)", "detour.error.target")]
        [InlineData("/old", "//evil.example", "detour.error.target")]
        [InlineData("/old", "/back\\slash", "detour.error.target")]
        [InlineData("/same", "/same/", "detour.error.loop")]
        public void InvalidRedirectsReturnTheProblemKey(string source, string target, string expected)
        {
            Assert.Equal(expected, DetourRules.Validate(source, target, 301));
        }

        [Fact]
        public void OnlyCodes301And302AreAccepted()
        {
            Assert.Equal("detour.error.status", DetourRules.Validate("/old", "/new", 307));
        }

        [Fact]
        public void PostPathUsesTheDefaultPatternWhenEmpty()
        {
            var post = new Post { Id = 3, Slug = "hello", Type = PostType.BlogPost };
            Assert.Equal("/blog/hello", DetourRules.PostPath(post, string.Empty));
        }

        [Fact]
        public void PagesSitAtTheRootWhenAPatternIsSet()
        {
            var page = new Post { Id = 3, Slug = "about", Type = PostType.Page };
            Assert.Equal("/about", DetourRules.PostPath(page, "/{year}/{slug}"));
        }

        [Fact]
        public void PostPathFillsEveryToken()
        {
            var post = new Post
            {
                Id = 42,
                Slug = "news",
                Type = PostType.Article,
                PublishedAt = new DateTime(2026, 3, 5, 10, 0, 0, DateTimeKind.Utc)
            };

            Assert.Equal("/2026/03/05/news/42/article", DetourRules.PostPath(post, "/{year}/{month}/{day}/{slug}/{id}/{type}"));
        }
    }

    public class RedirectStoreTests
    {
        private static readonly DateTime Now = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);

        private static (RedirectStore store, MemoryDatabase db) Create()
        {
            var db = new MemoryDatabase();
            return (new RedirectStore(db, () => Now), db);
        }

        [Fact]
        public async Task SavedRedirectsAreFoundByANormalizedPath()
        {
            var (store, _) = Create();
            await store.SaveAsync("/Old-Page/", "/page/new", 301, automatic: false);

            var found = store.Find("/old-page");
            Assert.NotNull(found);
            Assert.Equal("/page/new", found!.TargetUrl);
            Assert.Equal(301, found.StatusCode);
        }

        [Fact]
        public async Task SavingTheSameSourceUpdatesTheExistingRow()
        {
            var (store, db) = Create();
            await store.SaveAsync("/old", "/a", 301, automatic: false);
            await store.SaveAsync("/old", "/b", 302, automatic: false);

            Assert.Equal(1, await db.CountAsync<Redirect>());
            Assert.Equal("/b", store.Find("/old")!.TargetUrl);
        }

        [Fact]
        public async Task DeletingRemovesTheRedirectFromTheIndex()
        {
            var (store, _) = Create();
            var saved = await store.SaveAsync("/old", "/new", 301, automatic: false);

            Assert.True(await store.DeleteAsync(saved.Id));
            Assert.Null(store.Find("/old"));
            Assert.False(await store.DeleteAsync(saved.Id));
        }

        [Fact]
        public async Task RecordingAVisitCountsIt()
        {
            var (store, _) = Create();
            var saved = await store.SaveAsync("/old", "/new", 301, automatic: false);

            await store.RecordHitAsync(saved);
            await store.RecordHitAsync(saved);

            Assert.Equal(2, store.Find("/old")!.Hits);
            Assert.Equal(Now, store.Find("/old")!.LastHitAt);
        }

        [Fact]
        public async Task ChangingAPostAddressCreatesAnAutomaticRedirect()
        {
            var (store, _) = Create();
            var settings = new DetourSettings { PostPattern = string.Empty, AutoRedirect = true };
            var post = new Post { Id = 7, Slug = "first-name", Type = PostType.BlogPost };
            await store.SyncPostAsync(post, settings);

            post.Slug = "second-name";
            await store.SyncPostAsync(post, settings);

            var redirect = store.Find("/blog/first-name");
            Assert.NotNull(redirect);
            Assert.Equal("/blog/second-name", redirect!.TargetUrl);
            Assert.True(redirect.IsAutomatic);
        }

        [Fact]
        public async Task AutomaticRedirectsCanBeSwitchedOff()
        {
            var (store, _) = Create();
            var settings = new DetourSettings { PostPattern = string.Empty, AutoRedirect = false };
            var post = new Post { Id = 7, Slug = "first-name", Type = PostType.BlogPost };
            await store.SyncPostAsync(post, settings);

            post.Slug = "second-name";
            await store.SyncPostAsync(post, settings);

            Assert.Null(store.Find("/blog/first-name"));
        }

        [Fact]
        public async Task ASavedRedirectIsNotOverwrittenByAnAutomaticOne()
        {
            var (store, _) = Create();
            await store.SaveAsync("/blog/first-name", "/keep-me", 301, automatic: false);
            var settings = new DetourSettings { PostPattern = string.Empty, AutoRedirect = true };
            var post = new Post { Id = 7, Slug = "first-name", Type = PostType.BlogPost };
            await store.SyncPostAsync(post, settings);

            post.Slug = "second-name";
            await store.SyncPostAsync(post, settings);

            Assert.Equal("/keep-me", store.Find("/blog/first-name")!.TargetUrl);
        }

        [Fact]
        public async Task LoadReadsTheSavedRowsBackIntoTheIndex()
        {
            var (store, db) = Create();
            await store.SaveAsync("/old", "/new", 301, automatic: false);

            var fresh = new RedirectStore(db, () => Now);
            await fresh.LoadAsync();

            Assert.Equal("/new", fresh.Find("/old")!.TargetUrl);
        }
    }
}
