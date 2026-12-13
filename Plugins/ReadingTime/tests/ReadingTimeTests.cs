using Xunit;

namespace ReadingTime.Tests
{
    public class ReadingTimeTests
    {
        private static readonly ReadingTimeSettings Settings = new();

        [Fact]
        public void TagsDoNotCountAsWords()
        {
            Assert.Equal(4, ReadingTimeRules.CountWords("<p>One <strong>two</strong> three</p><p>four</p>"));
        }

        [Fact]
        public void EntitiesAreDecodedBeforeCounting()
        {
            Assert.Equal(2, ReadingTimeRules.CountWords("<p>Tom&amp;Jerry &nbsp; cat</p>"));
        }

        [Theory]
        [InlineData(0, 200, 1)]
        [InlineData(200, 200, 1)]
        [InlineData(201, 200, 2)]
        [InlineData(1000, 10, 20)]
        public void MinutesRoundUpAndNeverDropBelowOne(int words, int speed, int expected)
        {
            Assert.Equal(expected, ReadingTimeRules.Minutes(words, speed));
        }

        [Fact]
        public void OnlyLevelTwoToFourHeadingsAreFound()
        {
            var headings = ReadingTimeRules.FindHeadings("<h1>Title</h1><h2>First</h2><h3>Detail</h3><h5>Small</h5><h4>Deep</h4>");

            Assert.Equal(new[] { 2, 3, 4 }, headings.Select(heading => heading.Level));
            Assert.Equal(new[] { "First", "Detail", "Deep" }, headings.Select(heading => heading.Text));
        }

        [Fact]
        public void ExistingIdsAreKept()
        {
            var headings = ReadingTimeRules.FindHeadings("<h2 id=\"intro\">Hello there</h2>");

            Assert.Equal("intro", Assert.Single(headings).Id);
        }

        [Fact]
        public void SlugsKeepPersianLettersAndAddSuffixesForRepeats()
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var first = ReadingTimeRules.Slug("سلام دنیا", used);
            used.Add(first);
            var second = ReadingTimeRules.Slug("سلام دنیا", used);

            Assert.Equal("سلام-دنیا", first);
            Assert.Equal("سلام-دنیا-2", second);
            Assert.Equal("section", ReadingTimeRules.Slug("!!!", new HashSet<string>()));
        }

        [Fact]
        public void HeadingsGetIdsWhenTheyHaveNone()
        {
            var html = "<h2>Alpha</h2><p>text</p><h3>Beta</h3>";
            var headings = ReadingTimeRules.FindHeadings(html);

            var result = ReadingTimeRules.AddIds(html, headings);

            Assert.Contains("<h2 id=\"alpha\">Alpha</h2>", result);
            Assert.Contains("<h3 id=\"beta\">Beta</h3>", result);
        }

        [Fact]
        public void ShortPostsShowOnlyTheReadingTime()
        {
            var output = ReadingTimeRules.Apply("<p>Short text.</p>", Settings, "{count} min read", "In this post");

            Assert.Contains("1 min read", output);
            Assert.DoesNotContain("<nav class=\"rt-toc\"", output);
            Assert.EndsWith("<p>Short text.</p>", output);
        }

        [Fact]
        public void PostsWithEnoughHeadingsGetAContents()
        {
            var html = "<h2>One</h2><p>a</p><h2>Two</h2><p>b</p><h3>Three</h3>";

            var output = ReadingTimeRules.Apply(html, Settings, "{count} min read", "In this post");

            Assert.Contains("<nav class=\"rt-toc\"", output);
            Assert.Contains("href=\"#one\"", output);
            Assert.Contains("class=\"rt-l3\"", output);
        }

        [Fact]
        public void TheContentsCanBeSwitchedOff()
        {
            var settings = new ReadingTimeSettings { ShowContents = false };
            var output = ReadingTimeRules.Apply("<h2>One</h2><h2>Two</h2><h2>Three</h2>", settings, "{count} min read", "In this post");

            Assert.DoesNotContain("<nav class=\"rt-toc\"", output);
        }

        [Fact]
        public void HeadingTextIsEscapedInTheContents()
        {
            var output = ReadingTimeRules.Contents(new[] { new Heading(2, "<script>x</script>", "safe") }, "In this post");

            Assert.DoesNotContain("<script>", output);
            Assert.Contains("&lt;script&gt;", output);
        }
    }
}
