using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace Wishlist
{
    public class WishlistPlugin : IPlugin
    {
        public string Name => "Wishlist";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(WishlistPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "wishlist.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<WishItem>();
                await db.CreateTableAsync<WishShare>();
                await db.CreateIndexAsync<WishItem>(nameof(WishItem.Owner));
                await db.CreateIndexAsync<WishShare>(nameof(WishShare.Owner));
                await db.CreateIndexAsync<WishShare>(nameof(WishShare.Key), unique: true);
            });

            var store = new WishStore(db, () => DateTime.UtcNow);
            var pages = new WishPages(context, store);
            pages.Map();
            context.Plugins.Provide<IShopAssets>(pages);
            context.Plugins.Provide<IProductCardSection>(pages);
            context.Plugins.Provide<IProductSection>(pages);
            context.Plugins.Provide<IAccountTab>(pages);

            context.Events.On<UserDeletedEvent>(deleted => store.ForgetUserAsync(deleted.User.Username));
            context.Scheduler.DailyAt("wishlist-clean", new TimeOnly(3, 15), _ => store.CleanAsync());
            context.RegisterDashboardWidget("wishlist.dashboard.title", () => DashboardAsync(context, store), 27);
        }

        private static async Task<string> DashboardAsync(IPluginContext context, WishStore store)
        {
            static string E(string value) => HtmlEncoder.Default.Encode(value);
            var t = context.Translations;
            var popular = await store.PopularAsync(5);
            var products = context.Plugins.Get<IShop>() is { } shop
                ? (await shop.ProductInfoAsync(popular.Select(pair => pair.ProductId).ToList())).ToDictionary(product => product.Id)
                : new Dictionary<int, ProductInfo>();
            var rows = popular.Where(pair => products.ContainsKey(pair.ProductId)).ToList();
            if (rows.Count == 0)
                return $"<p>{E(t["wishlist.dashboard.empty"])}</p>";

            var html = new StringBuilder("<dl class=\"details\">");
            foreach (var (id, count) in rows)
                html.Append($"<dt dir=\"auto\"><a href=\"{E(products[id].Url)}\">{E(products[id].Name)}</a></dt><dd>{E(t.Number(count))}</dd>");
            return html.Append("</dl>").ToString();
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
