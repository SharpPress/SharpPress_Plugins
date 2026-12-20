using Xunit;

namespace Enamad.Tests
{
    public class EnamadRulesTests
    {
        private const string Official = "<a referrerpolicy='origin' target='_blank' href='https://trustseal.enamad.ir/?id=123456&Code=AbCdEf123XyZ'><img referrerpolicy='origin' src='https://trustseal.enamad.ir/logo.aspx?id=123456&Code=AbCdEf123XyZ' alt='' style='cursor:pointer' code='AbCdEf123XyZ'></a>";

        [Fact]
        public void TheOfficialCodeGivesTheNumberAndTheCode()
        {
            Assert.Equal(("123456", "AbCdEf123XyZ"), EnamadRules.Parse(Official));
        }

        [Fact]
        public void EncodedAmpersandsAreAccepted()
        {
            var pasted = "<a href=\"https://trustseal.enamad.ir/?id=77&amp;Code=Q1w2E3r4T5\">x</a>";

            Assert.Equal(("77", "Q1w2E3r4T5"), EnamadRules.Parse(pasted));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("<script>alert(1)</script>")]
        [InlineData("https://evil.example/?id=1&Code=AbCdEf123")]
        [InlineData("https://trustseal.enamad.ir.evil.example/?id=1&Code=AbCdEf123")]
        [InlineData("http://trustseal.enamad.ir/?id=1&Code=AbCdEf123")]
        [InlineData("https://trustseal.enamad.ir/?id=abc&Code=AbCdEf123")]
        [InlineData("https://trustseal.enamad.ir/?id=1&Code=short")]
        public void AnythingElseGivesNothing(string? pasted)
        {
            Assert.Null(EnamadRules.Parse(pasted));
        }

        [Fact]
        public void OnlyLettersAndDigitsAreTakenAsTheCode()
        {
            Assert.Equal(("1", "AbCdEf123"), EnamadRules.Parse("https://trustseal.enamad.ir/?id=1&Code=AbCdEf123\"onload=\"x"));
        }

        [Fact]
        public void VeryLongTextIsIgnored()
        {
            Assert.Null(EnamadRules.Parse(new string('a', 5000) + Official));
        }

        [Fact]
        public void TheBadgeIsBuiltFromTheNumberAndCodeOnly()
        {
            var html = EnamadRules.Badge("123456", "AbCdEf123XyZ", "Trust \"symbol\" <b>");

            Assert.Contains("href=\"https://trustseal.enamad.ir/?id=123456&amp;Code=AbCdEf123XyZ\"", html);
            Assert.Contains("src=\"https://trustseal.enamad.ir/logo.aspx?id=123456&amp;Code=AbCdEf123XyZ\"", html);
            Assert.Contains("referrerpolicy=\"origin\"", html);
            Assert.Contains("rel=\"noopener\"", html);
            Assert.Contains("alt=\"Trust &quot;symbol&quot; &lt;b&gt;\"", html);
            Assert.DoesNotContain("<b>", html);
        }

        [Fact]
        public void PastedHtmlNeverReachesThePage()
        {
            var settings = new EnamadSettings { Code = "<script>bad()</script>" + Official };

            var html = EnamadRules.Add(string.Empty, settings, "label");

            Assert.DoesNotContain("script", html);
            Assert.DoesNotContain("cursor:pointer", html);
            Assert.Contains("id=123456", html);
        }

        [Fact]
        public void TheSealIsAddedAfterOtherBadges()
        {
            var settings = new EnamadSettings { Code = Official };

            var html = EnamadRules.Add("<a>other</a>", settings, "label");

            Assert.StartsWith("<a>other</a><a class=\"enamad-seal\"", html);
        }

        [Fact]
        public void NothingIsAddedWhenSwitchedOffOrTheCodeIsWrong()
        {
            Assert.Equal("keep", EnamadRules.Add("keep", new EnamadSettings { Enabled = false, Code = Official }, "label"));
            Assert.Equal("keep", EnamadRules.Add("keep", new EnamadSettings { Code = "nothing here" }, "label"));
            Assert.Equal("keep", EnamadRules.Add("keep", new EnamadSettings(), "label"));
        }
    }
}
