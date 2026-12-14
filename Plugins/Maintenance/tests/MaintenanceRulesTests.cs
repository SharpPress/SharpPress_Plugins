using Xunit;

namespace Maintenance.Tests
{
    public class MaintenanceRulesTests
    {
        private static MaintenanceSettings On() => new() { Enabled = true };

        [Fact]
        public void VisitorsAreBlockedWhenMaintenanceIsOn()
        {
            Assert.True(MaintenanceRules.ShouldBlock(On(), "/", false, "203.0.113.5"));
        }

        [Fact]
        public void NothingIsBlockedWhenMaintenanceIsOff()
        {
            Assert.False(MaintenanceRules.ShouldBlock(new MaintenanceSettings(), "/", false, "203.0.113.5"));
        }

        [Fact]
        public void AdminsAreNotBlocked()
        {
            Assert.False(MaintenanceRules.ShouldBlock(On(), "/", true, "203.0.113.5"));
        }

        [Theory]
        [InlineData("/admin")]
        [InlineData("/Admin/Posts")]
        [InlineData("/login")]
        [InlineData("/logout")]
        [InlineData("/setup")]
        [InlineData("/health")]
        public void AdminLoginSetupAndHealthPathsStayOpen(string path)
        {
            Assert.False(MaintenanceRules.ShouldBlock(On(), path, false, "203.0.113.5"));
        }

        [Theory]
        [InlineData("/administrator")]
        [InlineData("/loginhelp")]
        [InlineData("/blog/admin")]
        public void SimilarPathsAreStillBlocked(string path)
        {
            Assert.True(MaintenanceRules.ShouldBlock(On(), path, false, "203.0.113.5"));
        }

        [Fact]
        public void ListedAddressesCanSeeTheSite()
        {
            var settings = new MaintenanceSettings { Enabled = true, AllowedIps = "198.51.100.7, ::1" };

            Assert.False(MaintenanceRules.ShouldBlock(settings, "/", false, "198.51.100.7"));
            Assert.False(MaintenanceRules.ShouldBlock(settings, "/", false, "::1"));
            Assert.True(MaintenanceRules.ShouldBlock(settings, "/", false, "198.51.100.8"));
        }

        [Fact]
        public void MappedIpv4AddressesMatchTheirIpv4Form()
        {
            var settings = new MaintenanceSettings { Enabled = true, AllowedIps = "198.51.100.7" };

            Assert.False(MaintenanceRules.ShouldBlock(settings, "/", false, "::ffff:198.51.100.7"));
        }

        [Fact]
        public void MissingAddressesAreBlockedWhenNothingMatches()
        {
            var settings = new MaintenanceSettings { Enabled = true, AllowedIps = "198.51.100.7" };

            Assert.True(MaintenanceRules.ShouldBlock(settings, "/", false, null));
        }

        [Theory]
        [InlineData(true, 503)]
        [InlineData(false, 200)]
        public void TheStatusCodeFollowsTheSetting(bool serviceUnavailable, int expected)
        {
            Assert.Equal(expected, MaintenanceRules.StatusCode(new MaintenanceSettings { SendServiceUnavailable = serviceUnavailable }));
        }

        [Fact]
        public void ThePageEscapesWhatItShows()
        {
            var html = MaintenanceRules.Page(new MaintenanceText("<b>Title</b>", "Hello\n<script>x</script>", "", "en", false));

            Assert.DoesNotContain("<b>Title</b>", html);
            Assert.Contains("&lt;b&gt;Title&lt;/b&gt;", html);
            Assert.Contains("Hello<br>&lt;script&gt;x&lt;/script&gt;", html);
            Assert.DoesNotContain("<script>", html);
        }

        [Fact]
        public void ThePageSetsTheDirectionAndLanguage()
        {
            var html = MaintenanceRules.Page(new MaintenanceText("Title", "Message", "January 2027", "fa", true));

            Assert.Contains("<html lang=\"fa\" dir=\"rtl\">", html);
            Assert.Contains("<p class=\"expected\">January 2027</p>", html);
        }

        [Fact]
        public void TheExpectedLineIsOmittedWhenEmpty()
        {
            var html = MaintenanceRules.Page(new MaintenanceText("Title", "Message", "", "en", false));

            Assert.DoesNotContain("class=\"expected\"", html);
        }
    }
}
