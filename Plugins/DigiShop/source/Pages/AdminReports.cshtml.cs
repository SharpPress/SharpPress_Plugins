using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using SharpPress.Localization;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public class AdminReportsModel : ShopPageModel
    {
        public AdminReportsModel(IUserService users) : base(users)
        {
        }

        public static readonly string[] Periods = { "7", "30", "90", "year" };

        public string Period { get; private set; } = "30";
        public SalesReport Report { get; private set; } = new(0, 0m, 0m, Array.Empty<SalesDay>(), Array.Empty<SoldProduct>(), 0);

        public async Task<IActionResult> OnGetAsync(string? days)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Period = Normalize(days);
            Report = await BuildAsync(Period);
            return Page();
        }

        public async Task<IActionResult> OnGetCsvAsync(string? days)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var period = Normalize(days);
            var report = await BuildAsync(period);
            var body = Encoding.UTF8.GetBytes(Reports.Csv(report, Shop.Currency));
            return File(Encoding.UTF8.GetPreamble().Concat(body).ToArray(), "text/csv; charset=utf-8", "digishop-sales-" + period + ".csv");
        }

        public static string Normalize(string? value) => Periods.Contains(value ?? string.Empty) ? value! : "30";

        public static (DateOnly From, DateOnly To) Range(string period, DateTime localNow)
        {
            var today = DateOnly.FromDateTime(localNow);
            var from = period == "year" ? new DateOnly(today.Year, 1, 1) : today.AddDays(-(int.Parse(period, CultureInfo.InvariantCulture) - 1));
            return (from, today.AddDays(1));
        }

        public async Task<SalesReport> BuildAsync(string period)
        {
            var (from, to) = Range(period, SharpPress.Localization.SiteTime.ToSite(DateTime.UtcNow));
            var orders = await Db.GetAllAsync<ShopOrder>();
            var items = await Db.GetAllAsync<ShopOrderItem>();
            return Reports.Build(
                orders,
                items,
                SharpPress.Localization.SiteTime.FromSite(from.ToDateTime(TimeOnly.MinValue)),
                SharpPress.Localization.SiteTime.FromSite(to.ToDateTime(TimeOnly.MinValue)),
                Shop.Currency,
                utc => DateOnly.FromDateTime(SharpPress.Localization.SiteTime.ToSite(utc)));
        }
    }
}
