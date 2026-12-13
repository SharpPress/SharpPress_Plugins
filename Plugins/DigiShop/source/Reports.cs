using System.Globalization;
using System.Text;

namespace DigiShop
{
    public sealed record SalesDay(DateOnly Day, int Orders, decimal Revenue);

    public sealed record SoldProduct(string Name, int Quantity, decimal Revenue);

    public sealed record SalesReport(int Orders, decimal Revenue, decimal AverageOrder, IReadOnlyList<SalesDay> Days, IReadOnlyList<SoldProduct> TopProducts, int OtherCurrency);

    public static class Reports
    {
        public const int TopCount = 10;

        public static readonly OrderStatus[] Counted = { OrderStatus.Paid, OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Completed };

        public static SalesReport Build(IEnumerable<ShopOrder> orders, IEnumerable<ShopOrderItem> items, DateTime fromUtc, DateTime toUtc, string currency, Func<DateTime, DateOnly>? dayOf = null)
        {
            var day = dayOf ?? (utc => DateOnly.FromDateTime(utc));
            var first = day(fromUtc);
            var last = day(toUtc.AddTicks(-1));
            var byDay = new Dictionary<DateOnly, (int Orders, decimal Revenue)>();
            for (var current = first; current <= last; current = current.AddDays(1))
                byDay[current] = (0, 0m);

            var counted = new List<ShopOrder>();
            var otherCurrency = 0;
            foreach (var order in orders)
            {
                if (!Counted.Contains(order.Status))
                    continue;
                var when = order.PaidAt ?? order.CreatedAt;
                if (when < fromUtc || when >= toUtc)
                    continue;
                if (!string.Equals(order.Currency, currency, StringComparison.OrdinalIgnoreCase))
                {
                    otherCurrency++;
                    continue;
                }

                counted.Add(order);
                var key = day(when);
                var current = byDay.GetValueOrDefault(key);
                byDay[key] = (current.Orders + 1, current.Revenue + order.Total);
            }

            var revenue = counted.Sum(order => order.Total);
            var countedIds = counted.Select(order => order.Id).ToHashSet();
            var top = items
                .Where(item => countedIds.Contains(item.OrderId))
                .GroupBy(item => item.ProductId)
                .Select(group => new SoldProduct(group.First().Name, group.Sum(item => item.Quantity), group.Sum(item => item.LineTotal)))
                .OrderByDescending(product => product.Quantity)
                .ThenByDescending(product => product.Revenue)
                .ThenBy(product => product.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(TopCount)
                .ToList();

            return new SalesReport(
                counted.Count,
                revenue,
                counted.Count == 0 ? 0m : Math.Round(revenue / counted.Count, Money.Digits(currency), MidpointRounding.AwayFromZero),
                byDay.OrderBy(pair => pair.Key).Select(pair => new SalesDay(pair.Key, pair.Value.Orders, pair.Value.Revenue)).ToList(),
                top,
                otherCurrency);
        }

        public static SalesDay? BestDay(IReadOnlyList<SalesDay> days)
            => days.Where(day => day.Revenue > 0m).OrderByDescending(day => day.Revenue).ThenBy(day => day.Day).FirstOrDefault();

        public static string Cell(string? value)
        {
            var text = value ?? string.Empty;
            return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }

        public static string Csv(SalesReport report, string currency)
        {
            var digits = Money.Digits(currency);
            var lines = new StringBuilder("date,orders,revenue\r\n");
            foreach (var day in report.Days)
                lines.Append(Cell(day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append(',')
                    .Append(day.Orders.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(Cell(day.Revenue.ToString("F" + digits, CultureInfo.InvariantCulture))).Append("\r\n");
            return lines.ToString();
        }
    }
}
