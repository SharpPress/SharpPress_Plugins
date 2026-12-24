using SharpPress.Models;
using Xunit;

namespace InstantSearch.Tests
{
    public class SearchIndexTests
    {
        private static Post Post(int id, string title, string content = "", string excerpt = "", PostType type = PostType.BlogPost, string password = "", PostStatus status = PostStatus.Published)
            => new() { Id = id, Title = title, Slug = "p-" + id, Content = content, Excerpt = excerpt, Type = type, Password = password, Status = status, PublishedAt = DateTime.UtcNow.AddDays(-id) };

        private static string[] Titles(SearchIndex index, string query, bool pages = false) => index.Find(query, pages, 10).Select(item => item.Title).ToArray();

        [Fact]
        public void TitlesComeFirstAndEveryWordMustMatch()
        {
            var index = new SearchIndex(new[] { Post(1, "Tea", "all about green coffee"), Post(2, "Green coffee"), Post(3, "Green tea"), Post(4, "Coffee draft", status: PostStatus.Draft) }, Array.Empty<int>());
            Assert.Equal(new[] { "Green coffee", "Tea" }, Titles(index, "coffee GREEN"));
            Assert.Empty(Titles(index, "coffee missing"));
            Assert.Empty(Titles(index, "  "));
        }

        [Fact]
        public void PagesAndPostsAreKeptApart()
        {
            var index = new SearchIndex(new[] { Post(1, "About coffee", type: PostType.Page), Post(2, "Coffee news") }, Array.Empty<int>());
            Assert.Equal("/page/p-1", Assert.Single(index.Find("coffee", true, 5)).Url);
            Assert.Equal("/blog/p-2", Assert.Single(index.Find("coffee", false, 5)).Url);
        }

        [Theory]
        [InlineData("كتاب", "کتاب")]
        [InlineData("می‌روم", "ميروم")]
        [InlineData("آب", "اب")]
        [InlineData("۱۲ ١", "12 1")]
        [InlineData("Café", "cafe")]
        public void SpellingVariantsAreTheSame(string left, string right) => Assert.Equal(SearchIndex.Normalize(left), SearchIndex.Normalize(right));

        [Fact]
        public void LockedTextCannotBeFound()
        {
            var index = new SearchIndex(new[]
            {
                Post(1, "Protected", "treasure", "treasure", password: "x"),
                Post(2, "Members", "treasure", "teaser"),
                Post(3, "Part", "open [members role=\"Support\"]treasure[/members] end"),
                Post(4, "Unclosed", "open [members]treasure"),
                Post(5, "Nested", "[members]a[members]b[/members]treasure[/members] after")
            }, new[] { 2 });

            Assert.Empty(Titles(index, "treasure"));
            Assert.Equal(new[] { "Nested" }, Titles(index, "after"));
            Assert.Equal(new[] { "Part", "Unclosed" }, Titles(index, "open"));
            Assert.Equal(string.Empty, Assert.Single(index.Find("protected", false, 5)).Detail);
            Assert.Equal("teaser", Assert.Single(index.Find("teaser", false, 5)).Detail);
        }

        [Fact]
        public void MarkupIsNotSearched()
        {
            var index = new SearchIndex(new[] { Post(1, "One", "<style>.hero{}</style><p class=\"hero\">Hi &amp; bye</p>[gallery ids=\"4\"]") }, Array.Empty<int>());
            Assert.Empty(Titles(index, "hero"));
            Assert.Empty(Titles(index, "gallery"));
            Assert.Single(Titles(index, "bye"));
        }

        [Fact]
        public void AnswersFromOtherPluginsAreChecked()
        {
            var group = FoundGroup.From(new { label = "Products", more = "javascript:1", items = new[] { new { title = "Ok", url = "/a", image = "//evil.test/x" }, new { title = "Bad", url = "javascript:alert(1)", image = "" }, new { title = "", url = "/b", image = "" } } }, 5);
            Assert.Equal("Ok", Assert.Single(group!.Items).Title);
            Assert.Equal(string.Empty, group.Items[0].Image);
            Assert.Equal(string.Empty, group.More);
            Assert.Null(FoundGroup.From("text", 5));
            Assert.Null(FoundGroup.From(null, 5));
        }
    }
}
