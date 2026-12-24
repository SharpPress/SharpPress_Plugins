using System.Globalization;
using DigiShop.Extensions;

namespace ProductCompare
{
    public sealed record CompareRow(string Name, IReadOnlyList<string> Values)
    {
        public bool Same => Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() <= 1;
    }

    public static class Comparison
    {
        public const int Max = 4;

        public static IReadOnlyList<int> Parse(string? value)
            => (value ?? string.Empty)
                .Split(new[] { '.', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(50)
                .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .Take(Max)
                .ToList();

        public static string Format(IEnumerable<int> ids) => string.Join('.', ids.Select(id => id.ToString(CultureInfo.InvariantCulture)));

        public static (IReadOnlyList<int> Ids, bool Full) Toggle(IReadOnlyList<int> ids, int id)
        {
            if (ids.Contains(id))
                return (ids.Where(other => other != id).ToList(), false);
            return ids.Count >= Max ? (ids, true) : (ids.Append(id).ToList(), false);
        }

        public static IReadOnlyList<CompareRow> Specs(IReadOnlyList<ProductInfo> products)
            => products
                .SelectMany(product => product.Specs.Select((spec, position) => (spec.Name, position, product.Id)))
                .GroupBy(spec => spec.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Select(spec => spec.Id).Distinct().Count())
                .ThenBy(group => group.Min(spec => spec.position))
                .Select(group => new CompareRow(group.Key, products
                    .Select(product => string.Join(", ", product.Specs.Where(spec => spec.Name.Trim().Equals(group.Key, StringComparison.OrdinalIgnoreCase)).Select(spec => spec.Value)))
                    .ToList()))
                .ToList();
    }
}
