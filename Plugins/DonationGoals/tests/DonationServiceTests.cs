using DigiShop;
using DigiShop.Tests;
using Xunit;

namespace DonationGoals.Tests
{
    public class DonationServiceTests
    {
        private readonly FakeShop _shop = new();
        private readonly DonationService _donations;
        private DateTime _now = DateTime.UtcNow;

        public DonationServiceTests() => _donations = new DonationService(new MemoryDatabase(), new KeyText(), () => _shop, () => _now);

        private async Task<DonationGoal> Goal(string slug = "server", decimal target = 100, decimal min = 5)
        {
            var goal = new DonationGoal { Title = "New " + slug, Slug = slug, Target = target, MinAmount = min, Amounts = "3, ۱۰, 20.5, x, 10" };
            Assert.Null(await _donations.SaveGoalAsync(goal));
            return goal;
        }

        private async Task Give(string number, DonationGoal goal, decimal amount, string name = "", string user = "", OrderStatus status = OrderStatus.Paid)
        {
            _shop.Order(number, user, status, 0, (goal.ProductId, 1, amount)).Currency = "USD";
            _shop.Fields[DonationService.NameField] = name;
            await _donations.OrderChangedAsync(number);
        }

        [Fact]
        public async Task AGoalKeepsAHiddenProductWithAnOpenPrice()
        {
            var goal = await Goal();
            var product = Assert.Single(_shop.Catalog);
            Assert.False(product.IsActive);
            Assert.False(product.RequiresShipping);
            Assert.Equal(new[] { 10m, 20.5m }, goal.Choices());

            var price = _donations.For(goal.ProductId)!;
            Assert.Equal("/donate/server", price.Url);
            Assert.True(price.Accepts(5));
            Assert.False(price.Accepts(4.99m));
            Assert.Null(_donations.For(0));
            Assert.Null(_donations.For(999));

            goal.Title = "Renamed";
            Assert.Null(await _donations.SaveGoalAsync(goal));
            Assert.Single(_shop.Catalog);
        }

        [Fact]
        public async Task AClosedOrEndedGoalTakesNoMoney()
        {
            var goal = await Goal();
            goal.EndsAt = _now.AddDays(1);
            await _donations.SaveGoalAsync(goal);
            Assert.Equal(2, _donations.Fields.Count);
            Assert.All(_donations.Fields, field => Assert.Equal(new[] { goal.ProductId }, field.ProductIds));
            _now = _now.AddDays(2);
            Assert.Null(_donations.For(goal.ProductId));
            Assert.Empty(_donations.Fields);
        }

        [Fact]
        public async Task OnlyPaidOrdersCountAndRefundsAreTakenOff()
        {
            var goal = await Goal();
            await Give("A", goal, 30, status: OrderStatus.Pending);
            Assert.Equal(0, _donations.Progress(goal).Raised);
            _shop.Orders["A"].Status = OrderStatus.Paid;
            await _donations.OrderChangedAsync("A");
            await _donations.OrderChangedAsync("A");
            _shop.Orders["A"].Status = OrderStatus.Completed;
            await _donations.OrderChangedAsync("A");
            Assert.Equal(new GoalProgress(30, 1, 30), _donations.Progress(goal));
            _shop.Orders["A"].Status = OrderStatus.Refunded;
            await _donations.OrderChangedAsync("A");
            Assert.Equal(new GoalProgress(0, 0, 0), _donations.Progress(goal));
        }

        [Fact]
        public async Task ThePercentIsNeverRoundedUpAndCanPassTheGoal()
        {
            var goal = await Goal(target: 3);
            await Give("A", goal, 2.99m);
            Assert.Equal(99, _donations.Progress(goal).Percent);
            await Give("B", goal, 5);
            Assert.Equal(266, _donations.Progress(goal).Percent);
        }

        [Fact]
        public async Task SupportersAreAddedUpAndNamelessOnesStayAnonymous()
        {
            var goal = await Goal();
            var second = await Goal("other");
            await Give("A", goal, 10, "Sara", "sara");
            await Give("B", second, 15, "Sara M", "sara");
            await Give("C", goal, 20, "Ali");
            await Give("D", goal, 90, "", "rich");
            Assert.Equal(new[] { 25m, 20m }, _donations.Top(0, 10).Select(supporter => supporter.Amount));
            Assert.Equal(new[] { "Ali", "Sara" }, _donations.Top(goal.Id, 10).Select(supporter => supporter.Name));
            Assert.Single(_donations.Top(0, 1));
            Assert.DoesNotContain(_donations.Top(0, 10), supporter => supporter.Name.Contains("rich"));
        }

        [Fact]
        public async Task ADonationInAnotherCurrencyIsNotMixedIn()
        {
            var goal = await Goal();
            await Give("A", goal, 10);
            _shop.Currency = "EUR";
            Assert.Equal(0, _donations.Progress(goal).Raised);
        }

        [Fact]
        public async Task HandMadeDonationsCanBeRemovedButPaidOnesCannot()
        {
            var goal = await Goal();
            await Give("A", goal, 10, "Sara");
            Assert.True(await _donations.AddByHandAsync(goal.Id, 7, " Bob \n B ", ""));
            Assert.False(await _donations.AddByHandAsync(999, 7, "", ""));
            Assert.Equal(17, _donations.Progress(goal).Raised);
            var paid = _donations.Entries.Single(entry => entry.OrderNumber == "A");
            var hand = _donations.Entries.Single(entry => entry.OrderNumber == "");
            Assert.Equal("Bob B", hand.Name);
            Assert.False(await _donations.RemoveByHandAsync(paid.Id));
            Assert.True(await _donations.RemoveByHandAsync(hand.Id));
            await _donations.HideNameAsync(paid.Id);
            Assert.Empty(_donations.Top(goal.Id, 10));
            Assert.Equal(10, _donations.Progress(goal).Raised);
        }

        [Fact]
        public async Task ADeletedUserIsForgottenButTheMoneyStays()
        {
            var goal = await Goal();
            await Give("A", goal, 10, "Sara", "sara");
            await _donations.ForgetAsync("sara");
            Assert.Empty(_donations.Top(goal.Id, 10));
            Assert.Equal(10, _donations.Progress(goal).Raised);
        }

        [Fact]
        public async Task BadGoalsAreRefused()
        {
            await Goal();
            Assert.Equal("title", await _donations.SaveGoalAsync(new DonationGoal { Slug = "x" }));
            Assert.Equal("slug", await _donations.SaveGoalAsync(new DonationGoal { Title = "x", Slug = "a/b" }));
            Assert.Equal("slugTaken", await _donations.SaveGoalAsync(new DonationGoal { Title = "x", Slug = "SERVER" }));
            Assert.Equal("amount", await _donations.SaveGoalAsync(new DonationGoal { Title = "x", Slug = "y", Target = -1 }));
            Assert.Single(_donations.Goals);
        }

        [Theory]
        [InlineData("۵۰٬۰۰۰", 50000)]
        [InlineData("50,000", 50000)]
        [InlineData("12.5", 12.5)]
        [InlineData("۱۲٫۵", 12.5)]
        public void AmountsAreReadInBothDigits(string text, double amount) => Assert.Equal((decimal)amount, DonationService.ReadAmount(text));

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("5e9")]
        [InlineData("99999999999")]
        [InlineData("1.2.3")]
        public void BadAmountsAreRefused(string text) => Assert.Null(DonationService.ReadAmount(text));
    }
}
