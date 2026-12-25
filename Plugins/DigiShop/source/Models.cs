using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace DigiShop
{
    public class ShopCategory : FeatherData
    {
        [StringLength(128)] public string Name { get; set; } = string.Empty;
        [StringLength(128)] public string Slug { get; set; } = string.Empty;
        public int ParentId { get; set; }
        public int SortOrder { get; set; }
        [StringLength(1000)] public string Description { get; set; } = string.Empty;
        [StringLength(500)] public string ImageUrl { get; set; } = string.Empty;
    }

    public class ProductImage : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(500)] public string Url { get; set; } = string.Empty;
        [StringLength(200)] public string Alt { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }

    public class ProductAttribute : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(120)] public string Name { get; set; } = string.Empty;
        [StringLength(200)] public string Value { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }

    public class Product : FeatherData
    {
        [StringLength(200)] public string Name { get; set; } = string.Empty;
        [StringLength(200)] public string Slug { get; set; } = string.Empty;
        [StringLength(100)] public string Sku { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        [StringLength(500)] public string ImageUrl { get; set; } = string.Empty;
        public int CategoryId { get; set; }
        public decimal Price { get; set; }
        public decimal? SalePrice { get; set; }
        public bool TrackStock { get; set; }
        public int Stock { get; set; }
        public decimal Weight { get; set; }
        public bool RequiresShipping { get; set; } = true;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        [StringLength(120)] public string Brand { get; set; } = string.Empty;
        public bool IsFeatured { get; set; }
        public DateTime? SaleStartsAt { get; set; }
        public DateTime? SaleEndsAt { get; set; }
        public int SoldCount { get; set; }
        public DateTime? TrashedAt { get; set; }

        public bool IsOnSale(DateTime now)
            => SalePrice is { } sale && sale >= 0 && sale < Price
               && (SaleStartsAt == null || SaleStartsAt <= now)
               && (SaleEndsAt == null || SaleEndsAt > now);

        public decimal PriceAt(DateTime now) => IsOnSale(now) ? SalePrice!.Value : Price;

        public decimal PriceNow() => PriceAt(DateTime.UtcNow);

        public int DiscountPercent(DateTime now)
            => IsOnSale(now) && Price > 0 ? (int)Math.Round((Price - SalePrice!.Value) / Price * 100m, MidpointRounding.AwayFromZero) : 0;
    }

    public class ProductVariant : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(120)] public string Name { get; set; } = string.Empty;
        [StringLength(100)] public string Sku { get; set; } = string.Empty;
        public decimal? Price { get; set; }
        public int Stock { get; set; }
        public int SortOrder { get; set; }
    }

    public enum OrderStatus
    {
        Pending,
        Paid,
        Processing,
        Shipped,
        Completed,
        Cancelled,
        Refunded,
        Failed
    }

    public class ShopOrder : FeatherData
    {
        [StringLength(32)] public string Number { get; set; } = string.Empty;
        [StringLength(64)] public string AccessKey { get; set; } = string.Empty;
        public OrderStatus Status { get; set; } = OrderStatus.Pending;
        [StringLength(50)] public string Username { get; set; } = string.Empty;
        [StringLength(120)] public string CustomerName { get; set; } = string.Empty;
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        [StringLength(50)] public string Phone { get; set; } = string.Empty;
        [StringLength(300)] public string Address { get; set; } = string.Empty;
        [StringLength(120)] public string City { get; set; } = string.Empty;
        [StringLength(120)] public string Region { get; set; } = string.Empty;
        [StringLength(20)] public string PostalCode { get; set; } = string.Empty;
        [StringLength(2)] public string Country { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        [StringLength(3)] public string Currency { get; set; } = "USD";
        public decimal Subtotal { get; set; }
        public decimal Discount { get; set; }
        public decimal Shipping { get; set; }
        public decimal Tax { get; set; }
        public decimal Fee { get; set; }
        public decimal Total { get; set; }
        public decimal Credit { get; set; }
        [StringLength(50)] public string CouponCode { get; set; } = string.Empty;
        [StringLength(120)] public string ShippingMethod { get; set; } = string.Empty;
        [StringLength(60)] public string GatewayId { get; set; } = string.Empty;
        [StringLength(200)] public string TransactionId { get; set; } = string.Empty;
        public string PaymentMessage { get; set; } = string.Empty;
        public bool StockReserved { get; set; }
        public bool SalesCounted { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? PaidAt { get; set; }

        public decimal Due() => Math.Max(0m, Total - Credit);
    }

    public class ShopOrderItem : FeatherData
    {
        public int OrderId { get; set; }
        public int ProductId { get; set; }
        public int VariantId { get; set; }
        [StringLength(320)] public string Name { get; set; } = string.Empty;
        [StringLength(100)] public string Sku { get; set; } = string.Empty;
        public decimal UnitPrice { get; set; }
        public int Quantity { get; set; }
        public decimal LineTotal { get; set; }
    }

    public enum CouponKind
    {
        Percent,
        Fixed,
        FreeShipping
    }

    public class Coupon : FeatherData
    {
        [StringLength(50)] public string Code { get; set; } = string.Empty;
        public CouponKind Kind { get; set; } = CouponKind.Percent;
        public decimal Amount { get; set; }
        public decimal MinimumSubtotal { get; set; }
        public int UsageLimit { get; set; }
        public int Used { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public enum ShippingKind
    {
        Flat,
        PerKilogram
    }

    public class ShippingMethod : FeatherData
    {
        [StringLength(120)] public string Name { get; set; } = string.Empty;
        public ShippingKind Kind { get; set; } = ShippingKind.Flat;
        public decimal Cost { get; set; }
        public decimal FreeOver { get; set; }
        [StringLength(200)] public string Countries { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public int SortOrder { get; set; }
    }

    public class TaxRate : FeatherData
    {
        [StringLength(120)] public string Name { get; set; } = string.Empty;
        [StringLength(2)] public string Country { get; set; } = string.Empty;
        [StringLength(120)] public string Region { get; set; } = string.Empty;
        public decimal Rate { get; set; }
        public bool AppliesToShipping { get; set; }
    }

    public class ShopCart : FeatherData
    {
        [StringLength(64)] public string Token { get; set; } = string.Empty;
        public string Lines { get; set; } = "[]";
        [StringLength(50)] public string CouponCode { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public class ShopAddress : FeatherData
    {
        [StringLength(50)] public string Username { get; set; } = string.Empty;
        [StringLength(60)] public string Label { get; set; } = string.Empty;
        [StringLength(120)] public string CustomerName { get; set; } = string.Empty;
        [StringLength(50)] public string Phone { get; set; } = string.Empty;
        [StringLength(300)] public string Address { get; set; } = string.Empty;
        [StringLength(120)] public string City { get; set; } = string.Empty;
        [StringLength(120)] public string Region { get; set; } = string.Empty;
        [StringLength(20)] public string PostalCode { get; set; } = string.Empty;
        [StringLength(2)] public string Country { get; set; } = string.Empty;
        public bool IsDefault { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public enum ReviewStatus
    {
        Pending,
        Approved,
        Rejected
    }

    public class ProductReview : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(50)] public string Username { get; set; } = string.Empty;
        [StringLength(120)] public string AuthorName { get; set; } = string.Empty;
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        public int Rating { get; set; }
        [StringLength(150)] public string Title { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public ReviewStatus Status { get; set; } = ReviewStatus.Pending;
        public bool VerifiedBuyer { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed class CartLine
    {
        public int ProductId { get; set; }
        public int VariantId { get; set; }
        public int Quantity { get; set; }
        public decimal Amount { get; set; }
    }
}
