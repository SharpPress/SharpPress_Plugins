using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Events;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace LoyaltyPoints
{
    public class LoyaltyPointsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><circle cx=\"12\" cy=\"9\" r=\"6\"/><path d=\"M8.500 14 7 21l5-3 5 3-1.500-7\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static PointsService? Points { get; private set; }

        public string Name => "Loyalty Points";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(LoyaltyPointsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "loyaltypoints.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<LoyaltyEntry>();
                await context.Database.CreateIndexAsync<LoyaltyEntry>(nameof(LoyaltyEntry.Account));
                await context.Database.CreateIndexAsync<LoyaltyEntry>(nameof(LoyaltyEntry.OrderNumber));
            });
            context.Settings.Expose<LoyaltySettings>("loyaltypoints.title");

            var points = new PointsService(context.Database, context.Translations, () => context.Settings.Get<LoyaltySettings>(), () => context.Plugins.Get<IShop>(),
                () => context.Plugins.GetAll<ICreditProducts>().Distinct().ToList(), () => DateTime.UtcNow);
            Points = points;
            context.Plugins.Provide<ICreditSource>(points, PointsService.SourceId);
            context.Events.On<OrderStatusChangedEvent>(changed => points.StatusChangedAsync(changed.Number, changed.Status));
            context.Events.On<UserDeletedEvent>(deleted => points.Ledger.ForgetAsync(Ledger<LoyaltyEntry>.AccountOf(deleted.User.Username)));
            context.RegisterAdminMenuItem("loyaltypoints.title", Icon, "/admin/shop/points", 18);
            context.MapGet(PointsService.PageUrl, async (HttpContext http) =>
            {
                var username = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;
                if (username.Length == 0 || context.Plugins.Get<IShopPages>() is not { } pages)
                {
                    http.Response.Redirect(http.Request.PathBase + "/login?returnUrl=" + Uri.EscapeDataString(http.Request.PathBase + PointsService.PageUrl));
                    return;
                }
                http.Response.Headers.CacheControl = "no-store";
                await pages.WriteAsync(http, context.Translations["loyaltypoints.title"], await points.PageAsync(username), PointsService.SourceId);
            });
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Points = null;
            return Task.CompletedTask;
        }
    }
}
