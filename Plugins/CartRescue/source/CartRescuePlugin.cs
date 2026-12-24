using System.Text;
using System.Text.Encodings.Web;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace CartRescue
{
    public class CartRescuePlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M3 4h2l2.4 11.2a2 2 0 0 0 2 1.6h7.7a2 2 0 0 0 2-1.5L20 11\"/><path d=\"M13 10V3M10 6l3-3 3 3\"/><circle cx=\"10\" cy=\"20\" r=\"1\"/><circle cx=\"17\" cy=\"20\" r=\"1\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static RescueStore? Store { get; private set; }

        public string Name => "Cart Rescue";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CartRescuePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "cartrescue.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<RescueCart>();
                await context.Database.CreateTableAsync<RescueOptOut>();
                await context.Database.CreateIndexAsync<RescueCart>(nameof(RescueCart.Email));
                await context.Database.CreateIndexAsync<RescueCart>(nameof(RescueCart.Key), unique: true);
                await context.Database.CreateIndexAsync<RescueOptOut>(nameof(RescueOptOut.EmailHash), unique: true);
            });
            context.Settings.Expose<CartRescueSettings>("cartrescue.settings.title");

            var store = new RescueStore(context.Database, context.Translations, () => DateTime.UtcNow);
            Store = store;
            var pages = new RescuePages(context, store);
            pages.Map();
            context.Plugins.Provide<ICheckoutSection>(pages);
            context.RegisterAdminMenuItem("cartrescue.menu", Icon, "/admin/shop/cart-rescue", 16);

            context.Events.On<OrderPlacedEvent>(async placed =>
            {
                if (context.Plugins.Get<IShop>() is { } shop && await shop.FindOrderAsync(placed.Number) is { } order)
                    await store.OrderedAsync(order.Email, order.Number);
            });
            context.Events.On<OrderPaidEvent>(paid => store.PaidAsync(paid.Number, paid.Total, paid.Currency));

            context.Scheduler.Every("cartrescue-send", TimeSpan.FromMinutes(10), async token =>
            {
                if (context.Plugins.Get<IShop>() is not { } shop || context.ServiceProvider.GetService<IEmailService>() is not { } email)
                    return;
                var sent = await store.SendAsync(shop.FindCartAsync, shop.FormatMoney, context.Settings.Get<CartRescueSettings>(),
                    (to, subject, body) => email.SendAsync(to, subject, body, true).WaitAsync(TimeSpan.FromSeconds(15), token),
                    problem => context.Logger.LogWarning($"Cart Rescue: an email was not sent: {problem}"), token);
                if (sent > 0)
                    context.Logger.Log($"Cart Rescue: sent {sent} emails.");
            });
            context.Scheduler.DailyAt("cartrescue-clean", new TimeOnly(3, 25), _ => store.CleanAsync());
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Store = null;
            return Task.CompletedTask;
        }
    }

    public sealed class RescuePages : ICheckoutSection
    {
        public const string Url = "/shop/cart-rescue";

        private static readonly string Js = Asset("CartRescue.rescue.js");
        private static readonly string Script = $"<script src=\"/cart-rescue-assets/rescue.js?v={AssetFingerprint.Of(Encoding.UTF8.GetBytes(Js))}\" defer></script>";

        private readonly IPluginContext _context;
        private readonly RescueStore _store;

        public RescuePages(IPluginContext context, RescueStore store)
        {
            _context = context;
            _store = store;
        }

        private ITranslator T => _context.Translations;

        private IShopPages Pages => _context.Plugins.Get<IShopPages>() ?? throw new InvalidOperationException("DigiShop is not running.");

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        private static string Asset(string name)
        {
            using var stream = typeof(RescuePages).Assembly.GetManifestResourceStream(name);
            return stream == null ? string.Empty : new StreamReader(stream).ReadToEnd();
        }

        public void Map()
        {
            _context.MapPost(Url, SaveAsync);
            _context.MapGet(Url + "/{key}", OpenAsync);
            _context.MapGet(Url + "/{key}/stop", StopPageAsync);
            _context.MapPost(Url + "/{key}/stop", StopAsync);
            _context.MapGet("/cart-rescue-assets/rescue.js", (HttpContext http) =>
            {
                http.Response.ContentType = "text/javascript; charset=utf-8";
                http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public, max-age=2592000" : "public, max-age=3600";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return http.Response.WriteAsync(Js);
            });
        }

        public Task<string> HtmlAsync(HttpContext http, CartSnapshot cart)
        {
            var ask = _context.Settings.Get<CartRescueSettings>().AskFirst;
            var html = ask
                ? $"<label class=\"shop-check\" data-cart-rescue=\"ask\" hidden><input type=\"checkbox\" name=\"cartRescue\" value=\"1\" /> {E(T["cartrescue.checkout.ask"])}</label>"
                : $"<p class=\"shop-help\" data-cart-rescue=\"tell\" hidden>{E(T["cartrescue.checkout.tell"])}</p>";
            return Task.FromResult(html + Script);
        }

        private async Task SaveAsync(HttpContext http)
        {
            if (!await Pages.ValidateAsync(http))
                return;

            http.Response.StatusCode = StatusCodes.Status204NoContent;
            if (_context.Plugins.Get<IShop>() is not { } shop)
                return;
            var form = await http.Request.ReadFormAsync();
            var token = shop.CartToken(http);
            if (form["remove"] == "1")
                await _store.ForgetCartAsync(token);
            else
                await _store.SaveAsync(form["email"], await shop.FindCartAsync(token), _context.Pages.SiteUrl(http).TrimEnd('/'));
        }

        private async Task OpenAsync(HttpContext http, string key)
        {
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers.CacheControl = "no-store";
            if (await _store.FindAsync(key) is { } row && _context.Plugins.Get<IShop>() is { } shop
                && await shop.OpenCartAsync(http, row.CartToken, _context.Settings.Get<CartRescueSettings>().CouponCode))
                await _store.OpenedAsync(row);
            http.Response.Redirect("/shop/cart");
        }

        private Task PageAsync(HttpContext http, string inner, int status = StatusCodes.Status200OK)
            => Pages.WriteAsync(http, T["cartrescue.stop.title"], $"<header class=\"shop-head\"><h1>{E(T["cartrescue.stop.title"])}</h1></header>{inner}", status: status);

        private async Task StopPageAsync(HttpContext http, string key)
        {
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (await _store.FindAsync(key) == null)
            {
                await PageAsync(http, $"<p>{E(T["cartrescue.stop.gone"])}</p>", StatusCodes.Status404NotFound);
                return;
            }
            await PageAsync(http, $"<p>{E(T["cartrescue.stop.ask"])}</p><form method=\"post\" action=\"{Url}/{E(key)}/stop\">{Pages.AntiforgeryField(http)}<button type=\"submit\">{E(T["cartrescue.stop.button"])}</button></form>");
        }

        private async Task StopAsync(HttpContext http, string key)
        {
            if (!await Pages.ValidateAsync(http))
                return;
            if (await _store.FindAsync(key) is { } row)
                await _store.StopAsync(row);
            await PageAsync(http, $"<p class=\"shop-notice\" role=\"status\">{E(T["cartrescue.stop.done"])}</p>");
        }
    }
}
