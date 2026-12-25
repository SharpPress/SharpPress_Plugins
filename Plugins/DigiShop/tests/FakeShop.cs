using DigiShop.Extensions;
using DigiShop.Payments;
using SharpPress.Localization;

namespace DigiShop.Tests
{
    public sealed class KeyText : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key + args;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }

    public sealed class FakeShop : IShop
    {
        public Dictionary<string, ShopOrder> Orders { get; } = new();
        public List<ShopOrderItem> Items { get; } = new();
        public List<ShopOrderCredit> Credits { get; } = new();
        public List<Product> Catalog { get; } = new();
        public List<(string Number, OrderStatus Status)> Changes { get; } = new();
        public string Currency { get; set; } = "USD";
        public string FormatMoney(decimal amount) => amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " USD";
        public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult(Orders.GetValueOrDefault(number));
        public Task<IReadOnlyList<ShopOrder>> UnpaidOrdersAsync(string gatewayId) => Task.FromResult<IReadOnlyList<ShopOrder>>(Orders.Values.Where(order => order.GatewayId == gatewayId && order.Status == OrderStatus.Pending).ToList());
        public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(Items.Where(item => item.OrderId == orderId).ToList());
        public Task<IReadOnlyList<ShopOrderCredit>> OrderCreditsAsync(string orderNumber) => Task.FromResult<IReadOnlyList<ShopOrderCredit>>(Credits.Where(credit => credit.OrderNumber == orderNumber).ToList());
        public List<(string Number, string Subject, string Html)> CustomerMails { get; } = new();
        public List<(string Number, string Subject, string Html)> OwnerMails { get; } = new();
        public List<(string Number, PaymentResult Result)> Payments { get; } = new();
        public HashSet<OrderStatus> MailedStatuses { get; } = new();
        public bool MailsCustomerOn(OrderStatus status) => MailedStatuses.Contains(status);

        public Task<bool> MailCustomerAsync(string orderNumber, string subject, string html)
        {
            CustomerMails.Add((orderNumber, subject, html));
            return Task.FromResult(true);
        }

        public Task<bool> MailOwnerAsync(string orderNumber, string subject, string html)
        {
            OwnerMails.Add((orderNumber, subject, html));
            return Task.FromResult(true);
        }

        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result)
        {
            Payments.Add((orderNumber, result));
            if (Orders.TryGetValue(orderNumber, out var order) && result.Status != PaymentStatus.Pending)
            {
                order.Status = result.Status == PaymentStatus.Paid ? OrderStatus.Paid : OrderStatus.Failed;
                order.PaidAt = result.Status == PaymentStatus.Paid ? DateTime.UtcNow : null;
            }

            return Task.FromResult(true);
        }

        public Dictionary<string, string> Fields { get; } = new();
        public Task<IReadOnlyDictionary<string, string>> OrderFieldsAsync(string orderNumber) => Task.FromResult<IReadOnlyDictionary<string, string>>(Fields);

        public Task<Product?> SaveProductAsync(Product product)
        {
            if (product.Id == 0)
            {
                product.Id = 100 + Catalog.Count;
                Catalog.Add(product);
            }

            return Task.FromResult<Product?>(product);
        }

        public Task<IReadOnlyList<Product>> ProductsAsync() => Task.FromResult<IReadOnlyList<Product>>(Catalog);

        public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status)
        {
            Changes.Add((orderNumber, status));
            Orders[orderNumber].Status = status;
            return Task.FromResult(true);
        }

        public ShopOrder Order(string number, string username, OrderStatus status, decimal discount, params (int ProductId, int Quantity, decimal Price)[] lines)
        {
            var order = new ShopOrder { Id = Orders.Count + 1, Number = number, AccessKey = "key-" + number, Username = username, CustomerName = "Sara", Email = "sara@example.test", Status = status, Discount = discount, PaidAt = DateTime.UtcNow };
            foreach (var (productId, quantity, price) in lines)
                Items.Add(new ShopOrderItem { Id = Items.Count + 1, OrderId = order.Id, ProductId = productId, Name = "Product " + productId, Quantity = quantity, UnitPrice = price, LineTotal = price * quantity });
            order.Subtotal = Items.Where(item => item.OrderId == order.Id).Sum(item => item.LineTotal);
            order.Total = order.Subtotal - discount;
            Orders[number] = order;
            return order;
        }
    }
}
