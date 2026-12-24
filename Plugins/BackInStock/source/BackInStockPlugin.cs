using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace BackInStock
{
    public class BackInStockPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M18 9a6 6 0 0 0-12 0c0 6-2.5 7-2.5 7h17S18 15 18 9\"/><path d=\"M10 20a2.2 2.2 0 0 0 4 0\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "Back In Stock";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(BackInStockPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "backinstock.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<StockAlert>();
                await context.Database.CreateIndexAsync<StockAlert>(nameof(StockAlert.Email));
                await context.Database.CreateIndexAsync<StockAlert>(nameof(StockAlert.Token), unique: true);
            });

            var alerts = new StockAlerts(context.Database, context.Translations, () => DateTime.UtcNow);
            var form = new AlertForm(context, alerts);
            form.Map();
            context.Plugins.Provide<IProductSection>(form);
            context.RegisterAdminMenuItem("backinstock.menu", Icon, "/admin/shop/stock-alerts", 15);

            context.Scheduler.Every("backinstock-send", TimeSpan.FromMinutes(5), async token =>
            {
                if (context.Plugins.Get<IShop>() is not { } shop || context.ServiceProvider.GetService<IEmailService>() is not { } email)
                    return;
                var sent = await alerts.SendAsync(shop.ProductInfoAsync,
                    (to, subject, body) => email.SendAsync(to, subject, body, true).WaitAsync(TimeSpan.FromSeconds(15), token),
                    problem => context.Logger.LogWarning($"Back In Stock: an email was not sent: {problem}"), token);
                if (sent > 0)
                    context.Logger.Log($"Back In Stock: sent {sent} emails.");
            });
            context.Scheduler.DailyAt("backinstock-clean", new TimeOnly(3, 20), _ => alerts.CleanAsync());
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }
    }

    public sealed class AlertForm : IProductSection
    {
        public const string Url = "/shop/stock-alert";
        public const string TrapField = "website";

        private readonly IPluginContext _context;
        private readonly StockAlerts _alerts;
        private readonly RequestLimit _limit = new(10, TimeSpan.FromMinutes(10), () => DateTime.UtcNow);

        public AlertForm(IPluginContext context, StockAlerts alerts)
        {
            _context = context;
            _alerts = alerts;
        }

        private ITranslator T => _context.Translations;

        private IShopPages Pages => _context.Plugins.Get<IShopPages>() ?? throw new InvalidOperationException("DigiShop is not running.");

        private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        public ProductPlace Place => ProductPlace.BuyBox;

        public void Map()
        {
            _context.MapPost(Url, SaveAsync);
            _context.MapGet(Url + "/stop/{token}", StopPageAsync);
            _context.MapPost(Url + "/stop/{token}", StopAsync);
        }

        public async Task<string> HtmlAsync(HttpContext http, ProductInfo product)
        {
            var missing = StockAlerts.Missing(product);
            if (missing.Count == 0)
                return string.Empty;

            var email = string.Empty;
            if (http.User.Identity?.IsAuthenticated == true && http.RequestServices.GetService<IUserService>() is { } users)
                email = (await users.GetUserAsync(http.User))?.Email ?? string.Empty;

            var html = new StringBuilder($"<form method=\"post\" action=\"{Url}\" class=\"shop-stock-alert\" hx-boost=\"false\">{Pages.AntiforgeryField(http)}<input type=\"hidden\" name=\"productId\" value=\"{product.Id}\" />");
            html.Append($"<p><strong>{E(T["backinstock.form.title"])}</strong></p>");
            if (missing[0].Id != 0)
            {
                html.Append($"<div class=\"shop-field\"><label for=\"stock-variant\">{E(T["backinstock.form.option"])}</label><select id=\"stock-variant\" name=\"variantId\">");
                foreach (var (id, name) in missing)
                    html.Append($"<option value=\"{id}\">{E(name)}</option>");
                html.Append("</select></div>");
            }
            html.Append($"<div class=\"shop-field\"><label for=\"stock-email\">{E(T["backinstock.form.email"])}</label><input id=\"stock-email\" name=\"email\" type=\"email\" dir=\"ltr\" required maxlength=\"200\" autocomplete=\"email\" value=\"{E(email)}\" /></div>");
            html.Append($"<label class=\"shop-sr\" aria-hidden=\"true\">Website<input name=\"{TrapField}\" tabindex=\"-1\" autocomplete=\"off\" /></label>");
            html.Append($"<p class=\"shop-help\">{E(T["backinstock.form.help"])}</p><button type=\"submit\" class=\"shop-button-quiet\">{E(T["backinstock.form.button"])}</button></form>");
            return html.ToString();
        }

        private Task MessageAsync(HttpContext http, string key, bool ok, string url, int status)
            => Pages.WriteAsync(http, T["backinstock.page.title"],
                $"<header class=\"shop-head\"><h1>{E(T["backinstock.page.title"])}</h1></header><p class=\"shop-notice{(ok ? "" : " shop-notice-error")}\" role=\"{(ok ? "status" : "alert")}\">{E(T[key])}</p><p><a class=\"shop-button\" href=\"{E(url)}\">{E(T["backinstock.page.back"])}</a></p>", status: status);

        private async Task SaveAsync(HttpContext http)
        {
            if (!await Pages.ValidateAsync(http))
                return;

            var form = await http.Request.ReadFormAsync();
            var id = int.TryParse(form["productId"], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            var variantId = int.TryParse(form["variantId"], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedVariant) ? parsedVariant : 0;
            var product = _context.Plugins.Get<IShop>() is { } shop ? (await shop.ProductInfoAsync(new[] { id })).FirstOrDefault() : null;
            var back = product?.Url ?? "/shop";
            if (!string.IsNullOrEmpty(form[TrapField]))
            {
                await MessageAsync(http, "backinstock.result.saved", true, back, StatusCodes.Status200OK);
                return;
            }
            if (!_limit.Allow(http.Connection.RemoteIpAddress?.ToString() ?? string.Empty))
            {
                await MessageAsync(http, "backinstock.result.slow", false, back, StatusCodes.Status429TooManyRequests);
                return;
            }

            var outcome = await _alerts.RequestAsync(form["email"], product, variantId, _context.Pages.SiteUrl(http).TrimEnd('/'));
            var (key, ok, status) = outcome switch
            {
                AlertOutcome.Saved => ("backinstock.result.saved", true, StatusCodes.Status200OK),
                AlertOutcome.AlreadyInStock => ("backinstock.result.inStock", true, StatusCodes.Status200OK),
                AlertOutcome.BadEmail => ("backinstock.result.email", false, StatusCodes.Status422UnprocessableEntity),
                AlertOutcome.TooMany => ("backinstock.result.tooMany", false, StatusCodes.Status409Conflict),
                _ => ("backinstock.result.product", false, StatusCodes.Status404NotFound)
            };
            await MessageAsync(http, key, ok, back, status);
        }

        private async Task StopPageAsync(HttpContext http, string token)
        {
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (await _alerts.FindAsync(token) == null)
            {
                await MessageAsync(http, "backinstock.stop.gone", true, "/shop", StatusCodes.Status404NotFound);
                return;
            }

            await Pages.WriteAsync(http, T["backinstock.page.title"],
                $"<header class=\"shop-head\"><h1>{E(T["backinstock.page.title"])}</h1></header><p>{E(T["backinstock.stop.ask"])}</p><form method=\"post\" action=\"{Url}/stop/{E(token)}\">{Pages.AntiforgeryField(http)}<button type=\"submit\">{E(T["backinstock.stop.button"])}</button></form>");
        }

        private async Task StopAsync(HttpContext http, string token)
        {
            if (!await Pages.ValidateAsync(http))
                return;
            if (await _alerts.FindAsync(token) is { } alert)
                await _context.Database.DeleteAsync<StockAlert>(alert.Id);
            await MessageAsync(http, "backinstock.stop.done", true, "/shop", StatusCodes.Status200OK);
        }
    }
}
