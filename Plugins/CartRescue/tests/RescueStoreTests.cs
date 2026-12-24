using DigiShop.Extensions;
using DigiShop.Tests;
using SharpPress.Localization;
using Xunit;

namespace CartRescue.Tests
{
    public sealed class Text : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key + args;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }

    public class RescueStoreTests
    {
        private readonly MemoryDatabase _db = new();
        private DateTime _now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        private readonly RescueStore _store;
        private readonly CartRescueSettings _settings = new();
        private readonly Dictionary<string, CartSnapshot> _carts = new();
        private readonly List<(string To, string Body)> _mail = new();

        public RescueStoreTests() => _store = new RescueStore(_db, new Text(), () => _now);

        private CartSnapshot Cart(string token, int items = 1)
            => _carts[token] = new CartSnapshot(token, _now, Enumerable.Range(1, items).Select(id => new CartItem(id, 0, "<b>Mug", "/shop/product/mug", string.Empty, 2, 20m)).ToList(), 20m * items);

        private Task<int> Run()
            => _store.SendAsync(token => Task.FromResult(_carts.GetValueOrDefault(token)), amount => amount + " USD", _settings, (to, _, body) => { _mail.Add((to, body)); return Task.CompletedTask; }, _ => { }, CancellationToken.None);

        private async Task<RescueCart> SentRow()
        {
            await _store.SaveAsync("a@b.co", Cart("t1"), "https://shop.test");
            _now = _now.AddHours(5);
            await Run();
            return Assert.Single(await _db.GetAllAsync<RescueCart>());
        }

        [Fact]
        public async Task OneReminderIsSentAfterTheDelay()
        {
            Assert.True(await _store.SaveAsync(" A@B.co", Cart("t1"), "https://shop.test"));
            Assert.Equal(0, await Run());
            _now = _now.AddHours(4);
            Assert.Equal(1, await Run());
            _now = _now.AddDays(1);
            Assert.Equal(0, await Run());

            var row = Assert.Single(await _db.GetAllAsync<RescueCart>());
            var (to, body) = Assert.Single(_mail);
            Assert.Equal("a@b.co", to);
            Assert.Contains($"https://shop.test/shop/cart-rescue/{row.Key}\"", body);
            Assert.Contains($"https://shop.test/shop/cart-rescue/{row.Key}/stop", body);
            Assert.Contains("&lt;b&gt;Mug", body);
            Assert.DoesNotContain("cartrescue.mail.coupon", body);
        }

        [Fact]
        public async Task AChangedCartWaitsAgain()
        {
            await _store.SaveAsync("a@b.co", Cart("t1"), "");
            _now = _now.AddHours(3);
            Cart("t1", 2);
            _now = _now.AddHours(2);
            Assert.Equal(0, await Run());
            _now = _now.AddHours(2);
            Assert.Equal(1, await Run());
        }

        [Fact]
        public async Task EmptyAndMissingCartsAreForgotten()
        {
            Assert.False(await _store.SaveAsync("a@b.co", Cart("empty", 0), ""));
            Assert.False(await _store.SaveAsync("a@b.co", null, ""));
            Assert.False(await _store.SaveAsync("nonsense", Cart("t1"), ""));
            await _store.SaveAsync("a@b.co", Cart("t1"), "");
            _carts.Clear();
            _now = _now.AddHours(5);

            Assert.Equal(0, await Run());
            Assert.Empty(await _db.GetAllAsync<RescueCart>());
        }

        [Fact]
        public async Task CorrectingTheAddressReplacesTheOldOne()
        {
            await _store.SaveAsync("wrong@b.co", Cart("t1"), "");
            await _store.SaveAsync("right@b.co", Cart("t1"), "");
            Assert.Equal("right@b.co", Assert.Single(await _db.GetAllAsync<RescueCart>()).Email);

            await _store.ForgetCartAsync("t1");
            Assert.Empty(await _db.GetAllAsync<RescueCart>());
        }

        [Fact]
        public async Task PlacingTheOrderCancelsTheReminder()
        {
            await _store.SaveAsync("a@b.co", Cart("t1"), "");
            await _store.OrderedAsync("A@b.co", "N1");
            _now = _now.AddHours(5);
            Assert.Equal(0, await Run());
        }

        [Fact]
        public async Task OnlyPaidOrdersAfterOpeningTheLinkCountAsRecovered()
        {
            var row = await SentRow();
            await _store.OrderedAsync("a@b.co", "N0");
            Assert.Equal(string.Empty, row.OrderNumber);

            await _store.OpenedAsync(row);
            await _store.OrderedAsync("a@b.co", "N1");
            Assert.Equal(new RescueNumbers(0, 1, 1, 0, 0m), await _store.NumbersAsync("USD"));
            await _store.PaidAsync("N1", 50m, "USD");
            Assert.Equal(new RescueNumbers(0, 1, 1, 1, 50m), await _store.NumbersAsync("USD"));
            Assert.Equal(0m, (await _store.NumbersAsync("EUR")).Revenue);
        }

        [Fact]
        public async Task TheSameAddressIsLeftAloneForTwoWeeks()
        {
            await SentRow();
            Assert.False(await _store.SaveAsync("a@b.co", Cart("t2"), ""));
            _now = _now.AddDays(RescueStore.QuietDays);
            Assert.True(await _store.SaveAsync("a@b.co", Cart("t2"), ""));
        }

        [Fact]
        public async Task StoppingKeepsOnlyAHash()
        {
            var row = await SentRow();
            await _store.StopAsync(row);

            Assert.Empty(await _db.GetAllAsync<RescueCart>());
            Assert.DoesNotContain("@", Assert.Single(await _db.GetAllAsync<RescueOptOut>()).EmailHash);
            _now = _now.AddDays(100);
            Assert.False(await _store.SaveAsync("A@B.CO", Cart("t3"), ""));
        }

        [Fact]
        public async Task TheCouponIsShownWhenSet()
        {
            _settings.CouponCode = " BACK10 ";
            await SentRow();
            Assert.Contains("BACK10", _mail[0].Body);
        }

        [Fact]
        public async Task OldEntriesAreDeleted()
        {
            await SentRow();
            await _store.SaveAsync("c@d.co", Cart("t9"), "");
            _now = _now.AddDays(RescueStore.GiveUpDays + 1);
            await _store.CleanAsync();
            Assert.NotNull(Assert.Single(await _db.GetAllAsync<RescueCart>()).SentAt);
            _now = _now.AddDays(RescueStore.KeepDays);
            await _store.CleanAsync();
            Assert.Empty(await _db.GetAllAsync<RescueCart>());
        }
    }
}
