using DigiShop.Payments;
using Xunit;

namespace DigiShop.Tests
{
    public class PaymentChoicesTests
    {
        private sealed class Gateway : IPaymentGateway
        {
            public string Id { get; init; } = "g";
            public string Name => Id;
            public string Description => string.Empty;
            public Func<PaymentTerms, PaymentOffer> Offers { get; init; } = _ => new PaymentOffer();
            public Func<PaymentRequest, bool> Available { get; init; } = _ => true;
            public bool WaitsForShop { get; init; }
            public bool PaidOnDelivery { get; init; }
            public PaymentOffer Offer(PaymentTerms terms) => Offers(terms);
            public bool IsAvailable(PaymentRequest request) => Available(request);
            public Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
            public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken) => throw new NotSupportedException();
        }

        private static readonly PaymentTerms Terms = new(100m, 60m, "USD", true);

        [Fact]
        public void MethodsThatCannotBeUsedAreHiddenUnlessTheyExplainWhy()
        {
            var log = new List<string>();
            var choices = ShopService.Choices(new IPaymentGateway[]
            {
                new Gateway { Id = "open" },
                new Gateway { Id = "hidden", Offers = _ => new PaymentOffer(false) },
                new Gateway { Id = "limit", Offers = _ => new PaymentOffer(false, 9m, "too small") },
                new Gateway { Id = "currency", Available = _ => false },
                new Gateway { Id = "broken", Offers = _ => throw new InvalidOperationException("boom") }
            }, Terms, log.Add);

            Assert.Equal(new[] { "open", "limit" }, choices.Select(choice => choice.Gateway.Id));
            Assert.Equal(0m, choices[1].Offer.Fee);
            Assert.Single(log);
        }

        [Fact]
        public void FeesAreRoundedNeverNegativeAndPartOfWhatIsAsked()
        {
            PaymentRequest? asked = null;
            var choices = ShopService.Choices(new[]
            {
                new Gateway { Offers = _ => new PaymentOffer(Fee: 1.005m), Available = request => { asked = request; return true; } },
                new Gateway { Offers = _ => new PaymentOffer(Fee: -5m) }
            }, Terms, _ => { });

            Assert.Equal(new[] { 1.01m, 0m }, choices.Select(choice => choice.Offer.Fee));
            Assert.Equal(61.01m, asked!.Amount);
        }

        [Fact]
        public void TheFeeIsAddedToTheTotal()
        {
            var totals = new Totals(100m, 10m, 5m, 0m, 95m, null).WithFee(4m);
            Assert.Equal((4m, 99m), (totals.Fee, totals.Total));
        }

        [Fact]
        public void PendingOrdersAreDescribedByHowTheyArePaid()
        {
            var order = new ShopOrder();
            var delivery = new Gateway { WaitsForShop = true, PaidOnDelivery = true };
            var transfer = new Gateway { WaitsForShop = true };

            Assert.Equal(("digishop.status.Placed", "digishop.next.Placed"), (ShopService.StatusKey(order, delivery), ShopService.NextKey(order, delivery)));
            Assert.Equal(("digishop.status.Pending", (string?)null), (ShopService.StatusKey(order, transfer), ShopService.NextKey(order, transfer)));
            Assert.Equal(("digishop.status.Pending", "digishop.next.Pending"), (ShopService.StatusKey(order, null), ShopService.NextKey(order, null)));
            order.Status = OrderStatus.Shipped;
            Assert.Equal(("digishop.status.Shipped", "digishop.next.Shipped"), (ShopService.StatusKey(order, delivery), ShopService.NextKey(order, delivery)));
        }
    }
}
