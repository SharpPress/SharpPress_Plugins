using Xunit;

namespace AskUs.Tests
{
    public class ContactRulesTests
    {
        [Fact]
        public void ValidMessagePassesWithoutProblems()
        {
            var problems = ContactRules.Validate("Sara", "sara@example.com", "Do you ship to Shiraz?");
            Assert.Empty(problems);
        }

        [Fact]
        public void EmptyNameIsRejected()
        {
            Assert.Contains("askus.error.name", ContactRules.Validate("  ", "a@b.co", "Long enough message"));
        }

        [Fact]
        public void OverlongNameIsRejected()
        {
            var name = new string('n', ContactRules.MaxNameLength + 1);
            Assert.Contains("askus.error.nameLong", ContactRules.Validate(name, "a@b.co", "Long enough message"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("plain")]
        [InlineData("@example.com")]
        [InlineData("a@b")]
        [InlineData("a@@b.com")]
        [InlineData("a b@example.com")]
        [InlineData("a@.example.com")]
        [InlineData("a@example.")]
        public void InvalidEmailsAreRejected(string email)
        {
            Assert.False(ContactRules.IsEmail(email));
        }

        [Fact]
        public void ValidEmailIsAccepted()
        {
            Assert.True(ContactRules.IsEmail("first.last@mail.example.org"));
        }

        [Fact]
        public void ShortBodyIsRejectedAfterTrimming()
        {
            Assert.Contains("askus.error.bodyShort", ContactRules.Validate("Sara", "a@b.co", "   short   "));
        }

        [Fact]
        public void LongBodyIsRejected()
        {
            var body = new string('x', ContactRules.MaxBodyLength + 1);
            Assert.Contains("askus.error.bodyLong", ContactRules.Validate("Sara", "a@b.co", body));
        }

        [Fact]
        public void RateLimiterAllowsUpToTheLimitThenBlocks()
        {
            var now = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
            var limiter = new RateLimiter(() => now);

            Assert.True(limiter.TryHit("1.2.3.4", 2));
            Assert.True(limiter.TryHit("1.2.3.4", 2));
            Assert.False(limiter.TryHit("1.2.3.4", 2));
            Assert.True(limiter.TryHit("5.6.7.8", 2));
        }

        [Fact]
        public void RateLimiterForgetsHitsOlderThanAnHour()
        {
            var now = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
            var limiter = new RateLimiter(() => now);
            Assert.True(limiter.TryHit("ip", 1));
            Assert.False(limiter.TryHit("ip", 1));

            now = now.AddMinutes(61);
            Assert.True(limiter.TryHit("ip", 1));
        }

        [Fact]
        public void ZeroLimitMeansUnlimited()
        {
            var limiter = new RateLimiter(() => DateTime.UtcNow);
            for (var i = 0; i < 50; i++)
                Assert.True(limiter.TryHit("ip", 0));
        }
    }
}
