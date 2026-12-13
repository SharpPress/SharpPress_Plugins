using Xunit;

namespace Newsletter.Tests
{
    public class SubscriptionServiceTests
    {
        private static readonly DateTime Now = new(2026, 2, 1, 9, 0, 0, DateTimeKind.Utc);

        private static (SubscriptionService service, MemoryDatabase db) Create()
        {
            var db = new MemoryDatabase();
            return (new SubscriptionService(db, () => Now), db);
        }

        [Theory]
        [InlineData("")]
        [InlineData("no-at-sign")]
        [InlineData("a@b")]
        [InlineData("a b@example.com")]
        public void InvalidAddressIsRejectedAndNothingIsStored(string email)
        {
            var (service, db) = Create();
            var result = service.RequestAsync(email, doubleOptIn: true).GetAwaiter().GetResult();

            Assert.Equal(SubscribeOutcome.Invalid, result.Outcome);
            Assert.Equal(0, db.CountAsync<Subscriber>().GetAwaiter().GetResult());
        }

        [Fact]
        public async Task DoubleOptInStoresAPendingSubscriberAndReturnsAToken()
        {
            var (service, db) = Create();
            var result = await service.RequestAsync("  Ana@Example.com ", doubleOptIn: true);

            Assert.Equal(SubscribeOutcome.ConfirmationNeeded, result.Outcome);
            Assert.Equal("ana@example.com", result.Email);
            Assert.False(string.IsNullOrEmpty(result.Token));

            var stored = await db.FindAsync<Subscriber>(item => item.Email == "ana@example.com");
            Assert.NotNull(stored);
            Assert.Null(stored!.ConfirmedAt);
        }

        [Fact]
        public async Task ConfirmingWithTheTokenMarksTheSubscriberConfirmed()
        {
            var (service, db) = Create();
            var result = await service.RequestAsync("ana@example.com", doubleOptIn: true);

            var confirmed = await service.ConfirmAsync(result.Token);

            Assert.NotNull(confirmed);
            Assert.Equal(Now, confirmed!.ConfirmedAt);
            Assert.NotNull((await db.FindAsync<Subscriber>(item => item.Email == "ana@example.com"))!.ConfirmedAt);
        }

        [Fact]
        public async Task ABadOrMissingTokenDoesNotConfirmAnyone()
        {
            var (service, _) = Create();
            await service.RequestAsync("ana@example.com", doubleOptIn: true);

            Assert.Null(await service.ConfirmAsync("not-a-real-token"));
            Assert.Null(await service.ConfirmAsync(""));
            Assert.Null(await service.ConfirmAsync(null));
        }

        [Fact]
        public async Task WithoutDoubleOptInTheSubscriberIsConfirmedAtOnce()
        {
            var (service, db) = Create();
            var result = await service.RequestAsync("ana@example.com", doubleOptIn: false);

            Assert.Equal(SubscribeOutcome.Subscribed, result.Outcome);
            Assert.NotNull((await db.FindAsync<Subscriber>(item => item.Email == "ana@example.com"))!.ConfirmedAt);
        }

        [Fact]
        public async Task SubscribingAgainWhileConfirmedDoesNotSendANewTokenOrRevealTheList()
        {
            var (service, _) = Create();
            await service.RequestAsync("ana@example.com", doubleOptIn: false);

            var again = await service.RequestAsync("ana@example.com", doubleOptIn: true);

            Assert.Equal(SubscribeOutcome.ConfirmationNeeded, again.Outcome);
            Assert.Equal(string.Empty, again.Token);
        }

        [Fact]
        public async Task RemovingByTokenDeletesTheSubscriber()
        {
            var (service, db) = Create();
            var result = await service.RequestAsync("ana@example.com", doubleOptIn: true);

            Assert.True(await service.RemoveByTokenAsync(result.Token));
            Assert.Null(await db.FindAsync<Subscriber>(item => item.Email == "ana@example.com"));
            Assert.False(await service.RemoveByTokenAsync(result.Token));
        }

        [Fact]
        public void NewTokensAreLongAndDifferent()
        {
            var first = SubscriptionService.NewToken();
            var second = SubscriptionService.NewToken();

            Assert.Equal(48, first.Length);
            Assert.NotEqual(first, second);
        }
    }
}
