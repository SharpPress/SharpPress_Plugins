using Xunit;

namespace CookieConsent.Tests
{
    public class CookieConsentRulesTests
    {
        private static readonly CookieConsentText Text = new("We use cookies.", "Privacy policy", "Accept", "Decline", "Cookie settings", "Cookie consent", false);

        [Fact]
        public void NothingIsAddedWhenTheBannerIsOff()
        {
            const string footer = "<footer>x</footer>";

            Assert.Equal(footer, CookieConsentRules.Inject(footer, new CookieConsentSettings { Enabled = false }, Text));
        }

        [Fact]
        public void TheBannerIsAppendedToTheFooter()
        {
            var output = CookieConsentRules.Inject("<footer>x</footer>", new CookieConsentSettings(), Text);

            Assert.StartsWith("<footer>x</footer>", output);
            Assert.Contains("id=\"sp-cookie-consent\"", output);
            Assert.Contains("data-consent=\"accept\"", output);
            Assert.Contains("data-consent=\"decline\"", output);
            Assert.Contains("data-consent=\"manage\"", output);
        }

        [Fact]
        public void ThePolicyLinkAppearsOnlyWhenAnAddressIsSet()
        {
            var withLink = CookieConsentRules.Banner(new CookieConsentSettings { PolicyUrl = "/privacy" }, Text);
            var withoutLink = CookieConsentRules.Banner(new CookieConsentSettings(), Text);

            Assert.Contains("<a href=\"/privacy\">Privacy policy</a>", withLink);
            Assert.DoesNotContain("<a href", withoutLink);
        }

        [Fact]
        public void TextAndAddressesAreEscaped()
        {
            var text = Text with { Message = "<img src=x onerror=alert(1)>" };

            var output = CookieConsentRules.Banner(new CookieConsentSettings { PolicyUrl = "/p\"onmouseover=x" }, text);

            Assert.DoesNotContain("<img src=x", output);
            Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", output);
            Assert.DoesNotContain("href=\"/p\"onmouseover", output);
        }

        [Fact]
        public void TheScriptOnlyActivatesOptInScripts()
        {
            var output = CookieConsentRules.Banner(new CookieConsentSettings(), Text);

            Assert.Contains(CookieConsentRules.ActivationSelector, output);
            Assert.Contains(CookieConsentRules.CookieName, output);
        }

        [Fact]
        public void TheRememberPeriodIsKeptInARange()
        {
            Assert.Contains("var days = 1;", CookieConsentRules.Banner(new CookieConsentSettings { RememberDays = -5 }, Text));
            Assert.Contains("var days = 3650;", CookieConsentRules.Banner(new CookieConsentSettings { RememberDays = 99999 }, Text));
            Assert.Contains("var days = 180;", CookieConsentRules.Banner(new CookieConsentSettings(), Text));
        }

        [Fact]
        public void RightToLeftBannersAreMarked()
        {
            var output = CookieConsentRules.Banner(new CookieConsentSettings(), Text with { RightToLeft = true });

            Assert.Contains("dir=\"rtl\"", output);
        }
    }
}
