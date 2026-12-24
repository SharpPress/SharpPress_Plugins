using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace OrderTracking
{
    public class OrderTrackingPlugin : IPlugin
    {
        public string Name => "Order Tracking";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(OrderTrackingPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "ordertracking.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<OrderShipment>();
                await context.Database.CreateIndexAsync<OrderShipment>(nameof(OrderShipment.OrderNumber));
            });
            context.Settings.Expose<TrackingSettings>("ordertracking.settings.title");

            var tracking = new TrackingService(context.Database, context.Translations, () => context.Settings.Get<TrackingSettings>(), () => context.Plugins.Get<IShop>(),
                http => context.Plugins.Get<IShopPages>()?.AntiforgeryField(http) ?? string.Empty, () => DateTime.UtcNow);
            context.Plugins.Provide<IOrderSection>(tracking);
            context.MapPost(TrackingService.Url + "/{number}", (HttpContext http, string number) => PostAsync(context, tracking, http, number, false));
            context.MapPost(TrackingService.Url + "/{number}/remove", (HttpContext http, string number) => PostAsync(context, tracking, http, number, true));
        }

        private static async Task PostAsync(IPluginContext context, TrackingService tracking, HttpContext http, string number, bool remove)
        {
            if (context.Plugins.Get<IShopPages>() is not { } pages || !await pages.ValidateAsync(http))
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var result = remove
                ? await tracking.RemoveAsync(number, int.TryParse(form["id"], out var id) ? id : 0)
                : await tracking.AddAsync(number, form["carrier"].ToString(), form["code"].ToString(), form["shipped"] == "1", form["email"] == "1");
            http.Response.Redirect($"{http.Request.PathBase}/admin/shop/orders?number={Uri.EscapeDataString(number)}&tracking={result}#order-tracking");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
