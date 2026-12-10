using Xunit;

namespace DigiShop.Tests
{
    public sealed class AccountsTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private static async Task<ShopOrder> OrderAsync(MemoryDatabase db, string number, string username, DateTime created, string key = "")
        {
            var order = new ShopOrder { Number = number, AccessKey = string.IsNullOrEmpty(key) ? "key-" + number : key, Username = username, CreatedAt = created, Total = 10m };
            await db.SaveAsync(order);
            return order;
        }

        private static ShopAddress Address(string name, string city = "Tehran", int id = 0, bool isDefault = false) => new()
        {
            Id = id,
            CustomerName = name,
            Address = "Street 1",
            City = city,
            Region = "Region",
            PostalCode = "1234",
            Phone = "0912",
            IsDefault = isDefault
        };

        [Fact]
        public async Task AccountsListsOnlyOwnOrders()
        {
            var db = new MemoryDatabase();
            var accounts = new Accounts(db);
            await OrderAsync(db, "A-1", "ana", Now.AddDays(-2));
            await OrderAsync(db, "A-2", "Ana", Now.AddDays(-1));
            await OrderAsync(db, "B-1", "ben", Now);
            await OrderAsync(db, "G-1", string.Empty, Now);

            Assert.Equal(new[] { "A-2", "A-1" }, (await accounts.OrdersAsync("ana")).Select(order => order.Number));
            Assert.Equal(new[] { "A-2", "A-1" }, (await accounts.OrdersAsync("ANA")).Select(order => order.Number));
            Assert.Empty(await accounts.OrdersAsync(string.Empty));
            Assert.NotNull(await accounts.OrderAsync("ana", "A-1"));
            Assert.Null(await accounts.OrderAsync("ben", "A-1"));
            Assert.Null(await accounts.OrderAsync(string.Empty, "G-1"));
            Assert.Null(await accounts.OrderAsync("ana", "missing"));
        }

        [Fact]
        public async Task AddressRulesDefaultLimitAndOwnership()
        {
            var db = new MemoryDatabase();
            var accounts = new Accounts(db);

            var first = await accounts.SaveAddressAsync("ana", Address("Ana"));
            Assert.Null(first.Problem);
            Assert.True(first.Address!.IsDefault);

            var second = await accounts.SaveAddressAsync("ana", Address("Ana Two", "Shiraz", isDefault: true));
            Assert.True(second.Address!.IsDefault);
            Assert.False((await accounts.AddressesAsync("ana")).Single(address => address.Id == first.Address.Id).IsDefault);
            Assert.Equal(second.Address.Id, (await accounts.AddressesAsync("ana")).First().Id);

            Assert.Equal("digishop.checkout.nameRequired", (await accounts.SaveAddressAsync("ana", Address("  "))).Problem);
            Assert.Equal("digishop.checkout.addressRequired", (await accounts.SaveAddressAsync("ana", Address("Ana", " "))).Problem);

            Assert.Equal("digishop.account.notFound", (await accounts.SaveAddressAsync("ben", Address("Ben", id: first.Address.Id))).Problem);
            Assert.Equal("digishop.account.notFound", (await accounts.SaveAddressAsync("ana", Address("Ana", id: 999))).Problem);
            Assert.False(await accounts.DeleteAddressAsync("ben", first.Address.Id));
            Assert.False(await accounts.SetDefaultAsync("ben", first.Address.Id));

            var lastId = second.Address.Id;
            for (var i = 2; i < Accounts.MaxAddresses; i++)
            {
                var saved = await accounts.SaveAddressAsync("ana", Address("Ana " + i));
                Assert.Null(saved.Problem);
                lastId = saved.Address!.Id;
            }

            Assert.Equal(Accounts.MaxAddresses, (await accounts.AddressesAsync("ana")).Count);
            Assert.Equal("digishop.account.tooManyAddresses", (await accounts.SaveAddressAsync("ana", Address("Extra"))).Problem);
            Assert.Null((await accounts.SaveAddressAsync("ana", Address("Edited", id: first.Address.Id))).Problem);

            Assert.True(await accounts.SetDefaultAsync("ana", first.Address.Id));
            Assert.Equal(new[] { first.Address.Id }, (await accounts.AddressesAsync("ana")).Where(address => address.IsDefault).Select(address => address.Id));

            Assert.True(await accounts.DeleteAddressAsync("ana", first.Address.Id));
            Assert.Equal(Accounts.MaxAddresses - 1, (await accounts.AddressesAsync("ana")).Count);
            Assert.Equal(new[] { lastId }, (await accounts.AddressesAsync("ana")).Where(address => address.IsDefault).Select(address => address.Id));
            Assert.Equal(lastId, (await accounts.AddressesAsync("ana")).First().Id);
        }

        [Fact]
        public async Task ClaimNeedsMatchingKeyAndUnclaimedOrder()
        {
            var db = new MemoryDatabase();
            var accounts = new Accounts(db);
            await OrderAsync(db, "C-1", string.Empty, Now, "secret-key");
            await OrderAsync(db, "C-2", "someone", Now, "other-key");

            Assert.False(await accounts.ClaimOrderAsync("ana", "C-1", "wrong"));
            Assert.False(await accounts.ClaimOrderAsync("ana", "C-1", string.Empty));
            Assert.False(await accounts.ClaimOrderAsync("ana", "C-2", "other-key"));
            Assert.False(await accounts.ClaimOrderAsync("ana", "missing", "secret-key"));
            Assert.False(await accounts.ClaimOrderAsync(string.Empty, "C-1", "secret-key"));
            Assert.Equal(string.Empty, (await db.FindAsync<ShopOrder>(order => order.Number == "C-1"))!.Username);

            Assert.True(await accounts.ClaimOrderAsync("ana", "C-1", "secret-key"));
            Assert.Equal("ana", (await db.FindAsync<ShopOrder>(order => order.Number == "C-1"))!.Username);
            Assert.False(await accounts.ClaimOrderAsync("ben", "C-1", "secret-key"));
            Assert.Equal(new[] { "C-1" }, (await accounts.OrdersAsync("ana")).Select(order => order.Number));
        }
    }
}
