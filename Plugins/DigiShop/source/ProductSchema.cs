using System.Globalization;
using System.Text.RegularExpressions;

namespace DigiShop
{
    public static class ProductSchema
    {
        public const int MaxReviews = 5;
        public const int MaxDescription = 300;

        public static string PlainText(string? html)
        {
            var text = Regex.Replace(html ?? string.Empty, "<[^>]+>", " ");
            text = Regex.Replace(text, "\\s+", " ").Trim();
            return text.Length > MaxDescription ? text[..MaxDescription] : text;
        }

        public static (string Currency, decimal Price) IsoOffer(string currency, decimal price)
            => currency.Equals("IRT", StringComparison.OrdinalIgnoreCase) ? ("IRR", price * 10m) : (currency, price);

        public static string AbsoluteUrl(string siteUrl, string path)
            => path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? path
                : siteUrl.TrimEnd('/') + path;

        public static Dictionary<string, object?> Build(
            string name,
            IReadOnlyList<string> images,
            string description,
            string sku,
            string brand,
            string url,
            string currency,
            decimal price,
            DateTime? priceValidUntil,
            bool inStock,
            ReviewSummary rating,
            IReadOnlyList<ProductReview> approvedReviews)
        {
            var (isoCurrency, isoPrice) = IsoOffer(currency, price);
            var offer = new Dictionary<string, object?>
            {
                ["@type"] = "Offer",
                ["url"] = url,
                ["priceCurrency"] = isoCurrency,
                ["price"] = Money.Round(isoPrice, isoCurrency).ToString("F" + Money.Digits(isoCurrency), CultureInfo.InvariantCulture),
                ["availability"] = inStock ? "https://schema.org/InStock" : "https://schema.org/OutOfStock"
            };
            if (priceValidUntil is { } until)
                offer["priceValidUntil"] = until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var data = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "Product",
                ["name"] = name,
                ["image"] = images.ToList(),
                ["description"] = description,
                ["offers"] = offer
            };
            if (sku.Length > 0)
                data["sku"] = sku;
            if (brand.Length > 0)
                data["brand"] = new Dictionary<string, object?> { ["@type"] = "Brand", ["name"] = brand };
            if (rating.Count > 0)
            {
                data["aggregateRating"] = new Dictionary<string, object?>
                {
                    ["@type"] = "AggregateRating",
                    ["ratingValue"] = rating.Average.ToString("0.0", CultureInfo.InvariantCulture),
                    ["reviewCount"] = rating.Count
                };
                data["review"] = approvedReviews.Take(MaxReviews).Select(review => (object)new Dictionary<string, object?>
                {
                    ["@type"] = "Review",
                    ["reviewRating"] = new Dictionary<string, object?> { ["@type"] = "Rating", ["ratingValue"] = review.Rating },
                    ["author"] = new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = review.AuthorName },
                    ["reviewBody"] = review.Body,
                    ["datePublished"] = review.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                }).ToList();
            }

            return data;
        }
    }
}
