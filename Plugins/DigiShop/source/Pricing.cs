namespace DigiShop
{
    public sealed record PricedLine(Product Product, ProductVariant? Variant, int Quantity, decimal UnitPrice)
    {
        public bool IsOpenPrice { get; init; }
        public string Url { get; init; } = Storefront.ProductUrl(Product);
        public decimal Total => UnitPrice * Quantity;
        public string Name => Variant == null ? Product.Name : $"{Product.Name} ({Variant.Name})";
        public string Sku => Variant != null && !string.IsNullOrEmpty(Variant.Sku) ? Variant.Sku : Product.Sku;
        public int Available => Variant?.Stock ?? Product.Stock;
    }

    public sealed record Totals(decimal Subtotal, decimal Discount, decimal Shipping, decimal Tax, decimal Total, string? CouponProblem)
    {
        public decimal Fee { get; init; }

        public Totals WithFee(decimal fee) => this with { Fee = fee, Total = Total + fee };
    }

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

        public static Totals Calculate(IReadOnlyList<PricedLine> lines, Coupon? coupon, ShippingMethod? method, IEnumerable<TaxRate> rates, DateTime now)
        {
            var subtotal = lines.Sum(line => line.Total);
            var goods = lines.Where(line => !line.IsOpenPrice).Sum(line => line.Total);
            var problem = coupon == null ? null : CouponProblem(coupon, goods, now);
            var active = problem == null ? coupon : null;

            var discount = active?.Kind switch
            {
                CouponKind.Percent => Math.Round(goods * Math.Clamp(active.Amount, 0, 100) / 100m, 2),
                CouponKind.Fixed => Math.Min(goods, Math.Max(0, active.Amount)),
                _ => 0m
            };

            var afterDiscount = goods - discount;
            var shipping = active?.Kind == CouponKind.FreeShipping ? 0 : ShippingCost(method, lines, afterDiscount);
            var tax = rates.Sum(rate => Math.Round((afterDiscount + (rate.AppliesToShipping ? shipping : 0)) * Math.Clamp(rate.Rate, 0, 100) / 100m, 2));
            return new Totals(subtotal, discount, shipping, tax, subtotal - discount + shipping + tax, problem);
        }
    }
}
