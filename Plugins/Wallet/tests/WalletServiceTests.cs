using DigiShop;
using DigiShop.Tests;
using Xunit;

namespace Wallet.Tests
{
    public class WalletServiceTests
    {
        private readonly MemoryDatabase _db = new();
        private readonly FakeShop _shop = new();
        private readonly WalletSettings _settings = new();
        private readonly WalletService _wallet;

        public WalletServiceTests()
        {
            _wallet = new WalletService(_db, new KeyText(), () => _settings, () => _shop, () => DateTime.UtcNow);
            _db.SaveAsync(new WalletProduct { ProductId = 5 }).Wait();
        }

        private Task<decimal> Balance() => _wallet.Ledger.BalanceAsync("sara");

        [Fact]
        public async Task ATopUpIsAddedOnceAndRemovedWithTheOrder()
        {
            _shop.Order("N1", "Sara", OrderStatus.Paid, 30m, (5, 2, 100m), (6, 1, 100m));
            await _wallet.StatusChangedAsync("N1", OrderStatus.Paid);
            await _wallet.StatusChangedAsync("N1", OrderStatus.Completed);
            Assert.Equal(180m, await Balance());

            await _wallet.StatusChangedAsync("N1", OrderStatus.Cancelled);
            Assert.Equal(0m, await Balance());
        }

        [Fact]
        public async Task RefundsGoIntoTheWalletOnlyWhenTurnedOn()
        {
            var order = _shop.Order("N1", "sara", OrderStatus.Refunded, 0m, (6, 1, 100m));
            order.Credit = 40m;
            await _wallet.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal(0m, await Balance());

            _settings.RefundToWallet = true;
            await _wallet.StatusChangedAsync("N1", OrderStatus.Refunded);
            await _wallet.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal(60m, await Balance());

            await _wallet.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Equal(0m, await Balance());
        }

        [Fact]
        public async Task UnpaidOrdersAreNotRefunded()
        {
            _settings.RefundToWallet = true;
            _shop.Order("N1", "sara", OrderStatus.Refunded, 0m, (6, 1, 100m)).PaidAt = null;
            await _wallet.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal(0m, await Balance());
        }

        [Fact]
        public async Task ARefundedTopUpLeavesTheMoneyInTheWalletOnce()
        {
            _settings.RefundToWallet = true;
            _shop.Order("N1", "sara", OrderStatus.Paid, 0m, (5, 1, 100m));
            await _wallet.StatusChangedAsync("N1", OrderStatus.Paid);
            await _wallet.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal(100m, await Balance());
        }

        [Fact]
        public async Task GuestTopUpsWaitForAnAccount()
        {
            var order = _shop.Order("N1", "", OrderStatus.Paid, 0m, (5, 1, 100m));
            await _wallet.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Contains("wallet.order.guest", await _wallet.HtmlAsync(order, _shop.Items));
            order.Username = "sara";
            await _wallet.HtmlAsync(order, _shop.Items);
            await _wallet.HtmlAsync(order, _shop.Items);
            Assert.Equal(100m, await Balance());
        }

        [Fact]
        public async Task SpendingNeedsEnoughMoneyAndComesBack()
        {
            Assert.Null(await _wallet.OfferAsync("", "1", 50m));
            Assert.Null(await _wallet.OfferAsync("sara", "1", 50m));
            await _wallet.Ledger.AdjustAsync("sara", 30m, "", "");
            Assert.Equal(30m, (await _wallet.OfferAsync("SARA", "1", 50m))!.Amount);
            Assert.Equal(30m, await _wallet.ReserveAsync("N1", "sara", "1", 30m));
            Assert.Equal(0m, await _wallet.ReserveAsync("N2", "sara", "1", 1m));
            await _wallet.ReleaseAsync("N1");
            Assert.Equal(30m, await Balance());
        }
    }
}
