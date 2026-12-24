using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using SharpPress.Models;
using SharpPress.Plugins;

namespace Wishlist
{
    public class WishItem : FeatherData
    {
        [StringLength(80)] public string Owner { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    }

    public class WishShare : FeatherData
    {
        [StringLength(80)] public string Owner { get; set; } = string.Empty;
        [StringLength(64)] public string Key { get; set; } = string.Empty;
    }

    public sealed class WishStore
    {
        public const int MaxItems = 200;
        public const int GuestDays = 180;
        private const string GuestPrefix = "guest:";

        private readonly IPluginDatabase _db;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public WishStore(IPluginDatabase db, Func<DateTime> clock)
        {
            _db = db;
            _clock = clock;
        }

        public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

        public static bool IsToken(string? token) => token is { Length: 48 } && token.All(char.IsAsciiHexDigitLower);

        public static string UserOwner(string username) => "user:" + username.ToLowerInvariant();

        public static string GuestOwner(string token) => GuestPrefix + token;

        public async Task<IReadOnlyList<int>> ProductsAsync(string owner)
            => owner.Length == 0
                ? Array.Empty<int>()
                : (await _db.WhereAsync<WishItem>(item => item.Owner == owner)).OrderByDescending(item => item.AddedAt).ThenByDescending(item => item.Id).Select(item => item.ProductId).Distinct().ToList();

        public async Task<bool?> ToggleAsync(string owner, int productId)
        {
            await _gate.WaitAsync();
            try
            {
                var items = await _db.WhereAsync<WishItem>(item => item.Owner == owner);
                var existing = items.Where(item => item.ProductId == productId).ToList();
                if (existing.Count > 0)
                {
                    foreach (var item in existing)
                        await _db.DeleteAsync<WishItem>(item.Id);
                    return false;
                }

                if (items.Count >= MaxItems)
                    return null;
                await _db.SaveAsync(new WishItem { Owner = owner, ProductId = productId, AddedAt = _clock() });
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task MergeAsync(string guest, string user)
        {
            await _gate.WaitAsync();
            try
            {
                var mine = (await _db.WhereAsync<WishItem>(item => item.Owner == user)).Select(item => item.ProductId).ToHashSet();
                foreach (var item in await _db.WhereAsync<WishItem>(item => item.Owner == guest))
                {
                    if (mine.Count < MaxItems && mine.Add(item.ProductId))
                    {
                        item.Owner = user;
                        await _db.SaveAsync(item);
                    }
                    else
                    {
                        await _db.DeleteAsync<WishItem>(item.Id);
                    }
                }

                foreach (var share in await _db.WhereAsync<WishShare>(share => share.Owner == guest))
                    await _db.DeleteAsync<WishShare>(share.Id);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<string> ShareKeyAsync(string owner)
            => owner.Length == 0 ? string.Empty : (await _db.FindAsync<WishShare>(share => share.Owner == owner))?.Key ?? string.Empty;

        public async Task<string> ShareAsync(string owner)
        {
            if (await ShareKeyAsync(owner) is { Length: > 0 } existing)
                return existing;
            var share = new WishShare { Owner = owner, Key = NewToken() };
            await _db.SaveAsync(share);
            return share.Key;
        }

        public async Task StopSharingAsync(string owner)
        {
            foreach (var share in await _db.WhereAsync<WishShare>(share => share.Owner == owner))
                await _db.DeleteAsync<WishShare>(share.Id);
        }

        public async Task<string> OwnerOfAsync(string key)
            => !IsToken(key) ? string.Empty : (await _db.FindAsync<WishShare>(share => share.Key == key))?.Owner ?? string.Empty;

        public async Task ForgetUserAsync(string username)
        {
            var owner = UserOwner(username);
            foreach (var item in await _db.WhereAsync<WishItem>(item => item.Owner == owner))
                await _db.DeleteAsync<WishItem>(item.Id);
            await StopSharingAsync(owner);
        }

        public async Task CleanAsync()
        {
            var cutoff = _clock().AddDays(-GuestDays);
            foreach (var item in (await _db.WhereAsync<WishItem>(item => item.AddedAt < cutoff)).Where(item => item.Owner.StartsWith(GuestPrefix, StringComparison.Ordinal)))
                await _db.DeleteAsync<WishItem>(item.Id);
        }

        public async Task<IReadOnlyList<(int ProductId, int Count)>> PopularAsync(int count)
            => (await _db.GetAllAsync<WishItem>())
                .GroupBy(item => item.ProductId)
                .Select(group => (group.Key, group.Select(item => item.Owner).Distinct().Count()))
                .OrderByDescending(pair => pair.Item2)
                .ThenBy(pair => pair.Key)
                .Take(count)
                .ToList();
    }
}
