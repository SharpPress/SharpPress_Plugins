using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace DigiShop
{
    public class ShopSettings
    {
        [Display(Name = "digishop.settings.currency")]
        public string Currency { get; set; } = "USD";

        [Display(Name = "digishop.settings.lowStock")]
        public int LowStockThreshold { get; set; } = 5;

        [Display(Name = "digishop.settings.backorders")]
        public bool AllowBackorders { get; set; }

        [Display(Name = "digishop.settings.perPage")]
        public int ProductsPerPage { get; set; } = 12;

        [Display(Name = "digishop.settings.reviewsEnabled")]
        public bool ReviewsEnabled { get; set; } = true;

        [Display(Name = "digishop.settings.reviewsNeedApproval")]
        public bool ReviewsNeedApproval { get; set; } = true;

        [Display(Name = "digishop.settings.reviewsRequireSignIn")]
        public bool ReviewsRequireSignIn { get; set; }

        [Display(Name = "digishop.settings.emailCustomers")]
        public bool EmailCustomers { get; set; } = true;

        [Display(Name = "digishop.settings.emailOwner")]
        public bool EmailOwner { get; set; } = true;

        [Display(Name = "digishop.settings.ownerEmail")]
        public string OwnerEmail { get; set; } = string.Empty;

        [Display(Name = "digishop.settings.emailOnStatuses")]
        public string EmailOnStatuses { get; set; } = "Pending,Paid,Shipped,Completed,Cancelled";

        [Display(Name = "digishop.settings.unpaidCreditHours", Description = "digishop.settings.unpaidCreditHoursHelp")]
        [Range(0, 720)]
        public int UnpaidCreditHours { get; set; } = 48;
    }

    public static class Money
    {
        private static readonly Dictionary<string, (string Symbol, int Digits)> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["USD"] = ("$", 2),
            ["EUR"] = ("€", 2),
            ["GBP"] = ("£", 2),
            ["IRR"] = ("ریال", 0),
            ["IRT"] = ("تومان", 0),
            ["JPY"] = ("¥", 0),
            ["TRY"] = ("₺", 2),
            ["AED"] = ("د.إ", 2)
        };

        private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ریال"] = "IRR",
            ["ريال"] = "IRR",
            ["rial"] = "IRR",
            ["تومان"] = "IRT",
            ["تومن"] = "IRT",
            ["toman"] = "IRT",
            ["$"] = "USD",
            ["€"] = "EUR"
        };

        public static string Normalize(string? currency)
        {
            var value = (currency ?? string.Empty).Trim();
            if (value.Length == 0)
                return "USD";
            return Aliases.TryGetValue(value, out var code) ? code : value.ToUpperInvariant();
        }

        public static int Digits(string currency) => Known.TryGetValue(currency, out var known) ? known.Digits : 2;

        public static decimal Round(decimal amount, string currency) => Math.Round(amount, Digits(currency), MidpointRounding.AwayFromZero);

        public static string Format(decimal amount, string currency, CultureInfo culture)
        {
            var (symbol, digits) = Known.TryGetValue(currency, out var known) ? known : (currency.ToUpperInvariant(), 2);
            var number = SharpPress.Localization.CultureFormat.Number(Math.Round(amount, digits, MidpointRounding.AwayFromZero), culture, "N" + digits);
            return symbol.Length == 1 ? symbol + number : number + " " + symbol;
        }
    }
}
