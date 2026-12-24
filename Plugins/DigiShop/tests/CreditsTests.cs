using DigiShop.Extensions;
using Xunit;

namespace DigiShop.Tests
{
    public class TestEntry : LedgerEntry
    {
    }

    public class CreditsTests
    {
        private sealed class Source : ICreditSource
        {
            public Source(string id, decimal balance, string problem = "")
            {
                Id = id;
                _balance = balance;
                _problem = problem;
            }

            private readonly decimal _balance;
            private readonly string _problem;
            public string Id { get; }
            public string Label => Id;
            public bool NeedsCode => true;
            public Task<CreditOffer?> OfferAsync(string username, string input, decimal due) => Task.FromResult<CreditOffer?>(new CreditOffer(_balance, string.Empty, _problem));
            public Task<decimal> ReserveAsync(string orderNumber, string username, string input, decimal amount) => Task.FromResult(amount);
            public Task ReleaseAsync(string orderNumber) => Task.CompletedTask;
        }

        private static Dictionary<string, string> Use(params string[] ids) => ids.ToDictionary(id => id, _ => "1");

        private static Ledger<TestEntry> NewLedger() => new(new MemoryDatabase(), () => DateTime.UtcNow);

        [Fact]
        public async Task SourcesAreUsedInTurnAndNeverPayTooMuch()
        {
            var plan = await CreditPlan.BuildAsync(new[] { new Source("a", 30.999m), new Source("b", 500m) }, "", Use("a", "b"), 100m, 2);

            Assert.Equal(new[] { 30.99m, 69.01m }, plan.Lines.Select(line => line.Amount));
            Assert.True(plan.CoversAll);
        }

        [Fact]
        public async Task UnusedAndBrokenSourcesPayNothing()
        {
            var plan = await CreditPlan.BuildAsync(new[] { new Source("a", 30m), new Source("b", 30m, "bad"), new Source("c", -5m) }, "", Use("b", "c"), 100m, 0);

            Assert.Equal(100m, plan.Due);
            Assert.Equal("b", plan.Problem!.Id);
            Assert.False(plan.CoversAll);
        }

        [Fact]
        public async Task AFreeOrderIsNotTreatedAsPaidFromABalance()
            => Assert.False((await CreditPlan.BuildAsync(new[] { new Source("a", 30m) }, "", Use("a"), 0m, 0)).CoversAll);

        [Fact]
        public async Task SpendingTwiceForOneOrderTakesTheMoneyOnce()
        {
            var ledger = NewLedger();
            await ledger.AdjustAsync("sara", 100m, "gift", "admin");

            Assert.True(await ledger.SpendAsync("sara", "N1", 60m));
            Assert.True(await ledger.SpendAsync("sara", "N1", 60m));
            Assert.Equal(40m, await ledger.BalanceAsync("sara"));
            Assert.False(await ledger.SpendAsync("sara", "N2", 41m));
        }

        [Fact]
        public async Task GivingBackTwiceReturnsTheMoneyOnce()
        {
            var ledger = NewLedger();
            await ledger.AdjustAsync("sara", 100m, "", "");
            await ledger.SpendAsync("sara", "N1", 60m);

            await ledger.GiveBackAsync("N1");
            await ledger.GiveBackAsync("N1");
            Assert.Equal(100m, await ledger.BalanceAsync("sara"));
            Assert.True(await ledger.SpendAsync("sara", "N1", 60m));
            Assert.Equal(40m, await ledger.BalanceAsync("sara"));
        }

        [Fact]
        public async Task ManyOrdersAtOnceCannotOverspend()
        {
            var ledger = NewLedger();
            await ledger.AdjustAsync("sara", 100m, "", "");

            var results = await Task.WhenAll(Enumerable.Range(1, 20).Select(number => Task.Run(() => ledger.SpendAsync("sara", "N" + number, 30m))));

            Assert.Equal(3, results.Count(done => done));
            Assert.Equal(10m, await ledger.BalanceAsync("sara"));
        }

        [Fact]
        public async Task AddingForAnOrderHappensOnceAndCanBeTakenBack()
        {
            var ledger = NewLedger();
            Assert.True(await ledger.AddForOrderAsync("sara", "N1", 25m));
            Assert.False(await ledger.AddForOrderAsync("sara", "N1", 25m));
            Assert.Equal(25m, await ledger.BalanceAsync("sara"));

            await ledger.TakeBackAsync("N1");
            await ledger.TakeBackAsync("N1");
            Assert.Equal(0m, await ledger.BalanceAsync("sara"));
        }

        [Fact]
        public async Task AnAdminCannotTakeMoreThanThereIs()
        {
            var ledger = NewLedger();
            await ledger.AdjustAsync("sara", 10m, "", "");
            Assert.False(await ledger.AdjustAsync("sara", -11m, "", ""));
            Assert.True(await ledger.AdjustAsync("sara", -10m, "", ""));
        }

        [Fact]
        public void ACouponLowersWhatALineIsWorth()
        {
            Assert.Equal(80m, CreditMath.PaidShare(new ShopOrder { Subtotal = 200m, Discount = 40m }, 100m, "IRT"));
            Assert.Equal(0m, CreditMath.PaidShare(new ShopOrder(), 100m, "IRT"));
        }

        [Fact]
        public void WhatIsLeftToPayIsNeverNegative()
        {
            Assert.Equal(40m, new ShopOrder { Total = 100m, Credit = 60m }.Due());
            Assert.Equal(0m, new ShopOrder { Total = 10m, Credit = 60m }.Due());
        }
    }
}
