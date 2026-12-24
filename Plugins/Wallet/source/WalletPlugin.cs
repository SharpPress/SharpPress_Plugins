using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Events;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace Wallet
{
    public class WalletPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M18 7V5a1 1 0 0 0-1-1H5a2 2 0 0 0 0 4h14a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H5a2 2 0 0 1-2-2V6\"/><path d=\"M16 14h.01\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static WalletService? Service { get; private set; }

        public string Name => "Wallet";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(WalletPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "wallet.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<WalletProduct>();
                await context.Database.CreateTableAsync<WalletEntry>();
                await context.Database.CreateIndexAsync<WalletProduct>(nameof(WalletProduct.ProductId), unique: true);
                await context.Database.CreateIndexAsync<WalletEntry>(nameof(WalletEntry.Account));
                await context.Database.CreateIndexAsync<WalletEntry>(nameof(WalletEntry.OrderNumber));
            });
            context.Settings.Expose<WalletSettings>("wallet.title");

            var service = new WalletService(context.Database, context.Translations, () => context.Settings.Get<WalletSettings>(), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow);
            Service = service;
            context.Plugins.Provide<ICreditSource>(service, WalletService.SourceId);
            context.Events.On<OrderStatusChangedEvent>(changed => service.StatusChangedAsync(changed.Number, changed.Status));
            context.Events.On<UserDeletedEvent>(deleted => service.Ledger.ForgetAsync(Ledger<WalletEntry>.AccountOf(deleted.User.Username)));
            context.RegisterAdminMenuItem("wallet.menu", Icon, "/admin/shop/wallets", 19);
            context.MapGet(WalletService.PageUrl, async (HttpContext http) =>
            {
                var username = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;
                if (username.Length == 0 || context.Plugins.Get<IShopPages>() is not { } pages)
                {
                    http.Response.Redirect(http.Request.PathBase + "/login?returnUrl=" + Uri.EscapeDataString(http.Request.PathBase + WalletService.PageUrl));
                    return;
                }
                http.Response.Headers.CacheControl = "no-store";
                await pages.WriteAsync(http, context.Translations["wallet.title"], await service.PageAsync(username, pages.AntiforgeryField(http)), WalletService.SourceId);
            });
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            return Task.CompletedTask;
        }
    }
}
