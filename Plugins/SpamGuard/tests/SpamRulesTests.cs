using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace SpamGuard.Tests
{
    public class SpamRulesTests
    {
        private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        private static Submission Form(DateTime? issued, bool hasToken = true, params (string Key, string Value)[] fields)
            => new("/contact", fields.ToDictionary(field => field.Key, field => field.Value), issued, hasToken, Now);

        [Theory]
        [InlineData("/contact", true)]
        [InlineData("/contact/", true)]
        [InlineData("/CONTACT", true)]
        [InlineData("/shop/product/red-shoes/review", true)]
        [InlineData("/shop/product/review", false)]
        [InlineData("/shop/cart/add", false)]
        [InlineData("/contact/extra", false)]
        public void OnlyListedAddressesAreGuarded(string path, bool expected)
            => Assert.Equal(expected, SpamRules.IsGuarded(path, SpamRules.DefaultPaths));

        [Fact]
        public void AnHonestFormPasses()
            => Assert.Null(SpamRules.Check(Form(Now.AddSeconds(-30), true, ("body", "Hello, see https://site.test")), new SpamGuardSettings()));

        [Fact]
        public void AFilledTrapIsSpam()
            => Assert.Equal("trap", SpamRules.Check(Form(Now.AddMinutes(-1), true, (SpamRules.TrapField, "x")), new SpamGuardSettings()));

        [Fact]
        public void TimeIsChecked()
        {
            var settings = new SpamGuardSettings { MinSeconds = 5 };

            Assert.Equal("tooFast", SpamRules.Check(Form(Now.AddSeconds(-2)), settings));
            Assert.Equal("expired", SpamRules.Check(Form(Now.AddDays(-3)), settings));
            Assert.Equal("badToken", SpamRules.Check(Form(null), settings));
            Assert.Null(SpamRules.Check(Form(null, false), settings));
            Assert.Equal("noToken", SpamRules.Check(Form(null, false), new SpamGuardSettings { RequireScript = true }));
        }

        [Fact]
        public void LinksAndWordsAreLimited()
        {
            var settings = new SpamGuardSettings { MaxLinks = 1, BlockedWords = "casino\n\n  cheap pills " };

            Assert.Equal("links", SpamRules.Check(Form(Now.AddMinutes(-1), true, ("body", "http://a.test www.b.test")), settings));
            Assert.Equal("words", SpamRules.Check(Form(Now.AddMinutes(-1), true, ("name", "Best CASINO")), settings));
            Assert.Equal("words", SpamRules.Check(Form(Now.AddMinutes(-1), true, ("body", "buy cheap pills")), settings));
            Assert.Null(SpamRules.Check(Form(Now.AddMinutes(-1), true, ("__RequestVerificationToken", "http://a http://b http://c")), settings));
        }

        [Fact]
        public void TheLimiterCountsPerHour()
        {
            var now = Now;
            var limiter = new HourlyLimiter(() => now);

            Assert.True(limiter.TryHit("a", 2));
            Assert.True(limiter.TryHit("a", 2));
            Assert.False(limiter.TryHit("a", 2));
            Assert.True(limiter.TryHit("b", 2));
            Assert.True(limiter.TryHit("a", 0));
            now = now.AddHours(1);
            Assert.True(limiter.TryHit("a", 2));
        }

        [Fact]
        public void TokensRoundTripAndForgeriesFail()
        {
            var codec = TokenCodec.From(new EphemeralDataProtectionProvider());

            Assert.Equal(Now, codec.Read(codec.Issue(Now)));
            Assert.Null(codec.Read("forged"));
            Assert.Null(new TokenCodec(value => value, value => "not a number").Read("x"));
            Assert.Null(new TokenCodec(value => value, value => throw new FormatException()).Read("x"));
        }

        [Fact]
        public void TheScriptCarriesOnlyASafeToken()
        {
            var script = TokenCodec.Script("ab-_9'</script>");

            Assert.Contains("var token = 'ab-_9script';", script);
            Assert.Contains(SpamRules.TokenField, script);
            Assert.Contains(SpamRules.TrapField, script);
        }
    }
}
