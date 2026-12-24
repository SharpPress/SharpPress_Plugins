using System.Security.Cryptography;
using System.Text;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace CardToCard
{
    public class CardToCardPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"6\" width=\"18\" height=\"12\" rx=\"2\"/><path d=\"M3 10h18M7 14.500h4\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static TransferService? Transfers { get; private set; }

        public string Name => "Card To Card";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CardToCardPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "cardtocard.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<CardTransfer>();
                await context.Database.CreateIndexAsync<CardTransfer>(nameof(CardTransfer.OrderNumber));
            });
            context.Settings.Expose<CardToCardSettings>("cardtocard.settings.title");
            context.Settings.Setup(nameof(CardToCardSettings.CardNumber), nameof(CardToCardSettings.HolderName));

            var transfers = new TransferService(context.Database, context.Translations, () => context.Settings.Get<CardToCardSettings>(), () => context.Plugins.Get<IShop>(),
                http => context.Plugins.Get<IShopPages>()?.AntiforgeryField(http) ?? string.Empty, Path.Combine(context.DataDirectory, "receipts"), () => DateTime.UtcNow);
            Transfers = transfers;
            context.Plugins.Provide<IPaymentGateway>(transfers, transfers.Id);
            context.MapPost(TransferService.Url + "/{number}", (HttpContext http, string number) => SendAsync(context, transfers, http, number));
            context.MapGet(TransferService.ReceiptUrl + "/{id}", (HttpContext http, int id) => ReceiptAsync(transfers, http, id));
            context.RegisterAdminMenuItem("cardtocard.menu", Icon, "/admin/shop/card-transfers", 20);
            context.Scheduler.Every("cardtocard-unpaid", TimeSpan.FromMinutes(15), _ => transfers.ExpireAsync());
        }

        public static bool KeyMatches(string expected, string? given)
            => expected.Length > 0 && given != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

        private static async Task SendAsync(IPluginContext context, TransferService transfers, HttpContext http, string number)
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

            var file = form.Files.GetFile("receipt");
            byte[] bytes = Array.Empty<byte>();
            var problem = file == null || file.Length == 0 ? "noFile" : file.Length > TransferService.MaxBytes ? "tooBig" : null;
            if (problem == null)
            {
                using var buffer = new MemoryStream();
                await file!.CopyToAsync(buffer, http.RequestAborted);
                bytes = buffer.ToArray();
                problem = await transfers.SendAsync(order, bytes, form["card"].ToString(), form["reference"].ToString());
            }

            http.Response.Redirect($"{http.Request.PathBase}/shop/order/{Uri.EscapeDataString(order.Number)}?key={Uri.EscapeDataString(order.AccessKey)}{(problem == null ? "" : "&receipt=" + problem)}#card-to-card");
        }

        private static async Task ReceiptAsync(TransferService transfers, HttpContext http, int id)
        {
            var (path, type) = await transfers.ReceiptAsync(id);
            if (path == null)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            http.Response.ContentType = type;
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            await http.Response.SendFileAsync(path, http.RequestAborted);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Transfers = null;
            return Task.CompletedTask;
        }
    }
}
