using System.Security.Cryptography;
using System.Text;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed record AddressResult(ShopAddress? Address, string? Problem);

    public sealed class Accounts(IPluginDatabase db)
    {
        public const int MaxAddresses = 10;

        public static bool Owns(string owner, string username)
            => username.Length > 0 && string.Equals(owner, username, StringComparison.OrdinalIgnoreCase);

        public async Task<IReadOnlyList<ShopOrder>> OrdersAsync(string username)
        {
            if (username.Length == 0)
                return Array.Empty<ShopOrder>();

            var orders = await db.GetAllAsync<ShopOrder>();
            return orders.Where(order => Owns(order.Username, username)).OrderByDescending(order => order.CreatedAt).ThenByDescending(order => order.Id).ToList();
        }

        public async Task<ShopOrder?> OrderAsync(string username, string number)
        {
            var order = await db.FindAsync<ShopOrder>(item => item.Number == number);
            return order != null && Owns(order.Username, username) ? order : null;
        }

        public async Task<IReadOnlyList<ShopAddress>> AddressesAsync(string username)
        {
            var owned = await OwnedAsync(username);
            return owned.OrderByDescending(address => address.IsDefault).ThenByDescending(address => address.CreatedAt).ThenByDescending(address => address.Id).ToList();
        }

        public async Task<AddressResult> SaveAddressAsync(string username, ShopAddress input)
        {
            var name = Clip(input.CustomerName, 120);
            var address = Clip(input.Address, 300);
            var city = Clip(input.City, 120);
            var problem = ShopService.NameProblem(name) ?? ShopService.AddressProblem(address, city);
            if (problem != null)
                return new AddressResult(null, problem);

            var owned = await OwnedAsync(username);
            ShopAddress target;
            if (input.Id == 0)
            {
                if (owned.Count >= MaxAddresses)
                    return new AddressResult(null, "digishop.account.tooManyAddresses");
                target = new ShopAddress { Username = username };
            }
            else
            {
                var existing = owned.FirstOrDefault(item => item.Id == input.Id);
                if (existing == null)
                    return new AddressResult(null, "digishop.account.notFound");
                target = existing;
            }

            target.Label = Clip(input.Label, 60);
            target.CustomerName = name;
            target.Phone = Clip(input.Phone, 50);
            target.Address = address;
            target.City = city;
            target.Region = Clip(input.Region, 120);
            target.PostalCode = Clip(input.PostalCode, 20);
            target.Country = Clip(input.Country, 2);

            var makeDefault = input.IsDefault || owned.Count == 0 || target.IsDefault;
            target.IsDefault = makeDefault;
            if (makeDefault)
            {
                foreach (var other in owned.Where(item => item.Id != target.Id && item.IsDefault))
                {
                    other.IsDefault = false;
                    await db.SaveAsync(other);
                }
            }

            await db.SaveAsync(target);
            return new AddressResult(target, null);
        }

        public async Task<bool> DeleteAddressAsync(string username, int id)
        {
            var owned = await OwnedAsync(username);
            var target = owned.FirstOrDefault(item => item.Id == id);
            if (target == null)
                return false;

            await db.DeleteAsync<ShopAddress>(id);
            if (target.IsDefault)
            {
                var next = owned.Where(item => item.Id != id).OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id).FirstOrDefault();
                if (next != null)
                {
                    next.IsDefault = true;
                    await db.SaveAsync(next);
                }
            }

            return true;
        }

        public async Task<bool> SetDefaultAsync(string username, int id)
        {
            var owned = await OwnedAsync(username);
            if (owned.All(item => item.Id != id))
                return false;

            foreach (var item in owned)
            {
                var isDefault = item.Id == id;
                if (item.IsDefault == isDefault)
                    continue;

                item.IsDefault = isDefault;
                await db.SaveAsync(item);
            }

            return true;
        }

        public async Task<bool> ClaimOrderAsync(string username, string number, string key)
        {
            if (username.Length == 0)
                return false;

            var order = await db.FindAsync<ShopOrder>(item => item.Number == number);
            if (order == null || order.Username.Length > 0 || !KeyMatches(order.AccessKey, key))
                return false;

            order.Username = username;
            await db.SaveAsync(order);
            return true;
        }

        private async Task<List<ShopAddress>> OwnedAsync(string username)
        {
            if (username.Length == 0)
                return new List<ShopAddress>();

            var rows = await db.GetAllAsync<ShopAddress>();
            return rows.Where(address => Owns(address.Username, username)).ToList();
        }

        private static bool KeyMatches(string expected, string? actual)
            => expected.Length > 0 && actual != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));

        private static string Clip(string? value, int max)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length > max ? trimmed[..max] : trimmed;
        }
    }
}
