using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public abstract class ShopPageModel : PageModel
    {
        private readonly IUserService _users;

        protected ShopPageModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => DigiShopPlugin.Context!.Translations;
        public ShopService Shop => DigiShopPlugin.Shop!;
        protected IPluginDatabase Db => DigiShopPlugin.Context!.Database;

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        public override void OnPageHandlerExecuted(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutedContext context)
        {
            if (Microsoft.AspNetCore.Http.HttpMethods.IsPost(Request.Method))
            {
                DigiShopPlugin.Shop?.RememberSite($"{Request.Scheme}://{Request.Host.Value}");
                DigiShopPlugin.Shop?.NotifyCatalogChanged();
            }
            base.OnPageHandlerExecuted(context);
        }

        protected async Task<bool> IsAdminAsync()
        {
            if (DigiShopPlugin.Context == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public static string Slugify(string value)
        {
            var slug = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
            return slug.Length > 180 ? slug[..180] : slug;
        }

        protected string Text(string key, int max = 500)
        {
            var value = Request.Form[key].ToString().Trim();
            return value.Length > max ? value[..max] : value;
        }

        protected decimal Decimal(string key, decimal fallback = 0)
            => decimal.TryParse(Request.Form[key], NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        protected decimal? OptionalDecimal(string key)
            => decimal.TryParse(Request.Form[key], NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

        protected int Int(string key, int fallback = 0) => int.TryParse(Request.Form[key], out var value) ? value : fallback;

        protected bool Bool(string key) => Request.Form[key].Contains("true");

        protected ProductTrash Trash => new(Db, () => DateTime.UtcNow);

        public static bool TryMoney(string? raw, out decimal value)
            => decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
               || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentUICulture, out value);

        protected DateTime? Date(string key)
            => DateTime.TryParse(Request.Form[key], CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? SharpPress.Localization.SiteTime.FromSite(value) : null;

        public static string DateValue(DateTime? value) => SharpPress.Localization.SiteTime.Input(value);

        protected string Item(string key, int index, int max)
        {
            var value = Request.Form[key].ElementAtOrDefault(index)?.Trim() ?? string.Empty;
            return value.Length > max ? value[..max] : value;
        }

        public static string Plain(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        public static bool IsSafeImage(string url)
            => url.Length == 0 || (url.StartsWith('/') && !url.StartsWith("//")) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}
