using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace DigiShop
{
    public class DigiShopPlugin : IPlugin
    {
        private const string BagIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M6 7h12l1 13H5z\"/><path d=\"M9 7a3 3 0 0 1 6 0\"/></svg>";
        private const string OrdersIcon = "<svg viewBox=\"0 0 24 24\"><rect x=\"5\" y=\"3\" width=\"14\" height=\"18\" rx=\"2\"/><path d=\"M9 8h6M9 12h6M9 16h4\"/></svg>";
        private const string SetupIcon = "<svg viewBox=\"0 0 24 24\"><path d=\"M3 7h18M3 12h18M3 17h18\"/><circle cx=\"8\" cy=\"7\" r=\"2\"/><circle cx=\"16\" cy=\"12\" r=\"2\"/><circle cx=\"10\" cy=\"17\" r=\"2\"/></svg>";

        public string Name => "DigiShop";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(DigiShopPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "digishop.description";

        public static IPluginContext? Context { get; private set; }
        public static ShopService? Shop { get; private set; }

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<ShopCategory>();
                await db.CreateTableAsync<Product>();
                await db.CreateTableAsync<ProductVariant>();
                await db.CreateTableAsync<ShopOrder>();
                await db.CreateTableAsync<ShopOrderItem>();
                await db.CreateTableAsync<Coupon>();
                await db.CreateTableAsync<ShippingMethod>();
                await db.CreateTableAsync<TaxRate>();
                await db.CreateTableAsync<ShopCart>();
                await db.CreateIndexAsync<Product>(nameof(Product.Slug), unique: true);
                await db.CreateIndexAsync<ShopOrder>(nameof(ShopOrder.Number), unique: true);
                await db.CreateIndexAsync<ShopCart>(nameof(ShopCart.Token), unique: true);
            });
            await db.MigrateAsync(2, () => UpgradeCatalogAsync(db));

            var shop = new ShopService(context);
            Shop = shop;

            context.Settings.Expose<ShopSettings>("digishop.settings.title");
            context.Settings.Setup(nameof(ShopSettings.Currency));
            context.Plugins.Provide<IShop>(shop);
            context.Templates.OnApply(async template =>
            {
                var problems = await new ShopImporter(db).ImportAsync(template.Data);
                shop.NotifyCatalogChanged();
                return problems;
            });

            new Storefront(context, shop).Map();

            context.RegisterAdminMenuItem("digishop.menu.products", BagIcon, "/admin/shop/products", 10);
            context.RegisterAdminMenuItem("digishop.menu.orders", OrdersIcon, "/admin/shop/orders", 11);
            context.RegisterAdminMenuItem("digishop.menu.setup", SetupIcon, "/admin/shop/setup", 12);
            context.RegisterDashboardWidget("digishop.dashboard.title", () => DashboardAsync(shop), 20);

            context.Scheduler.DailyAt("digishop-old-carts", new TimeOnly(3, 0), async _ =>
            {
                var cutoff = DateTime.UtcNow.AddDays(-30);
                foreach (var cart in await db.WhereAsync<ShopCart>(cart => cart.UpdatedAt < cutoff))
                    await db.DeleteAsync<ShopCart>(cart.Id);
            });

            context.Logger.Log("DigiShop: the shop is open at /shop.");
        }

        public static async Task UpgradeCatalogAsync(IPluginDatabase db)
        {
            await db.CreateTableAsync<Product>();
            await db.CreateTableAsync<ShopCategory>();
            await db.CreateTableAsync<ShopOrder>();
            await db.CreateTableAsync<ProductImage>();
            await db.CreateTableAsync<ProductAttribute>();
            await db.CreateIndexAsync<ProductImage>(nameof(ProductImage.ProductId));
            await db.CreateIndexAsync<ProductAttribute>(nameof(ProductAttribute.ProductId));

            var sold = new Dictionary<int, int>();
            foreach (var order in await db.GetAllAsync<ShopOrder>())
            {
                order.SalesCounted = Pricing.CountsAsSold(order.Status);
                if (order.SalesCounted)
                {
                    foreach (var item in await db.WhereAsync<ShopOrderItem>(item => item.OrderId == order.Id))
                        sold[item.ProductId] = sold.GetValueOrDefault(item.ProductId) + item.Quantity;
                }
                await db.SaveAsync(order);
            }

            foreach (var product in await db.GetAllAsync<Product>())
            {
                product.Brand ??= string.Empty;
                product.SoldCount = sold.GetValueOrDefault(product.Id);
                await db.SaveAsync(product);
            }

            foreach (var category in await db.GetAllAsync<ShopCategory>())
            {
                category.Description ??= string.Empty;
                category.ImageUrl ??= string.Empty;
                await db.SaveAsync(category);
            }
        }


        private static async Task<string> DashboardAsync(ShopService shop)
        {
            var t = Context!.Translations;
            var orders = await Context.Database.GetAllAsync<ShopOrder>();
            var since = DateTime.UtcNow.AddDays(-30);
            var recent = orders.Where(order => order.CreatedAt >= since && order.Status is not (OrderStatus.Cancelled or OrderStatus.Failed or OrderStatus.Refunded or OrderStatus.Pending)).ToList();
            var waiting = orders.Count(order => order.Status is OrderStatus.Paid or OrderStatus.Processing);
            var variants = await shop.AllVariantsAsync();
            var lowStock = (await Context.Database.WhereAsync<Product>(product => product.TrackStock)).Count(product => ShopService.StockOf(product, variants[product.Id]) <= shop.Settings.LowStockThreshold);
            string Encode(string value) => System.Text.Encodings.Web.HtmlEncoder.Default.Encode(value);

            return $"""
                <dl class="details">
                    <dt>{Encode(t["digishop.dashboard.sales"])}</dt><dd>{Encode(shop.FormatMoney(recent.Sum(order => order.Total)))}</dd>
                    <dt>{Encode(t["digishop.dashboard.orders"])}</dt><dd>{Encode(t.Number(recent.Count))}</dd>
                    <dt>{Encode(t["digishop.dashboard.toShip"])}</dt><dd><a href="/admin/shop/orders">{Encode(t.Number(waiting))}</a></dd>
                    <dt>{Encode(t["digishop.dashboard.lowStock"])}</dt><dd><a href="/admin/shop/products?lowStock=true">{Encode(t.Number(lowStock))}</a></dd>
                </dl>
                """;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Shop = null;
            Context = null;
            return Task.CompletedTask;
        }
    }
}
