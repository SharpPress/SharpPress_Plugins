using System.Globalization;
using DigiShop;
using DigiShop.Payments;
using DigiShopTestGateway;
using Xunit;

namespace DigiShop.Tests
{
    public class PricingTests
    {
        private static readonly DateTime Now = new(2026, 6, 1);

        private static PricedLine Line(decimal price, int quantity, decimal weight = 1, bool shipping = true, decimal? sale = null, ProductVariant? variant = null)
        {
            var product = new Product { Name = "Shirt", Price = price, SalePrice = sale, Weight = weight, RequiresShipping = shipping };
            return new PricedLine(product, variant, quantity, Pricing.UnitPrice(product, variant));
        }

        [Fact]
        public void SaleAndVariantPricesWin()
        {
            Assert.Equal(8m, Line(10, 1, sale: 8).UnitPrice);
            Assert.Equal(10m, Line(10, 1, sale: 12).UnitPrice);
            Assert.Equal(15m, Line(10, 1, variant: new ProductVariant { Name = "XL", Price = 15 }).UnitPrice);
            Assert.Equal("Shirt (XL)", Line(10, 1, variant: new ProductVariant { Name = "XL" }).Name);
        }

        [Fact]
        public void CouponsShippingAndTaxAddUp()
        {
            var lines = new[] { Line(20, 2, weight: 0.5m), Line(10, 1, shipping: false) };
            var percent = new Coupon { Code = "TEN", Kind = CouponKind.Percent, Amount = 10 };
            var flat = new ShippingMethod { Kind = ShippingKind.Flat, Cost = 5 };
            var rate = new TaxRate { Rate = 10, AppliesToShipping = true };

            var totals = Pricing.Calculate(lines, percent, flat, rate, Now);
            Assert.Equal(50m, totals.Subtotal);
            Assert.Equal(5m, totals.Discount);
            Assert.Equal(5m, totals.Shipping);
            Assert.Equal(5m, totals.Tax);
            Assert.Equal(55m, totals.Total);

            var perKg = new ShippingMethod { Kind = ShippingKind.PerKilogram, Cost = 4 };
            Assert.Equal(4m, Pricing.ShippingCost(perKg, lines, 50));
            Assert.Equal(0m, Pricing.ShippingCost(new ShippingMethod { Cost = 5, FreeOver = 40 }, lines, 45));
            Assert.Equal(0m, Pricing.ShippingCost(flat, new[] { Line(10, 1, shipping: false) }, 10));

            var free = Pricing.Calculate(lines, new Coupon { Kind = CouponKind.FreeShipping }, flat, null, Now);
            Assert.Equal(0m, free.Shipping);
            Assert.Equal(50m, free.Total);

            var fixedOff = Pricing.Calculate(lines, new Coupon { Kind = CouponKind.Fixed, Amount = 500 }, null, null, Now);
            Assert.Equal(50m, fixedOff.Discount);
            Assert.Equal(0m, fixedOff.Total);
        }

        [Fact]
        public void BadCouponsAreIgnoredWithAReason()
        {
            var lines = new[] { Line(20, 1) };
            Assert.Equal("digishop.coupon.expired", Pricing.Calculate(lines, new Coupon { Amount = 10, ExpiresAt = Now.AddDays(-1) }, null, null, Now).CouponProblem);
            Assert.Equal("digishop.coupon.usedUp", Pricing.CouponProblem(new Coupon { UsageLimit = 1, Used = 1 }, 20, Now));
            Assert.Equal("digishop.coupon.minimum", Pricing.CouponProblem(new Coupon { MinimumSubtotal = 30 }, 20, Now));
            Assert.Equal("digishop.coupon.invalid", Pricing.CouponProblem(null, 20, Now));
            Assert.Equal(0m, Pricing.Calculate(lines, new Coupon { Amount = 10, IsActive = false }, null, null, Now).Discount);
        }

        [Fact]
        public void TheMostSpecificTaxRateAndMatchingShippingWin()
        {
            var rates = new[]
            {
                new TaxRate { Rate = 5 },
                new TaxRate { Country = "US", Rate = 7 },
                new TaxRate { Country = "US", Region = "CA", Rate = 9 }
            };
            Assert.Equal(9m, Pricing.RateFor(rates, "us", "ca")!.Rate);
            Assert.Equal(7m, Pricing.RateFor(rates, "US", "NY")!.Rate);
            Assert.Equal(5m, Pricing.RateFor(rates, "DE", "")!.Rate);

            Assert.True(Pricing.ShipsTo(new ShippingMethod(), "IR"));
            Assert.True(Pricing.ShipsTo(new ShippingMethod { Countries = "US, ca" }, "CA"));
            Assert.False(Pricing.ShipsTo(new ShippingMethod { Countries = "US" }, "IR"));
        }

        [Fact]
        public void MoneyUsesTheCurrencyAndLanguage()
        {
            Assert.Equal("$1,234.50", Money.Format(1234.5m, "USD", CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal("۱٬۲۳۵ ریال", Money.Format(1234.5m, "IRR", CultureInfo.GetCultureInfo("fa-IR")));
            Assert.Equal("10.00 CHF", Money.Format(10m, "chf", CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal(1235m, Money.Round(1234.5m, "IRR"));
        }

        [Fact]
        public void CheckoutFormsAreChecked()
        {
            var good = new CheckoutForm("Sara", "sara@example.test", "", "1 Main St", "Springfield", "", "", "US", "", 1, "test");
            Assert.Null(ShopService.Validate(good, true));
            Assert.Equal("digishop.checkout.emailRequired", ShopService.Validate(good with { Email = "nope" }, true));
            Assert.Equal("digishop.checkout.addressRequired", ShopService.Validate(good with { Country = "USA" }, true));
            Assert.Null(ShopService.Validate(good with { Address = "", ShippingMethodId = 0 }, false));
            Assert.Equal("digishop.checkout.gatewayRequired", ShopService.Validate(good with { GatewayId = "" }, false));
        }

        [Fact]
        public void TestGatewaySignaturesSurviveDatabaseRounding()
        {
            Assert.Equal(TestGateway.Sign("A-1", 25.00m, "paid"), TestGateway.Sign("A-1", 25.000000m, "paid"));
            Assert.NotEqual(TestGateway.Sign("A-1", 25m, "paid"), TestGateway.Sign("A-1", 25m, "declined"));
            Assert.NotEqual(TestGateway.Sign("A-1", 25m, "paid"), TestGateway.Sign("A-1", 26m, "paid"));
        }
    }
}
