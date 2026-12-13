using SharpPress.Models;
using Xunit;

namespace TranslationMap.Tests
{
    public class TranslationRulesTests
    {
        private static IReadOnlyDictionary<int, TranslationLink> Links(params TranslationLink[] links) => links.ToDictionary(link => link.PostId);

        [Theory]
        [InlineData("en", true)]
        [InlineData("pt-br", true)]
        [InlineData("", false)]
        [InlineData("e", false)]
        [InlineData("EN", false)]
        [InlineData("1x", false)]
        [InlineData("english-language-long", false)]
        public void LanguageCodesAreShortAndLowerCase(string code, bool expected)
        {
            Assert.Equal(expected, TranslationRules.IsLanguage(code));
        }

        [Fact]
        public void AValidTranslationHasNoProblem()
        {
            Assert.Null(TranslationRules.Validate(2, "fa", 1, Links()));
        }

        [Fact]
        public void APostCannotBeItsOwnOriginal()
        {
            Assert.Equal("translations.error.self", TranslationRules.Validate(2, "fa", 2, Links()));
        }

        [Fact]
        public void TheOriginalMustNotBeATranslationItself()
        {
            var links = Links(new TranslationLink { PostId = 1, Language = "fa", OriginalPostId = 9 });

            Assert.Equal("translations.error.chain", TranslationRules.Validate(2, "en", 1, links));
        }

        [Fact]
        public void APostWithTranslationsCannotBecomeATranslation()
        {
            var links = Links(new TranslationLink { PostId = 3, Language = "fa", OriginalPostId = 1 });

            Assert.Equal("translations.error.hasTranslations", TranslationRules.Validate(1, "en", 5, links));
        }

        [Fact]
        public void AnInvalidLanguageIsReported()
        {
            Assert.Equal("translations.error.language", TranslationRules.Validate(2, "EN", 0, Links()));
        }

        [Fact]
        public void GroupContainsTheOriginalAndAllItsTranslations()
        {
            var links = Links(
                new TranslationLink { PostId = 2, Language = "fa", OriginalPostId = 1 },
                new TranslationLink { PostId = 3, Language = "de", OriginalPostId = 1 },
                new TranslationLink { PostId = 4, Language = "fr", OriginalPostId = 7 });

            Assert.Equal(new[] { 1, 2, 3 }, TranslationRules.GroupOf(3, links));
            Assert.Equal(new[] { 1, 2, 3 }, TranslationRules.GroupOf(1, links));
            Assert.Equal(new[] { 7, 4 }, TranslationRules.GroupOf(4, links));
        }

        [Fact]
        public void APostWithoutLinksIsItsOwnGroup()
        {
            Assert.Equal(new[] { 8 }, TranslationRules.GroupOf(8, Links()));
        }

        [Fact]
        public void PostPathsFollowThePatternOrTheDefault()
        {
            var post = new Post { Id = 5, Slug = "hello", Type = PostType.BlogPost, PublishedAt = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc) };

            Assert.Equal("/blog/hello", TranslationRules.PostPath(post, string.Empty));
            Assert.Equal("/2026/05/hello", TranslationRules.PostPath(post, "/{year}/{month}/{slug}"));
        }
    }
}
