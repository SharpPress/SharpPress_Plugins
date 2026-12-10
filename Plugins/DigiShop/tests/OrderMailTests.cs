using System.Globalization;
using SharpPress.Localization;
using Xunit;

namespace DigiShop.Tests
{
    public sealed class OrderMailTests
    {
        private static readonly DateTime Day1 = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        private sealed class KeyTranslator : ITranslator
        {
            public string this[string key] => key;

            public string Get(string key, object? args = null) => key + Describe(args);

            public string Plural(string key, long count, object? args = null) => key + ":" + count + Describe(args);

            public bool Has(string key) => true;

            public CultureInfo Culture => CultureInfo.InvariantCulture;

            public bool IsRightToLeft => false;

            private static string Describe(object? args)
                => args == null ? string.Empty : "(" + string.Join(", ", args.GetType().GetProperties().Select(property => property.Name + "=" + property.GetValue(args))) + ")";
        }

        private static ShopOrder Order(string number = "261210-71D0C8", string name = "Ana", string username = "") => new()
        {
            Id = 1,
            Number = number,
            AccessKey = "key-1",
            Username = username,
            CustomerName = name,
            Email = "ana@example.test",
            Address = "Street 1",
            City = "Tehran",
            Region = "Tehran",
            PostalCode = "1234",
            Currency = "IRT",
            Subtotal = 12000m,
            Shipping = 5000m,
            Total = 17000m,
            Status = OrderStatus.Paid,
            CreatedAt = Day1
        };

        private static ShopOrderItem Item(int orderId, int productId, string name, int quantity, decimal lineTotal) => new()
        {
            OrderId = orderId,
            ProductId = productId,
            Name = name,
            Quantity = quantity,
            UnitPrice = lineTotal / quantity,
            LineTotal = lineTotal
        };

        private static OrderMail Mail(List<(string To, string Subject, string Body)> sent, ShopSettings settings, List<string>? logs = null, Func<string, string, string, Task>? send = null)
            => new(
                send ?? ((to, subject, body) =>
                {
                    sent.Add((to, subject, body));
                    return Task.CompletedTask;
                }),
                new KeyTranslator(),
                settings,
                () => "Shop",
                () => "https://shop.test",
                logs == null ? null : new Action<string>(logs.Add));

        [Fact]
        public async Task OrderMailSendsOnlyWhenEnabledAndForChosenStatuses()
        {
            var sent = new List<(string To, string Subject, string Body)>();
            var settings = new ShopSettings { EmailCustomers = true, EmailOwner = true, EmailOnStatuses = "paid, Shipped, bogus" };
            var mail = Mail(sent, settings);
            var order = Order();
            var items = new[] { Item(1, 1, "Tea", 1, 12000m) };

            Assert.Equal(new[] { OrderStatus.Paid, OrderStatus.Shipped }, OrderMail.ConfiguredStatuses(settings.EmailOnStatuses));
            await mail.CustomerAsync(order, items, OrderStatus.Pending);
            Assert.Empty(sent);
            await mail.CustomerAsync(order, items, OrderStatus.Paid);
            Assert.Single(sent);
            Assert.Equal("ana@example.test", sent[0].To);
            Assert.Contains("digishop.mail.subject.Paid", sent[0].Subject);

            settings.EmailCustomers = false;
            await mail.CustomerAsync(order, items, OrderStatus.Shipped);
            Assert.Single(sent);

            await mail.OwnerAsync(order, items);
            Assert.Single(sent);
            settings.OwnerEmail = "owner@example.test";
            await mail.OwnerAsync(order, items);
            Assert.Equal(2, sent.Count);
            Assert.Equal("owner@example.test", sent[1].To);
            settings.EmailOwner = false;
            await mail.OwnerAsync(order, items);
            Assert.Equal(2, sent.Count);

            var guest = Order();
            guest.Email = string.Empty;
            settings.EmailCustomers = true;
            await mail.CustomerAsync(guest, items, OrderStatus.Paid);
            Assert.Equal(2, sent.Count);
        }

        [Fact]
        public void OrderMailBodyEncodesAndTotals()
        {
            var sent = new List<(string To, string Subject, string Body)>();
            var order = Order(name: "<b>Ana</b>", username: "ana");
            var body = Mail(sent, new ShopSettings()).Body(order, new[] { Item(1, 1, "<i>Tea</i>", 2, 12000m) }, OrderStatus.Paid, false);

            Assert.Contains("&lt;b&gt;Ana&lt;/b&gt;", body);
            Assert.DoesNotContain("<b>Ana", body);
            Assert.Contains("&lt;i&gt;Tea&lt;/i&gt;", body);
            Assert.Contains("17,000", body);
            Assert.Contains("12,000", body);
            Assert.Contains("5,000", body);
            Assert.Contains("https://shop.test/shop/order/261210-71D0C8?key=key-1", body);
            Assert.Contains("https://shop.test/shop/account", body);
            Assert.DoesNotContain("<img", body);

            var guest = Mail(sent, new ShopSettings()).Body(Order(username: string.Empty), Array.Empty<ShopOrderItem>(), OrderStatus.Paid, false);
            Assert.DoesNotContain("/shop/account", guest);
        }

