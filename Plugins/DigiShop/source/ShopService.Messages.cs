using System.Text.Json;
using DigiShop.Extensions;

namespace DigiShop
{
    public sealed class ShopMessage
    {
        public string Username { get; set; } = string.Empty;
        public string[] Products { get; set; } = Array.Empty<string>();
        public string Query { get; set; } = string.Empty;
        public int Limit { get; set; }

        private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

        public static ShopMessage From(object? payload)
        {
            if (payload == null)
                return new ShopMessage();
            var json = payload is JsonElement element ? element.GetRawText() : JsonSerializer.Serialize(payload);
            return JsonSerializer.Deserialize<ShopMessage>(json, Options) ?? new ShopMessage();
        }
    }

    public sealed class ShopTab : IAccountTab
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
    }

    public sealed partial class ShopService
    {
        public const string AlertMessage = "site.alert";
        public const string TabsMessage = "digishop.accountTabs";

        public void HandleMessages()
        {
            _context.Plugins.Handle("digishop.bought", async payload => await BoughtAsync(ShopMessage.From(payload)));
            _context.Plugins.Handle("digishop.products", async payload => await NamedProductsAsync(ShopMessage.From(payload).Products));
            _context.Plugins.Handle("digishop.orders", async payload => await OrdersOfAsync(ShopMessage.From(payload).Username));
            _context.Plugins.Handle("site.search", async payload => await FindProductsAsync(ShopMessage.From(payload)));
        }

        public static bool IsPaidFor(ShopOrder order) => Pricing.CountsAsSold(order.Status) && order.PaidAt != null;

        private static bool Names(string key, Product product)
            => key.Trim() is { Length: > 0 } wanted && (product.Slug.Equals(wanted, StringComparison.OrdinalIgnoreCase) || product.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == wanted);

        private async Task<bool> BoughtAsync(ShopMessage message)
        {
            var username = message.Username;
            if (username.Length == 0 || message.Products.Length == 0)
                return false;
            var wanted = (await Db.GetAllAsync<Product>()).Where(product => message.Products.Any(key => Names(key, product))).Select(product => product.Id).ToHashSet();
            if (wanted.Count == 0)
                return false;
            foreach (var order in (await Db.WhereAsync<ShopOrder>(order => order.Username == username)).Where(IsPaidFor))
                if ((await OrderItemsAsync(order.Id)).Any(item => wanted.Contains(item.ProductId)))
                    return true;
            return false;
        }

        private async Task<object> NamedProductsAsync(string[] keys)
        {
            var index = await Catalog.IndexAsync();
            return index.Products.Where(item => keys.Any(key => Names(key, item.Product))).Select(InfoOf)
                .Select(product => new { id = product.Id, name = product.Name, url = product.Url, price = product.Price }).ToList();
        }

        private async Task<object> OrdersOfAsync(string username)
            => username.Length == 0
                ? Array.Empty<object>()
                : (await Db.WhereAsync<ShopOrder>(order => order.Username == username)).OrderByDescending(order => order.Id).Take(50)
                    .Select(order => new { number = order.Number, status = StatusText(order), placed = order.CreatedAt, url = "/shop/account/order/" + Uri.EscapeDataString(order.Number), adminUrl = "/admin/shop/orders?number=" + Uri.EscapeDataString(order.Number) }).ToList();

        private async Task<object?> FindProductsAsync(ShopMessage message)
        {
            var index = await Catalog.IndexAsync();
            var found = index.Browse(new CatalogQuery { Search = message.Query.Length > 100 ? message.Query[..100] : message.Query, Page = 1 });
            if (CatalogIndex.Words(message.Query).Count == 0 || found.Items.Count == 0)
                return null;
            return new
            {
                label = _context.Translations["digishop.menu.products"],
                order = 10,
                more = "/shop/search?q=" + Uri.EscapeDataString(message.Query),
                items = found.Items.Take(Math.Clamp(message.Limit, 1, 12)).Select(InfoOf).Select(product => new { title = product.Name, url = product.Url, image = product.Image, detail = product.Price }).ToList()
            };
        }

        public async Task AlertAsync(string kind, string title, string path, params string[] lines)
        {
            try
            {
                await _context.Plugins.BroadcastAsync(AlertMessage, new { kind, title, lines = lines.Where(line => line.Length > 0).ToArray(), url = SiteUrl.Length > 0 ? SiteUrl + path : string.Empty });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogError($"DigiShop: an alert was not passed on: {ex.Message}");
            }
        }

        public static string AdminUrl(ShopOrder order) => "/admin/shop/orders?number=" + Uri.EscapeDataString(order.Number);

        public async Task<IReadOnlyList<IAccountTab>> MessageTabsAsync()
        {
            var tabs = new List<IAccountTab>();
            foreach (var answer in await _context.Plugins.BroadcastAsync(TabsMessage))
            {
                try
                {
                    if (answer != null && JsonSerializer.Deserialize<ShopTab>(JsonSerializer.Serialize(answer), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) is { Key.Length: > 0, Url.Length: > 0 } tab)
                        tabs.Add(tab);
                }
                catch (JsonException ex)
                {
                    _context.Logger.LogWarning($"DigiShop: an account tab from another plugin could not be read: {ex.Message}");
                }
            }

            return tabs;
        }
    }
}
