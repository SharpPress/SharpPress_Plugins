using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.0.0")]

namespace DigiShopTestGateway
{
    public class TestGatewayPlugin : IPlugin
    {
        public string Name => "DigiShop Test Gateway";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(TestGatewayPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "testpay.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            var gateway = new TestGateway(context);
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            context.MapGet("/shop/test-gateway", gateway.PageAsync);
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public sealed class TestGateway : IPaymentGateway
    {
        private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
        private readonly IPluginContext _context;

        public TestGateway(IPluginContext context)
        {
            _context = context;
        }

        public string Id => "test";
        public string Name => _context.Translations["testpay.name"];
        public string Description => _context.Translations["testpay.help"];

        public static string Sign(string order, decimal amount, string result)
        {
            using var hmac = new HMACSHA256(Key);
            var text = $"{order}|{amount.ToString("0.######", CultureInfo.InvariantCulture)}|{result}";
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        public Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            var query = $"order={Uri.EscapeDataString(request.OrderNumber)}&amount={request.Amount.ToString(CultureInfo.InvariantCulture)}&currency={Uri.EscapeDataString(request.Currency)}&return={Uri.EscapeDataString(request.ReturnUrl)}";
            return Task.FromResult(PaymentStart.Redirect($"{request.SiteUrl}/shop/test-gateway?{query}"));
        }

        public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
        {
            var result = callback.Values.GetValueOrDefault("result") ?? string.Empty;
            var token = callback.Values.GetValueOrDefault("token") ?? string.Empty;
            var expected = Sign(callback.OrderNumber, callback.Amount, result);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(token)))
                return Task.FromResult(PaymentResult.Failed(_context.Translations["testpay.badToken"]));

            return Task.FromResult(result == "paid"
                ? PaymentResult.Paid("TEST-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)), _context.Translations["testpay.paidMessage"])
                : PaymentResult.Failed(_context.Translations["testpay.declinedMessage"]));
        }

        public async Task PageAsync(HttpContext http)
        {
            var t = _context.Translations;
            var order = http.Request.Query["order"].ToString();
            var returnUrl = http.Request.Query["return"].ToString();
            var site = _context.Pages.SiteUrl(http).TrimEnd('/');
            var amountText = http.Request.Query["amount"].ToString();
            if (order.Length == 0
                || !decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                || !returnUrl.StartsWith($"{site}/shop/pay/{Id}/return?", StringComparison.Ordinal))
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var shop = _context.Plugins.Get<IShop>();
            string Link(string result) => $"{returnUrl}&result={result}&token={Sign(order, amount, result)}";
            string E(string value) => HtmlEncoder.Default.Encode(value);

            var body = $"""
                <div class="digishop">
                    <h1>{E(t["testpay.title"])}</h1>
                    <p class="shop-notice">{E(t["testpay.warning"])}</p>
                    <p>{E(t.Get("testpay.amount", new { order, amount = shop?.FormatMoney(amount) ?? amountText }))}</p>
                    <p class="shop-actions">
                        <a class="shop-button" href="{E(Link("paid"))}">{E(t["testpay.pay"])}</a>
                        <a class="shop-button shop-button-quiet" href="{E(Link("declined"))}">{E(t["testpay.decline"])}</a>
                    </p>
                </div>
                """;
            await _context.Pages.WritePageAsync(http, new PluginPage
            {
                Title = t["testpay.title"],
                Body = body,
                Head = shop?.AssetsHead ?? string.Empty,
                BodyClass = "digishop-page",
                Robots = "noindex, nofollow"
            });
        }
    }
}
