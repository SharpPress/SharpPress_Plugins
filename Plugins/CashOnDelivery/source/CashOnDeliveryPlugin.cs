using System.ComponentModel.DataAnnotations;
using System.Net;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace CashOnDelivery
{
    public class CashOnDeliveryPlugin : IPlugin
    {
        public string Name => "Cash On Delivery";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CashOnDeliveryPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "cashondelivery.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<DeliveryPaymentSettings>("cashondelivery.settings.title");
            var gateway = new DeliveryPayments(context.Translations, () => context.Settings.Get<DeliveryPaymentSettings>());
            context.Plugins.Provide<IPaymentGateway>(gateway, gateway.Id);
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }

    public class DeliveryPaymentSettings
    {
        [Display(Name = "cashondelivery.settings.fee", Description = "cashondelivery.settings.feeHelp")]
        [Range(0, 1000000000)]
        public decimal Fee { get; set; }

        [Display(Name = "cashondelivery.settings.percent", Description = "cashondelivery.settings.percentHelp")]
        [Range(0, 100)]
        public decimal FeePercent { get; set; }

        [Display(Name = "cashondelivery.settings.minimum", Description = "cashondelivery.settings.limitHelp")]
        [Range(0, 1000000000000)]
        public decimal Minimum { get; set; }

        [Display(Name = "cashondelivery.settings.maximum", Description = "cashondelivery.settings.limitHelp")]
        [Range(0, 1000000000000)]
        public decimal Maximum { get; set; }

        [Display(Name = "cashondelivery.settings.note", Description = "cashondelivery.settings.noteHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(1000)]
        public string Note { get; set; } = string.Empty;
    }

    public sealed class DeliveryPayments : IPaymentGateway, IOrderSection, IOrderMailSection, IAdminOrderSection
    {
        private readonly ITranslator _t;
        private readonly Func<DeliveryPaymentSettings> _settings;

        public DeliveryPayments(ITranslator translations, Func<DeliveryPaymentSettings> settings)
        {
            _t = translations;
            _settings = settings;
        }

        public string Id => "cod";
        public string Name => _t["cashondelivery.name"];
        public string Description => _t["cashondelivery.help"];
        public bool WaitsForShop => true;
        public bool PaidOnDelivery => true;
        public bool OnTop => true;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        private string Money(decimal amount, string currency) => DigiShop.Money.Format(amount, currency, _t.Culture);

        public PaymentOffer Offer(PaymentTerms terms)
        {
            var settings = _settings();
            if (!terms.AllShipped)
                return new PaymentOffer(false, Note: _t["cashondelivery.limit.shipped"]);
            if (settings.Minimum > 0 && terms.Total < settings.Minimum)
                return new PaymentOffer(false, Note: _t.Get("cashondelivery.limit.minimum", new { amount = Money(settings.Minimum, terms.Currency) }));
            if (settings.Maximum > 0 && terms.Total > settings.Maximum)
                return new PaymentOffer(false, Note: _t.Get("cashondelivery.limit.maximum", new { amount = Money(settings.Maximum, terms.Currency) }));
            return new PaymentOffer(Fee: Math.Max(0m, settings.Fee) + terms.Due * Math.Clamp(settings.FeePercent, 0m, 100m) / 100m);
        }

        public Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
            => Task.FromResult(PaymentStart.Done(PaymentResult.Pending()));

        public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
            => Task.FromResult(PaymentResult.Pending());

        public bool Owes(ShopOrder order)
            => order.GatewayId.Equals(Id, StringComparison.OrdinalIgnoreCase) && order.PaidAt == null
               && order.Status is OrderStatus.Pending or OrderStatus.Processing or OrderStatus.Shipped;

        private string Text(ShopOrder order)
        {
            var note = _settings().Note.Trim();
            return $"<p><strong>{E(_t.Get("cashondelivery.order.pay", new { amount = Money(order.Due(), order.Currency) }))}</strong></p>{(note.Length > 0 ? $"<p dir=\"auto\" style=\"white-space:pre-line\">{E(note)}</p>" : "")}";
        }

        public Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
            => Task.FromResult(Owes(order) ? $"<div class=\"shop-panel\">{Text(order)}</div>" : string.Empty);

        public Task<string> MailHtmlAsync(ShopOrder order, OrderStatus status)
            => Task.FromResult(Owes(order) ? Text(order) : string.Empty);

        public Task<string> HtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
            => Task.FromResult(Owes(order)
                ? $"<p class=\"help\"><strong>{E(_t.Get("cashondelivery.admin.collect", new { amount = Money(order.Due(), order.Currency) }))}</strong> {E(_t["cashondelivery.admin.steps"])}</p>"
                : string.Empty);
    }
}
