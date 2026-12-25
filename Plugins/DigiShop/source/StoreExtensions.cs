using Microsoft.AspNetCore.Http;

namespace DigiShop.Extensions
{
    public sealed record ProductSpec(string Name, string Value);

    public sealed record ProductInfo(
        Product Product,
        string Url,
        string Image,
        string Price,
        string RegularPrice,
        bool OnSale,
        bool InStock,
        int Stock,
        IReadOnlyList<ProductVariant> Variants,
        IReadOnlyList<ProductSpec> Specs,
        string Category = "",
        decimal Rating = 0,
        int RatingCount = 0)
    {
        public int Id => Product.Id;
        public string Name => Product.Name;
    }

    public sealed record CartItem(int ProductId, int VariantId, string Name, string Url, string Image, int Quantity, decimal Total);

    public sealed record CartSnapshot(string Token, DateTime UpdatedAt, IReadOnlyList<CartItem> Items, decimal Subtotal);

    public enum ProductPlace
    {
        BuyBox,
        Details
    }

    public interface IProductSection
    {
        ProductPlace Place { get; }
        Task<string> HtmlAsync(HttpContext http, ProductInfo product);
    }

    public interface IProductCardSection
    {
        string Html(ProductInfo product);
    }

    public interface ICheckoutSection
    {
        Task<string> HtmlAsync(HttpContext http, CartSnapshot cart);
    }

    public interface IAccountTab
    {
        string Key { get; }
        string Label { get; }
        string Url { get; }
    }

    public interface IShopAssets
    {
        string Head { get; }
    }

    public sealed record OpenPrice(decimal Min, decimal Max, string Url)
    {
        public bool Accepts(decimal amount) => amount > 0 && amount >= Min && amount <= Max;
    }

    public interface IOpenPrices
    {
        OpenPrice? For(int productId);
    }

    public interface IShopPages
    {
        Task WriteAsync(HttpContext http, string title, string body, string accountTab = "", int status = StatusCodes.Status200OK);
        string AntiforgeryField(HttpContext http);
        Task<bool> ValidateAsync(HttpContext http);
    }
}
