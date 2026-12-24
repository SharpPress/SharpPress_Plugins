using DigiShop;
using DigiShop.Extensions;
using DigiShop.Tests;
using Xunit;

namespace LoyaltyPoints.Tests
{
    public class PointsServiceTests
    {
        private sealed class Excluded : ICreditProducts
        {
            public Task<IReadOnlyCollection<int>> ProductIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>(new[] { 99 });
        }

        private readonly FakeShop _shop = new();
        private readonly LoyaltySettings _settings = new() { RewardPercent = 10, PointValue = 0.5m };
        private readonly PointsService _points;

        public PointsServiceTests()
            => _points = new PointsService(new MemoryDatabase(), new KeyText(), () => _settings, () => _shop, () => new ICreditProducts[] { new Excluded() }, () => DateTime.UtcNow);

        private Task<decimal> Balance() => _points.Ledger.BalanceAsync("sara");

        [Fact]
        public async Task PaidOrdersEarnOnceAndRefundsTakeItBack()
        {
            _shop.Order("N1", "Sara", OrderStatus.Paid, 20m, (1, 1, 200m), (99, 1, 200m));
            await _points.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Equal(38m, await Balance());

            _settings.RewardPercent = 50;
            await _points.StatusChangedAsync("N1", OrderStatus.Completed);
            Assert.Equal(38m, await Balance());

            await _points.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal(0m, await Balance());
        }

        [Fact]
        public async Task ThePartPaidWithPointsEarnsNothing()
        {
            _shop.Order("N1", "sara", OrderStatus.Paid, 0m, (1, 1, 100m));
            _shop.Credits.Add(new ShopOrderCredit { OrderNumber = "N1", SourceId = PointsService.SourceId, Amount = 40m });
            _shop.Credits.Add(new ShopOrderCredit { OrderNumber = "N1", SourceId = "wallet", Amount = 40m });
            await _points.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Equal(12m, await Balance());
        }

        [Fact]
        public async Task GuestsEarnAfterAddingTheOrderToTheirAccount()
        {
            var order = _shop.Order("N1", "", OrderStatus.Paid, 0m, (1, 1, 100m));
            await _points.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Contains("loyaltypoints.order.guest", await _points.HtmlAsync(order, _shop.Items));

            order.Username = "sara";
            Assert.Contains("loyaltypoints.order.earned", await _points.HtmlAsync(order, _shop.Items));
            await _points.HtmlAsync(order, _shop.Items);
            Assert.Equal(20m, await Balance());
        }

        [Fact]
        public async Task PointsPayAtTheirValueWithinTheLimits()
        {
            Assert.Null(await _points.OfferAsync("", "1", 100m));
            Assert.Null(await _points.OfferAsync("sara", "1", 100m));
            await _points.Ledger.AdjustAsync("sara", 101m, "", "");

            Assert.Equal(50.5m, (await _points.OfferAsync("Sara", "1", 100m))!.Amount);
            _settings.LargestShare = 25;
            Assert.Equal(25m, (await _points.OfferAsync("sara", "1", 100m))!.Amount);
            _settings.MinimumPoints = 200;
            Assert.Equal("loyaltypoints.checkout.tooFew", (await _points.OfferAsync("sara", "1", 100m))!.Problem);
        }

        [Fact]
        public async Task SpendingRoundsUpToWholePointsAndComesBack()
        {
            await _points.Ledger.AdjustAsync("sara", 100m, "", "");
            Assert.Equal(10.2m, await _points.ReserveAsync("N1", "sara", "1", 10.2m));
            Assert.Equal(79m, await Balance());
            Assert.Equal(0m, await _points.ReserveAsync("N2", "sara", "1", 40m));
            await _points.ReleaseAsync("N1");
            Assert.Equal(100m, await Balance());
        }

        [Fact]
        public void NothingIsEarnedWhenTheRewardIsOff()
        {
            _settings.RewardPercent = 0;
            Assert.Equal(0m, _points.PointsFor(1000m));
        }
    }
}
