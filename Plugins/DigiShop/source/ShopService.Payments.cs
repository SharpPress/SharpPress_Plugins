using DigiShop.Extensions;
using DigiShop.Payments;

namespace DigiShop
{
    public sealed record GatewayChoice(IPaymentGateway Gateway, PaymentOffer Offer);

    public sealed partial class ShopService
    {
        public static PaymentTerms Terms(CartView view, decimal total, decimal due, string currency)
            => new(total, due, currency, view.Lines.All(line => line.Product.RequiresShipping));

        public static IReadOnlyList<GatewayChoice> Choices(IEnumerable<IPaymentGateway> gateways, PaymentTerms terms, Action<string> log)
        {
            var choices = new List<GatewayChoice>();
            foreach (var gateway in gateways)
            {
                try
                {
                    var offer = gateway.Offer(terms);
                    offer = offer with { Fee = offer.Available ? Money.Round(Math.Max(0m, offer.Fee), terms.Currency) : 0m };
                    if (!offer.Available && offer.Note.Length == 0)
                        continue;
                    if (offer.Available && !gateway.IsAvailable(new PaymentRequest(string.Empty, terms.Due + offer.Fee, terms.Currency, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)))
                        continue;
                    choices.Add(new GatewayChoice(gateway, offer));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    log($"DigiShop: the payment method '{gateway.Id}' was hidden because it failed: {ex.Message}");
                }
            }

            return choices;
        }

        public IReadOnlyList<GatewayChoice> GatewayChoices(PaymentTerms terms) => Choices(Gateways(), terms, _context.Logger.LogError);

        public IPaymentGateway? GatewayOf(ShopOrder order)
            => Gateways().FirstOrDefault(gateway => gateway.Id.Equals(order.GatewayId, StringComparison.OrdinalIgnoreCase));

        public static string StatusKey(ShopOrder order, IPaymentGateway? gateway)
            => "digishop.status." + (order.Status == OrderStatus.Pending && gateway?.PaidOnDelivery == true ? "Placed" : order.Status.ToString());

        public static string? NextKey(ShopOrder order, IPaymentGateway? gateway)
        {
            if (order.Status != OrderStatus.Pending || gateway == null || (!gateway.PaidOnDelivery && !gateway.WaitsForShop))
                return "digishop.next." + order.Status;
            return gateway.PaidOnDelivery ? "digishop.next.Placed" : null;
        }

        public string StatusText(ShopOrder order) => _context.Translations[StatusKey(order, GatewayOf(order))];

        public bool MailsCustomerOn(OrderStatus status)
            => Settings.EmailCustomers && OrderMail.ConfiguredStatuses(Settings.EmailOnStatuses).Contains(status);

        public async Task<bool> MailCustomerAsync(string orderNumber, string subject, string html)
            => await FindOrderAsync(orderNumber) is { } order && Settings.EmailCustomers && order.Email.Trim().Length > 0
               && await Mailer().SendAsync(order.Email.Trim(), subject, Mailer().Wrap(order, html, false), order.Number);

        public async Task<bool> MailOwnerAsync(string orderNumber, string subject, string html)
        {
            if (await FindOrderAsync(orderNumber) is not { } order)
                return false;
            await AlertAsync("shop", subject, AdminUrl(order), subject, order.CustomerName);
            return Settings.EmailOwner && Settings.OwnerEmail.Trim().Length > 0
                && await Mailer().SendAsync(Settings.OwnerEmail.Trim(), subject, Mailer().Wrap(order, html, true), order.Number);
        }

        private async Task<string> MailSectionsAsync(ShopOrder order, OrderStatus status)
        {
            var html = new System.Text.StringBuilder();
            foreach (var section in _context.Plugins.GetAll<IOrderMailSection>().Distinct())
            {
                try
                {
                    html.Append(await section.MailHtmlAsync(order, status));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _context.Logger.LogError($"DigiShop: an email section failed for {order.Number}: {ex.Message}");
                }
            }

            return html.ToString();
        }
    }
}