        [Fact]
        public async Task OrderMailFailureIsLoggedNotThrown()
        {
            var logs = new List<string>();
            var settings = new ShopSettings { EmailCustomers = true, EmailOnStatuses = "Paid" };
            var mail = Mail(new List<(string To, string Subject, string Body)>(), settings, logs, (to, subject, body) => throw new InvalidOperationException("smtp is down"));

            await mail.CustomerAsync(Order(), new[] { Item(1, 1, "Tea", 1, 12000m) }, OrderStatus.Paid);

            var line = Assert.Single(logs);
            Assert.StartsWith("digishop.mail.failed", line);
            Assert.Contains("261210-71D0C8", line);
            Assert.Contains("smtp is down", line);
        }

        [Fact]
        public async Task OrderMailSendTimesOutInsteadOfWaiting()
        {
            var settings = new ShopSettings { EmailCustomers = true, EmailOnStatuses = "Paid" };
            var logs = new List<string>();
            var mail = Mail(new List<(string To, string Subject, string Body)>(), settings, logs, (to, subject, body) => Task.Delay(Timeout.Infinite));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            await mail.CustomerAsync(Order(), Array.Empty<ShopOrderItem>(), OrderStatus.Paid);

            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30));
            Assert.Single(logs);
        }

        [Fact]
        public void ReportFillsEmptyDaysAndTopProducts()
        {
            var paid = new ShopOrder { Id = 1, Status = OrderStatus.Paid, Currency = "IRT", Total = 100m, CreatedAt = Day1, PaidAt = Day1.AddHours(3) };
            var completed = new ShopOrder { Id = 2, Status = OrderStatus.Completed, Currency = "IRT", Total = 50m, CreatedAt = Day1.AddDays(2) };
            var pending = new ShopOrder { Id = 3, Status = OrderStatus.Pending, Currency = "IRT", Total = 999m, CreatedAt = Day1.AddDays(1) };
            var items = new[]
            {
                Item(1, 10, "Tea", 2, 80m),
                Item(1, 11, "Mug", 1, 20m),
                Item(2, 10, "Tea", 1, 50m),
                Item(3, 12, "Scarf", 9, 999m)
            };

            var report = Reports.Build(new[] { paid, completed, pending }, items, Day1, Day1.AddDays(3), "IRT");

            Assert.Equal(2, report.Orders);
            Assert.Equal(150m, report.Revenue);
            Assert.Equal(75m, report.AverageOrder);
            Assert.Equal(3, report.Days.Count);
            Assert.Equal(new[] { 1, 0, 1 }, report.Days.Select(day => day.Orders));
            Assert.Equal(new[] { 100m, 0m, 50m }, report.Days.Select(day => day.Revenue));
            Assert.Equal(new[] { "Tea", "Mug" }, report.TopProducts.Select(product => product.Name));
            Assert.Equal(3, report.TopProducts[0].Quantity);
            Assert.Equal(130m, report.TopProducts[0].Revenue);
            Assert.DoesNotContain(report.TopProducts, product => product.Name == "Scarf");
        }

        [Fact]
        public void ReportSkipsOtherCurrencies()
        {
            var rial = new ShopOrder { Id = 1, Status = OrderStatus.Paid, Currency = "IRT", Total = 100m, CreatedAt = Day1 };
            var dollars = new ShopOrder { Id = 2, Status = OrderStatus.Paid, Currency = "usd", Total = 40m, CreatedAt = Day1 };

            var report = Reports.Build(new[] { rial, dollars }, new[] { Item(1, 1, "Tea", 1, 100m), Item(2, 2, "Mug", 1, 40m) }, Day1, Day1.AddDays(1), "IRT");

            Assert.Equal(1, report.Orders);
            Assert.Equal(100m, report.Revenue);
            Assert.Equal(1, report.OtherCurrency);
            Assert.DoesNotContain(report.TopProducts, product => product.Name == "Mug");
        }

        [Fact]
        public void CsvEscapes()
        {
            Assert.Equal("\"a,\"\"b\"\"\"", Reports.Cell("a,\"b\""));
            Assert.Equal("plain", Reports.Cell("plain"));
            Assert.Equal("\"line\nbreak\"", Reports.Cell("line\nbreak"));

            var report = Reports.Build(Array.Empty<ShopOrder>(), Array.Empty<ShopOrderItem>(), Day1, Day1.AddDays(2), "IRT");
            var csv = Reports.Csv(report, "IRT");
            Assert.StartsWith("date,orders,revenue\r\n", csv);
            Assert.Contains("2026-06-01,0,0\r\n", csv);
            Assert.Contains("2026-06-02,0,0\r\n", csv);
        }
    }
}
