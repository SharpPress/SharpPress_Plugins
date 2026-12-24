using System.Security.Cryptography;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace ReturnsDesk
{
    public class ReturnsDeskPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M8 5L4 9l4 4\"/><path d=\"M4 9h10a5.500 5.500 0 0 1 0 11H8\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static ReturnService? Returns { get; private set; }

        public string Name => "Returns Desk";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ReturnsDeskPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "returnsdesk.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<ReturnRequest>();
                await context.Database.CreateTableAsync<ReturnLine>();
                await context.Database.CreateTableAsync<ReturnWindow>();
                await context.Database.CreateIndexAsync<ReturnRequest>(nameof(ReturnRequest.OrderNumber));
                await context.Database.CreateIndexAsync<ReturnRequest>(nameof(ReturnRequest.Username));
                await context.Database.CreateIndexAsync<ReturnLine>(nameof(ReturnLine.ReturnId));
                await context.Database.CreateIndexAsync<ReturnWindow>(nameof(ReturnWindow.OrderNumber), unique: true);
            });
            context.Settings.Expose<ReturnSettings>("returnsdesk.settings.title");

            var returns = new ReturnService(context.Database, context.Translations, () => context.Settings.Get<ReturnSettings>(), () => context.Plugins.Get<IShop>(),
                http => context.Plugins.Get<IShopPages>()?.AntiforgeryField(http) ?? string.Empty, () => DateTime.UtcNow);
            Returns = returns;
            context.Plugins.Provide<IOrderSection>(returns);
            context.Events.On<OrderStatusChangedEvent>(changed => returns.StatusChangedAsync(changed.Number, changed.Status));
            context.MapGet(ReturnService.Url, (HttpContext http) => PageAsync(context, returns, http));
            context.MapPost(ReturnService.Url + "/{number}", (HttpContext http, string number) => PostAsync(context, returns, http, number, false));
            context.MapPost(ReturnService.Url + "/{number}/cancel", (HttpContext http, string number) => PostAsync(context, returns, http, number, true));
            context.RegisterAdminMenuItem("returnsdesk.menu", Icon, "/admin/shop/returns", 21);
        }

        public static bool KeyMatches(string expected, string? given)
            => expected.Length > 0 && given != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

        private static async Task PageAsync(IPluginContext context, ReturnService returns, HttpContext http)
        {
            var username = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name ?? string.Empty : string.Empty;
            if (username.Length == 0)
            {
                http.Response.Redirect($"{http.Request.PathBase}/login?returnUrl={Uri.EscapeDataString(http.Request.PathBase + ReturnService.Url)}");
                return;
            }

            if (context.Plugins.Get<IShopPages>() is { } pages)
                await pages.WriteAsync(http, context.Translations["returnsdesk.title"], await returns.AccountHtmlAsync(http, username), returns.Key);
        }

        private static async Task PostAsync(IPluginContext context, ReturnService returns, HttpContext http, string number, bool cancel)
        {
            if (context.Plugins.Get<IShopPages>() is not { } pages || context.Plugins.Get<IShop>() is not { } shop || !await pages.ValidateAsync(http))
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var order = await shop.FindOrderAsync(number);
            if (order == null || !KeyMatches(order.AccessKey, form["key"].ToString()))
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var quantities = form.Where(pair => pair.Key.StartsWith("return-", StringComparison.Ordinal))
                .Select(pair => (Id: int.TryParse(pair.Key[7..], out var id) ? id : 0, Quantity: int.TryParse(pair.Value, out var quantity) ? quantity : 0))
                .Where(pair => pair.Id > 0 && pair.Quantity > 0).GroupBy(pair => pair.Id).ToDictionary(group => group.Key, group => group.First().Quantity);
            var result = cancel
                ? await returns.CancelAsync(order, int.TryParse(form["id"], out var id) ? id : 0)
                : await returns.RequestAsync(order, quantities, form["reason"].ToString(), form["comment"].ToString());
            http.Response.Redirect($"{http.Request.PathBase}/shop/order/{Uri.EscapeDataString(order.Number)}?key={Uri.EscapeDataString(order.AccessKey)}&returns={result}#returns");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Returns = null;
            return Task.CompletedTask;
        }
    }
}
