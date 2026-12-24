using DigiShop;
using DigiShop.Extensions;
using DigiShop.Tests;
using SharpPress.Localization;
using Xunit;

namespace BackInStock.Tests
{
    public sealed class Text : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => true;
    }

    public class StockAlertsTests
    {
        private readonly MemoryDatabase _db = new();
        private DateTime _now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        private readonly StockAlerts _alerts;
        private readonly List<(string To, string Body)> _mail = new();

        public StockAlertsTests() => _alerts = new StockAlerts(_db, new Text(), () => _now);

        private static ProductInfo Simple(int stock, bool backorders = false)
            => new(new Product { Id = 3, Name = "<Mug>", TrackStock = true, Stock = stock }, "/shop/product/mug", string.Empty, "10", "10", false, stock > 0 || backorders, stock, Array.Empty<ProductVariant>(), Array.Empty<ProductSpec>());

        private static ProductInfo WithOptions(int red, int blue, bool backorders = false)
            => new(new Product { Id = 4, Name = "Shirt", TrackStock = true }, "/shop/product/shirt", string.Empty, "10", "10", false, red + blue > 0 || backorders, red + blue,
                new[] { new ProductVariant { Id = 1, ProductId = 4, Name = "Red", Stock = red }, new ProductVariant { Id = 2, ProductId = 4, Name = "Blue", Stock = blue } }, Array.Empty<ProductSpec>());

        private Task<int> Run(params ProductInfo[] products)
            => _alerts.SendAsync(_ => Task.FromResult<IReadOnlyList<ProductInfo>>(products), (to, _, body) => { _mail.Add((to, body)); return Task.CompletedTask; }, _ => { }, CancellationToken.None);

        [Theory]
        [InlineData("a@b.co", true)]
        [InlineData("a@b", false)]
        [InlineData("a@@b.co", false)]
        [InlineData("a@b.co,c@d.co", false)]
        [InlineData("a b@c.co", false)]
        [InlineData("a@b.co\r\nBcc:x@y.z", false)]
        [InlineData("", false)]
        public void OnlyOnePlainAddressIsAccepted(string email, bool valid) => Assert.Equal(valid, StockAlerts.IsEmail(email));

        [Fact]
        public async Task OneMessageIsSentWhenTheProductReturns()
        {
            Assert.Equal(AlertOutcome.Saved, await _alerts.RequestAsync(" Sara@Mail.com ", Simple(0), 0, "https://shop.test"));
            Assert.Equal(AlertOutcome.Saved, await _alerts.RequestAsync("sara@mail.com", Simple(0), 0, "https://shop.test"));

            Assert.Equal(0, await Run(Simple(0)));
            Assert.Equal(1, await Run(Simple(2)));
            Assert.Equal(0, await Run(Simple(2)));

            var (to, body) = Assert.Single(_mail);
            Assert.Equal("sara@mail.com", to);
            Assert.Contains("https://shop.test/shop/product/mug", body);
            Assert.Contains("https://shop.test/shop/stock-alert/stop/", body);
            Assert.Contains("&lt;Mug&gt;", body);
            Assert.DoesNotContain("<Mug>", body);
            Assert.Contains("dir=\"rtl\"", body);
        }

        [Fact]
        public async Task OptionsAreWatchedOnTheirOwn()
        {
            Assert.Equal(new[] { (2, "Blue") }, StockAlerts.Missing(WithOptions(5, 0)));
            Assert.Equal(AlertOutcome.AlreadyInStock, await _alerts.RequestAsync("a@b.co", WithOptions(5, 0), 1, ""));
            Assert.Equal(AlertOutcome.Saved, await _alerts.RequestAsync("a@b.co", WithOptions(5, 0), 2, ""));
            Assert.Equal(AlertOutcome.NoProduct, await _alerts.RequestAsync("a@b.co", WithOptions(5, 0), 9, ""));
            Assert.Equal(AlertOutcome.NoProduct, await _alerts.RequestAsync("a@b.co", WithOptions(0, 0), 0, ""));

            Assert.Equal(0, await Run(WithOptions(9, 0)));
            Assert.Equal(1, await Run(WithOptions(0, 1)));
        }

        [Fact]
        public void BackordersCountAsAvailable()
        {
            Assert.Empty(StockAlerts.Missing(Simple(0, backorders: true)));
            Assert.Empty(StockAlerts.Missing(WithOptions(0, 0, backorders: true)));
        }

        [Fact]
        public async Task AFailingMailServerIsTriedFiveTimes()
        {
            await _alerts.RequestAsync("a@b.co", Simple(0), 0, "");
            var tries = 0;
            for (var i = 0; i < 8; i++)
                await _alerts.SendAsync(_ => Task.FromResult<IReadOnlyList<ProductInfo>>(new[] { Simple(1) }), (_, _, _) => throw new InvalidOperationException("no mail"), _ => tries++, CancellationToken.None);

            Assert.Equal(StockAlerts.MaxAttempts, tries);
            await _alerts.RequestAsync("a@b.co", Simple(0), 0, "");
            Assert.Equal(1, await Run(Simple(1)));
        }

        [Fact]
        public async Task OneAddressCannotWaitForEverything()
        {
            for (var id = 1; id <= StockAlerts.MaxPerEmail; id++)
                await _db.SaveAsync(new StockAlert { Email = "a@b.co", ProductId = 1000 + id });

            Assert.Equal(AlertOutcome.TooMany, await _alerts.RequestAsync("a@b.co", Simple(0), 0, ""));
        }

        [Fact]
        public async Task OldRequestsAreDeleted()
        {
            await _db.SaveAsync(new StockAlert { Email = "sent@b.co", CreatedAt = _now, SentAt = _now });
            await _db.SaveAsync(new StockAlert { Email = "waiting@b.co", CreatedAt = _now });
            _now = _now.AddDays(StockAlerts.KeepSentDays + 1);
            await _alerts.CleanAsync();
            Assert.Equal("waiting@b.co", Assert.Single(await _db.GetAllAsync<StockAlert>()).Email);
            _now = _now.AddDays(StockAlerts.KeepWaitingDays);
            await _alerts.CleanAsync();
            Assert.Empty(await _db.GetAllAsync<StockAlert>());
        }

        [Fact]
        public void TheLimitOpensAgainAfterTheWindow()
        {
            var limit = new RequestLimit(2, TimeSpan.FromMinutes(10), () => _now);
            Assert.True(limit.Allow("a") && limit.Allow("a"));
            Assert.False(limit.Allow("a"));
            Assert.True(limit.Allow("b"));
            _now = _now.AddMinutes(10);
            Assert.True(limit.Allow("a"));
        }
    }
}
