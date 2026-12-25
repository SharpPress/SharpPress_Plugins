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

            var totals = Pricing.Calculate(lines, percent, flat, new[] { rate }, Now);
            Assert.Equal(50m, totals.Subtotal);
            Assert.Equal(5m, totals.Discount);
            Assert.Equal(5m, totals.Shipping);
            Assert.Equal(5m, totals.Tax);
            Assert.Equal(55m, totals.Total);

            var perKg = new ShippingMethod { Kind = ShippingKind.PerKilogram, Cost = 4 };
            Assert.Equal(4m, Pricing.ShippingCost(perKg, lines, 50));
            Assert.Equal(0m, Pricing.ShippingCost(new ShippingMethod { Cost = 5, FreeOver = 40 }, lines, 45));
            Assert.Equal(0m, Pricing.ShippingCost(flat, new[] { Line(10, 1, shipping: false) }, 10));

            var free = Pricing.Calculate(lines, new Coupon { Kind = CouponKind.FreeShipping }, flat, Array.Empty<TaxRate>(), Now);
            Assert.Equal(0m, free.Shipping);
            Assert.Equal(50m, free.Total);

            var fixedOff = Pricing.Calculate(lines, new Coupon { Kind = CouponKind.Fixed, Amount = 500 }, null, Array.Empty<TaxRate>(), Now);
            Assert.Equal(50m, fixedOff.Discount);
            Assert.Equal(0m, fixedOff.Total);
        }

        [Fact]
        public void OpenPriceLinesAreNeitherDiscountedNorTaxed()
        {
            var gift = Line(40, 1, shipping: false) with { IsOpenPrice = true };
            var half = new Coupon { Kind = CouponKind.Percent, Amount = 50 };
            var tax = new[] { new TaxRate { Rate = 10 } };

            var mixed = Pricing.Calculate(new[] { Line(20, 1), gift }, half, null, tax, Now);
            Assert.Equal((60m, 10m, 1m, 51m), (mixed.Subtotal, mixed.Discount, mixed.Tax, mixed.Total));
            Assert.Equal(40m, Pricing.Calculate(new[] { gift }, half, null, tax, Now).Total);
            Assert.Equal("digishop.coupon.minimum", Pricing.Calculate(new[] { Line(20, 1), gift }, new Coupon { MinimumSubtotal = 30 }, null, tax, Now).CouponProblem);

            var price = new DigiShop.Extensions.OpenPrice(0, 100, "/x");
            Assert.True(price.Accepts(100));
            Assert.False(price.Accepts(0));
            Assert.False(price.Accepts(-5));
            Assert.False(price.Accepts(101));
        }

        [Fact]
        public void BadCouponsAreIgnoredWithAReason()
        {
            var lines = new[] { Line(20, 1) };
            Assert.Equal("digishop.coupon.expired", Pricing.Calculate(lines, new Coupon { Amount = 10, ExpiresAt = Now.AddDays(-1) }, null, Array.Empty<TaxRate>(), Now).CouponProblem);
            Assert.Equal("digishop.coupon.usedUp", Pricing.CouponProblem(new Coupon { UsageLimit = 1, Used = 1 }, 20, Now));
            Assert.Equal("digishop.coupon.minimum", Pricing.CouponProblem(new Coupon { MinimumSubtotal = 30 }, 20, Now));
            Assert.Equal("digishop.coupon.invalid", Pricing.CouponProblem(null, 20, Now));
            Assert.Equal(0m, Pricing.Calculate(lines, new Coupon { Amount = 10, IsActive = false }, null, Array.Empty<TaxRate>(), Now).Discount);
        }

        [Fact]
        public void EveryTaxRateAppliesToEveryOrder()
        {
            var lines = new[] { Line(100, 1) };
            var post = new ShippingMethod { Cost = 20 };
            var rates = new[]
            {
                new TaxRate { Name = "VAT", Rate = 9, AppliesToShipping = true },
                new TaxRate { Name = "City", Rate = 1, Country = "US", Region = "CA" },
                new TaxRate { Name = "Broken", Rate = 250 }
            };

            var totals = Pricing.Calculate(lines, null, post, rates, Now);
            Assert.Equal(10.8m + 1m + 100m, totals.Tax);
            Assert.Equal(0m, Pricing.Calculate(lines, null, post, Array.Empty<TaxRate>(), Now).Tax);
        }

        [Fact]
        public void MoneyUsesTheCurrencyAndLanguage()
        {
            Assert.Equal("$1,234.50", Money.Format(1234.5m, "USD", CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal("۱٬۲۳۵ ریال", Money.Format(1234.5m, "IRR", CultureInfo.GetCultureInfo("fa-IR")));
            Assert.Equal("10.00 CHF", Money.Format(10m, "chf", CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal(1235m, Money.Round(1234.5m, "IRR"));
            Assert.Equal("IRR", Money.Normalize(" ریال "));
            Assert.Equal("IRR", Money.Normalize("Rial"));
            Assert.Equal("IRT", Money.Normalize("تومان"));
            Assert.Equal("EUR", Money.Normalize("eur"));
            Assert.Equal("USD", Money.Normalize(null));
            Assert.Equal("۱۱۹٬۹۹۴ ریال", Money.Format(119994m, Money.Normalize("ريال"), CultureInfo.GetCultureInfo("fa-IR")));
        }

        [Fact]
        public void CheckoutFormsAreChecked()
        {
            var good = new CheckoutForm("Sara", "sara@example.test", "", "1 Main St", "Springfield", "", "", "", 1, "test");
            Assert.Null(ShopService.Validate(good, true));
            Assert.Equal("digishop.checkout.emailRequired", ShopService.Validate(good with { Email = "nope" }, true));
            Assert.Equal("digishop.checkout.addressRequired", ShopService.Validate(good with { City = " " }, true));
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
