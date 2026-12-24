using DigiShop.Tests;
using Xunit;

namespace Wishlist.Tests
{
    public class WishStoreTests
    {
        private readonly MemoryDatabase _db = new();
        private DateTime _now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        private readonly WishStore _store;
        private static readonly string User = WishStore.UserOwner("Sara");

        public WishStoreTests() => _store = new WishStore(_db, () => _now);

        [Fact]
        public async Task TheHeartAddsAndRemoves()
        {
            Assert.True(await _store.ToggleAsync(User, 5));
            _now = _now.AddMinutes(1);
            Assert.True(await _store.ToggleAsync(User, 6));
            Assert.Equal(new[] { 6, 5 }, await _store.ProductsAsync(User));
            Assert.False(await _store.ToggleAsync(User, 5));
            Assert.Equal(new[] { 6 }, await _store.ProductsAsync(User));
        }

        [Fact]
        public async Task AFullListRefusesMoreButCanStillRemove()
        {
            for (var id = 1; id <= WishStore.MaxItems; id++)
                await _store.ToggleAsync(User, id);

            Assert.Null(await _store.ToggleAsync(User, 999));
            Assert.False(await _store.ToggleAsync(User, 1));
            Assert.True(await _store.ToggleAsync(User, 999));
        }

        [Fact]
        public async Task SigningInMovesTheGuestListWithoutCopies()
        {
            var guest = WishStore.GuestOwner(WishStore.NewToken());
            await _store.ToggleAsync(guest, 1);
            await _store.ToggleAsync(guest, 2);
            await _store.ShareAsync(guest);
            await _store.ToggleAsync(User, 2);

            await _store.MergeAsync(guest, User);

            Assert.Equal(new[] { 1, 2 }, (await _store.ProductsAsync(User)).OrderBy(id => id));
            Assert.Empty(await _store.ProductsAsync(guest));
            Assert.Equal(string.Empty, await _store.ShareKeyAsync(guest));
        }

        [Fact]
        public async Task AShareLinkWorksUntilItIsStopped()
        {
            var key = await _store.ShareAsync(User);

            Assert.Equal(key, await _store.ShareAsync(User));
            Assert.Equal(User, await _store.OwnerOfAsync(key));
            Assert.Equal(string.Empty, await _store.OwnerOfAsync("x"));
            await _store.StopSharingAsync(User);
            Assert.Equal(string.Empty, await _store.OwnerOfAsync(key));
        }

        [Fact]
        public async Task OldGuestItemsAreCleanedAndAccountsAreKept()
        {
            var guest = WishStore.GuestOwner(WishStore.NewToken());
            await _store.ToggleAsync(guest, 1);
            await _store.ToggleAsync(User, 1);
            _now = _now.AddDays(WishStore.GuestDays + 1);

            await _store.CleanAsync();

            Assert.Empty(await _store.ProductsAsync(guest));
            Assert.Single(await _store.ProductsAsync(User));
        }

        [Fact]
        public async Task ADeletedAccountLeavesNothingBehind()
        {
            await _store.ToggleAsync(User, 1);
            var key = await _store.ShareAsync(User);

            await _store.ForgetUserAsync("SARA");

            Assert.Empty(await _store.ProductsAsync(User));
            Assert.Equal(string.Empty, await _store.OwnerOfAsync(key));
        }

        [Fact]
        public async Task PopularProductsAreCountedByPeople()
        {
            await _store.ToggleAsync(User, 7);
            await _store.ToggleAsync(WishStore.UserOwner("ali"), 7);
            await _store.ToggleAsync(User, 8);

            Assert.Equal(new[] { (7, 2), (8, 1) }, await _store.PopularAsync(5));
        }
    }
}
