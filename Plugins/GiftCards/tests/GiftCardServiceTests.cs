using DigiShop;
using DigiShop.Tests;
using Xunit;

namespace GiftCards.Tests
{
    public class GiftCardServiceTests
    {
        private readonly MemoryDatabase _db = new();
        private readonly FakeShop _shop = new();
        private readonly List<string> _mail = new();
        private DateTime _now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        private readonly GiftCardService _cards;

        public GiftCardServiceTests()
            => _cards = new GiftCardService(_db, new KeyText(), () => _shop, (_, _, body) => { _mail.Add(body); return Task.CompletedTask; }, () => _now);

        private async Task<IReadOnlyList<GiftCard>> Buy(int quantity = 2, decimal discount = 0m, int days = 0)
        {
            await _db.SaveAsync(new GiftCardProduct { ProductId = 7, ValidDays = days });
            _shop.Order("N1", "", OrderStatus.Paid, discount, (7, quantity, 50m), (8, 1, 100m));
            await _cards.StatusChangedAsync("N1", OrderStatus.Paid);
            return await _cards.ForOrderAsync("N1");
        }

        [Fact]
        public async Task ATemplateMakesProductsSellGiftCardsOnce()
        {
            _shop.Catalog.Add(new Product { Id = 3, Slug = "gift", RequiresShipping = true });
            using var content = System.Text.Json.JsonDocument.Parse("""{"products":[{"product":"gift","days":365},{"product":"other"}]}""");
            Assert.Single(await _cards.ImportAsync(content.RootElement));
            Assert.Single(await _cards.ImportAsync(content.RootElement));

            var row = Assert.Single(await _db.GetAllAsync<GiftCardProduct>());
            Assert.Equal((3, 365), (row.ProductId, row.ValidDays));
            using var other = System.Text.Json.JsonDocument.Parse("[]");
            Assert.Single(await _cards.ImportAsync(other.RootElement));
        }

        [Fact]
        public async Task PayingMakesOneCardEachAndOnlyOnce()
        {
            var cards = await Buy();
            await _cards.StatusChangedAsync("N1", OrderStatus.Shipped);

            Assert.Equal(2, (await _cards.ForOrderAsync("N1")).Count);
            Assert.Equal(2, cards.Select(card => card.Code).Distinct().Count());
            Assert.All(cards, card => Assert.Equal(50m, card.Value));
            Assert.Contains(GiftCardService.Show(cards[0].Code), Assert.Single(_mail));
        }

        [Fact]
        public async Task ADiscountedCardIsWorthWhatWasPaid()
            => Assert.All(await Buy(discount: 40m), card => Assert.Equal(40m, card.Value));

        [Fact]
        public async Task TheBalanceIsSpentAndGivenBack()
        {
            var card = (await Buy(1))[0];
            var typed = " " + GiftCardService.Show(card.Code).ToLowerInvariant();

            Assert.Equal(50m, (await _cards.OfferAsync("", typed, 80m))!.Amount);
            Assert.Equal(30m, await _cards.ReserveAsync("N2", "", typed, 30m));
            Assert.Equal(20m, (await _cards.OfferAsync("", typed, 80m))!.Amount);
            Assert.Equal(0m, await _cards.ReserveAsync("N3", "", typed, 21m));
            await _cards.ReleaseAsync("N2");
            Assert.Equal(50m, (await _cards.OfferAsync("", typed, 80m))!.Amount);
        }

        [Fact]
        public async Task WrongEmptyExpiredAndClosedCardsAreExplained()
        {
            var card = (await Buy(1, days: 10))[0];
            Assert.Equal("giftcards.error.unknown", (await _cards.OfferAsync("", "nope", 80m))!.Problem);
            await _cards.ReserveAsync("N2", "", card.Code, 50m);
            Assert.Equal("giftcards.error.empty", (await _cards.OfferAsync("", card.Code, 80m))!.Problem);
            _now = _now.AddDays(10);
            Assert.Equal("giftcards.error.expired", (await _cards.OfferAsync("", card.Code, 80m))!.Problem);
            _shop.Currency = "EUR";
            Assert.Equal("giftcards.error.unknown", (await _cards.OfferAsync("", card.Code, 80m))!.Problem);
        }

        [Fact]
        public async Task RefundingThePurchaseClosesTheCardAndPayingAgainOpensIt()
        {
            var card = (await Buy(1))[0];
            _shop.Orders["N1"].Status = OrderStatus.Refunded;
            await _cards.StatusChangedAsync("N1", OrderStatus.Refunded);
            Assert.Equal("giftcards.error.disabled", (await _cards.OfferAsync("", card.Code, 80m))!.Problem);
            Assert.Equal(0m, await _cards.Ledger.BalanceAsync(card.Account()));
            Assert.Equal(0m, await _cards.ReserveAsync("N2", "", card.Code, 10m));

            _shop.Orders["N1"].Status = OrderStatus.Paid;
            await _cards.StatusChangedAsync("N1", OrderStatus.Paid);
            Assert.Equal(50m, (await _cards.OfferAsync("", card.Code, 80m))!.Amount);
            Assert.Single(_mail);
        }

        [Fact]
        public async Task ACardTurnedOffByTheShopStaysOff()
        {
            var card = (await Buy(1))[0];
            card.Disabled = true;
            await _db.SaveAsync(card);
            await _cards.StatusChangedAsync("N1", OrderStatus.Completed);
            Assert.True((await _cards.FindAsync(card.Code))!.Disabled);
        }

        [Fact]
        public async Task CodesShowOnlyOnPaidOrders()
        {
            var card = (await Buy(1))[0];
            var order = _shop.Orders["N1"];
            Assert.Contains(GiftCardService.Show(card.Code), await _cards.HtmlAsync(order, _shop.Items));
            order.Status = OrderStatus.Cancelled;
            Assert.Equal(string.Empty, await _cards.HtmlAsync(order, _shop.Items));
        }

        [Fact]
        public void CodesAreEasyToReadAndType()
        {
            var code = GiftCardService.NewCode();
            Assert.Equal(GiftCardService.CodeLength, code.Length);
            Assert.DoesNotContain(code, letter => letter is '0' or 'O' or '1' or 'I');
            Assert.Equal(code, GiftCardService.Normalize(GiftCardService.Show(code).ToLowerInvariant()));
        }
    }
}
