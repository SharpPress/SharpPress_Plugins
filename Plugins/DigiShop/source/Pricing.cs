namespace DigiShop
{
    public sealed record PricedLine(Product Product, ProductVariant? Variant, int Quantity, decimal UnitPrice)
    {
        public decimal Total => UnitPrice * Quantity;
        public string Name => Variant == null ? Product.Name : $"{Product.Name} ({Variant.Name})";
        public string Sku => Variant != null && !string.IsNullOrEmpty(Variant.Sku) ? Variant.Sku : Product.Sku;
        public int Available => Variant?.Stock ?? Product.Stock;
    }

    public sealed record Totals(decimal Subtotal, decimal Discount, decimal Shipping, decimal Tax, decimal Total, string? CouponProblem);

    public static class Pricing
    {
        public static decimal UnitPrice(Product product, ProductVariant? variant)
            => UnitPrice(product, variant, DateTime.UtcNow);

        public static decimal UnitPrice(Product product, ProductVariant? variant, DateTime now)
            => variant?.Price is { } price && price >= 0 ? price : product.PriceAt(now);

        public static bool CountsAsSold(OrderStatus status)
            => status is OrderStatus.Paid or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Completed;

        public static string? CouponProblem(Coupon? coupon, decimal subtotal, DateTime now)
        {
            if (coupon == null || !coupon.IsActive)
                return "digishop.coupon.invalid";
            if (coupon.ExpiresAt is { } expires && expires < now)
                return "digishop.coupon.expired";
            if (coupon.UsageLimit > 0 && coupon.Used >= coupon.UsageLimit)
                return "digishop.coupon.usedUp";
            if (coupon.MinimumSubtotal > 0 && subtotal < coupon.MinimumSubtotal)
                return "digishop.coupon.minimum";
            return null;
        }

        public static decimal ShippingCost(ShippingMethod? method, IReadOnlyList<PricedLine> lines, decimal discountedSubtotal)
        {
            if (method == null || !lines.Any(line => line.Product.RequiresShipping))
                return 0;
            if (method.FreeOver > 0 && discountedSubtotal >= method.FreeOver)
                return 0;

            return method.Kind switch
            {
                ShippingKind.PerKilogram => Math.Round(method.Cost * lines.Where(line => line.Product.RequiresShipping).Sum(line => line.Product.Weight * line.Quantity), 2),
                _ => method.Cost
            };
        }

        public static bool ShipsTo(ShippingMethod method, string country)
        {
            var list = method.Countries.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return list.Length == 0 || list.Contains(country, StringComparer.OrdinalIgnoreCase);
        }

        public static TaxRate? RateFor(IEnumerable<TaxRate> rates, string country, string region)
            => rates
                .Where(rate => string.IsNullOrEmpty(rate.Country) || rate.Country.Equals(country, StringComparison.OrdinalIgnoreCase))
                .Where(rate => string.IsNullOrEmpty(rate.Region) || rate.Region.Equals(region, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(rate => (string.IsNullOrEmpty(rate.Country) ? 0 : 2) + (string.IsNullOrEmpty(rate.Region) ? 0 : 1))
                .FirstOrDefault();

        public static Totals Calculate(IReadOnlyList<PricedLine> lines, Coupon? coupon, ShippingMethod? method, TaxRate? rate, DateTime now)
        {
            var subtotal = lines.Sum(line => line.Total);
            var problem = coupon == null ? null : CouponProblem(coupon, subtotal, now);
            var active = problem == null ? coupon : null;

            var discount = active?.Kind switch
            {
                CouponKind.Percent => Math.Round(subtotal * Math.Clamp(active.Amount, 0, 100) / 100m, 2),
                CouponKind.Fixed => Math.Min(subtotal, Math.Max(0, active.Amount)),
                _ => 0m
            };

            var afterDiscount = subtotal - discount;
            var shipping = active?.Kind == CouponKind.FreeShipping ? 0 : ShippingCost(method, lines, afterDiscount);
            var taxable = afterDiscount + (rate?.AppliesToShipping == true ? shipping : 0);
            var tax = rate == null ? 0 : Math.Round(taxable * rate.Rate / 100m, 2);
            return new Totals(subtotal, discount, shipping, tax, afterDiscount + shipping + tax, problem);
        }
    }
}
