using System.Security.Cryptography;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace Invoices
{
    public class InvoicesPlugin : IPlugin
    {
        public string Name => "Invoices";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(InvoicesPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "invoices.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<ShopInvoice>();
                await context.Database.CreateIndexAsync<ShopInvoice>(nameof(ShopInvoice.OrderNumber), unique: true);
                await context.Database.CreateIndexAsync<ShopInvoice>(nameof(ShopInvoice.Sequence), unique: true);
            });
            context.Settings.Expose<InvoiceSettings>("invoices.settings.title");
            context.Settings.Setup(nameof(InvoiceSettings.SellerName), nameof(InvoiceSettings.SellerAddress), nameof(InvoiceSettings.TaxId));

            var service = new InvoiceService(context.Database, context.Translations, () => context.Settings.Get<InvoiceSettings>(), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow);
            context.Plugins.Provide<IOrderSection>(service);
            context.Events.On<OrderStatusChangedEvent>(changed => service.StatusChangedAsync(changed.Number, changed.Status));
            context.MapGet(InvoiceService.Url + "/{number}", (HttpContext http, string number) => WriteAsync(context, service, http, number, false));
            context.MapGet(InvoiceService.Url + "/{number}/slip", (HttpContext http, string number) => WriteAsync(context, service, http, number, true));
        }

        private static async Task<bool> IsAdminAsync(HttpContext http)
            => http.User.Identity?.IsAuthenticated == true && http.RequestServices.GetService<IUserService>() is { } users
               && await users.GetUserAsync(http.User) is { } user && user.HasRole(UserRole.Admin);

        public static bool KeyMatches(string expected, string? given)
            => expected.Length > 0 && given != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

        private static async Task WriteAsync(IPluginContext context, InvoiceService service, HttpContext http, string number, bool slip)
        {
            var shop = context.Plugins.Get<IShop>();
            var order = shop == null ? null : await shop.FindOrderAsync(number);
            var allowed = order != null && ((!slip && KeyMatches(order.AccessKey, http.Request.Query["key"].ToString())) || await IsAdminAsync(http));
            var page = !allowed ? null : slip ? await service.SlipAsync(order!, shop!) : await service.InvoiceAsync(order!, shop!);

            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers["X-Robots-Tag"] = "noindex";
            http.Response.Headers.CacheControl = "no-store";
            if (page == null)
            {
                await context.Pages.WriteAsync(http, context.Translations["invoices.missing"], $"<h1>{System.Net.WebUtility.HtmlEncode(context.Translations["invoices.missing"])}</h1><p>{System.Net.WebUtility.HtmlEncode(context.Translations["invoices.missingHelp"])}</p>", StatusCodes.Status404NotFound);
                return;
            }

            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.WriteAsync(page);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
