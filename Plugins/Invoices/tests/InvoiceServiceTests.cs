using DigiShop;
using DigiShop.Extensions;
using DigiShop.Tests;
using Xunit;

namespace Invoices.Tests
{
    public class InvoiceServiceTests
    {
        private readonly FakeShop _shop = new();
        private readonly InvoiceSettings _settings = new() { SellerName = "<Shop>", Prefix = "INV-", FirstNumber = 100 };
        private readonly InvoiceService _invoices;

        public InvoiceServiceTests()
            => _invoices = new InvoiceService(new MemoryDatabase(), new KeyText(), () => _settings, () => _shop, () => new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc));

        [Fact]
        public async Task NumbersGoUpAndStayWithTheirOrder()
        {
            var first = _shop.Order("N1", "", OrderStatus.Paid, 0m, (1, 1, 10m));
            var second = _shop.Order("N2", "", OrderStatus.Paid, 0m, (1, 1, 10m));

            Assert.Equal("INV-100", (await _invoices.IssueAsync(first))!.Number);
            _settings.Prefix = "NEW-";
            _settings.FirstNumber = 1;
            Assert.Equal("NEW-101", (await _invoices.IssueAsync(second))!.Number);
            Assert.Equal("INV-100", (await _invoices.IssueAsync(first))!.Number);
        }

        [Fact]
        public async Task ManyOrdersAtOnceGetDifferentNumbers()
        {
            var orders = Enumerable.Range(1, 20).Select(number => _shop.Order("N" + number, "", OrderStatus.Paid, 0m, (1, 1, 10m))).ToList();
            var issued = await Task.WhenAll(orders.Select(order => Task.Run(() => _invoices.IssueAsync(order))));
            Assert.Equal(20, issued.Select(invoice => invoice!.Sequence).Distinct().Count());
        }

        [Theory]
        [InlineData(OrderStatus.Pending)]
        [InlineData(OrderStatus.Failed)]
        [InlineData(OrderStatus.Cancelled)]
        [InlineData(OrderStatus.Refunded)]
        public async Task OrdersThatWereNeverPaidHaveNoInvoice(OrderStatus status)
            => Assert.Null(await _invoices.InvoiceAsync(_shop.Order("N1", "", status, 0m, (1, 1, 10m)), _shop));

        [Fact]
        public async Task TheInvoiceShowsBalancesAndIsEncoded()
        {
            var order = _shop.Order("N1", "", OrderStatus.Paid, 5m, (1, 2, 50m));
            order.Credit = 40m;
            order.CustomerName = "<b>Sara";
            _shop.Credits.Add(new ShopOrderCredit { OrderNumber = "N1", Label = "Wallet", Amount = 40m });

            var html = (await _invoices.InvoiceAsync(order, _shop))!;

            Assert.Contains("&lt;Shop&gt;", html);
            Assert.Contains("&lt;b&gt;Sara", html);
            Assert.DoesNotContain("<b>Sara", html);
            Assert.Contains("$95.00", html);
            Assert.Contains("−$40.00", html);
            Assert.Contains("$55.00", html);
        }

        [Fact]
        public async Task ARefundedInvoiceIsMarked()
        {
            var order = _shop.Order("N1", "", OrderStatus.Paid, 0m, (1, 1, 10m));
            await _invoices.IssueAsync(order);
            order.Status = OrderStatus.Refunded;
            Assert.Contains("invoices.refunded", await _invoices.InvoiceAsync(order, _shop));
        }

        [Fact]
        public async Task ThePackingSlipHasNoPricesOrDownloads()
        {
            _shop.Catalog.Add(new Product { Id = 1, RequiresShipping = true });
            _shop.Catalog.Add(new Product { Id = 2, RequiresShipping = false });
            var html = await _invoices.SlipAsync(_shop.Order("N1", "", OrderStatus.Paid, 0m, (1, 3, 12.34m), (2, 1, 9m)), _shop);

            Assert.Contains("Product 1", html);
            Assert.DoesNotContain("Product 2", html);
            Assert.DoesNotContain("12.34", html);
        }

        [Fact]
        public void OnlyTheRightKeyOpensAnInvoice()
        {
            Assert.True(InvoicesPlugin.KeyMatches("abc", "abc"));
            Assert.False(InvoicesPlugin.KeyMatches("abc", "abd"));
            Assert.False(InvoicesPlugin.KeyMatches("abc", ""));
            Assert.False(InvoicesPlugin.KeyMatches("", ""));
        }
    }
}
