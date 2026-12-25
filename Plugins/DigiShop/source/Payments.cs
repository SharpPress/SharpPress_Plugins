namespace DigiShop.Payments
{
    public interface IPaymentGateway
    {
        string Id { get; }
        string Name { get; }
        string Description { get; }
        bool IsAvailable(PaymentRequest request) => true;
        PaymentOffer Offer(PaymentTerms terms) => new();
        bool WaitsForShop => false;
        bool PaidOnDelivery => false;
        Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken);
        Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken);
    }

    public sealed record PaymentTerms(decimal Total, decimal Due, string Currency, bool AllShipped);

    public sealed record PaymentOffer(bool Available = true, decimal Fee = 0m, string Note = "");

    public sealed record PaymentRequest(
        string OrderNumber,
        decimal Amount,
        string Currency,
        string CustomerName,
        string CustomerEmail,
        string ReturnUrl,
        string NotifyUrl,
        string SiteUrl);

    public sealed record PaymentStart(string? RedirectUrl, PaymentResult? Result)
    {
        public static PaymentStart Redirect(string url) => new(url, null);
        public static PaymentStart Done(PaymentResult result) => new(null, result);
    }

    public enum PaymentStatus
    {
        Paid,
        Pending,
        Failed,
        Cancelled
    }

    public sealed record PaymentResult(PaymentStatus Status, string TransactionId = "", string Message = "")
    {
        public static PaymentResult Paid(string transactionId, string message = "") => new(PaymentStatus.Paid, transactionId, message);
        public static PaymentResult Failed(string message) => new(PaymentStatus.Failed, string.Empty, message);
        public static PaymentResult Pending(string message = "") => new(PaymentStatus.Pending, string.Empty, message);
    }

    public sealed record PaymentCallback(
        string OrderNumber,
        decimal Amount,
        string Currency,
        bool IsNotification,
        IReadOnlyDictionary<string, string> Values);

    public interface IShop
    {
        string Currency { get; }
        string AssetsHead => string.Empty;
        string FormatMoney(decimal amount);
        Task<ShopOrder?> FindOrderAsync(string number);
        Task<IReadOnlyList<ShopOrder>> UnpaidOrdersAsync(string gatewayId) => Task.FromResult<IReadOnlyList<ShopOrder>>(Array.Empty<ShopOrder>());
        Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId);
        Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result);
        Task<bool> SetStatusAsync(string orderNumber, OrderStatus status);
        Task<IReadOnlyDictionary<string, string>> OrderFieldsAsync(string orderNumber)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        Task<IReadOnlyList<Product>> ProductsAsync() => Task.FromResult<IReadOnlyList<Product>>(Array.Empty<Product>());
        Task<bool> SetShippingAsync(int productId, bool requiresShipping) => Task.FromResult(false);
        Task<IReadOnlyList<ShopCategory>> CategoriesAsync() => Task.FromResult<IReadOnlyList<ShopCategory>>(Array.Empty<ShopCategory>());
        Task<Product?> SaveProductAsync(Product product) => Task.FromResult<Product?>(null);
        Task<IReadOnlyList<DigiShop.Extensions.ProductInfo>> ProductInfoAsync(IReadOnlyCollection<int> productIds)
            => Task.FromResult<IReadOnlyList<DigiShop.Extensions.ProductInfo>>(Array.Empty<DigiShop.Extensions.ProductInfo>());
        string CartToken(Microsoft.AspNetCore.Http.HttpContext http) => string.Empty;
        Task<DigiShop.Extensions.CartSnapshot?> FindCartAsync(string token) => Task.FromResult<DigiShop.Extensions.CartSnapshot?>(null);
        Task<IReadOnlyList<DigiShop.Extensions.ShopOrderCredit>> OrderCreditsAsync(string orderNumber)
            => Task.FromResult<IReadOnlyList<DigiShop.Extensions.ShopOrderCredit>>(Array.Empty<DigiShop.Extensions.ShopOrderCredit>());
        bool MailsCustomerOn(OrderStatus status) => false;
        Task<bool> MailCustomerAsync(string orderNumber, string subject, string html) => Task.FromResult(false);
        Task<bool> MailOwnerAsync(string orderNumber, string subject, string html) => Task.FromResult(false);
        Task<bool> OpenCartAsync(Microsoft.AspNetCore.Http.HttpContext http, string token, string couponCode = "") => Task.FromResult(false);
        Task<bool> AddOpenPriceAsync(Microsoft.AspNetCore.Http.HttpContext http, int productId, decimal amount) => Task.FromResult(false);
    }
}
