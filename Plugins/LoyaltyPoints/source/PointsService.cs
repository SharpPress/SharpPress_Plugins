using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace LoyaltyPoints
{
    public class LoyaltySettings
    {
        [Display(Name = "loyaltypoints.settings.percent", Description = "loyaltypoints.settings.percentHelp")]
        [Range(0, 100)]
        public decimal RewardPercent { get; set; } = 5;

        [Display(Name = "loyaltypoints.settings.value", Description = "loyaltypoints.settings.valueHelp")]
        [Range(0.01, 1000000)]
        public decimal PointValue { get; set; } = 1;

        [Display(Name = "loyaltypoints.settings.minimum", Description = "loyaltypoints.settings.minimumHelp")]
        [Range(0, 100000000)]
        public int MinimumPoints { get; set; }

        [Display(Name = "loyaltypoints.settings.share", Description = "loyaltypoints.settings.shareHelp")]
        [Range(1, 100)]
        public int LargestShare { get; set; } = 100;
    }

    public class LoyaltyEntry : LedgerEntry
    {
    }

    public sealed class PointsService : ICreditSource, IOrderSection, IProductSection, IAccountTab
    {
        public const string PageUrl = "/shop/points";
        public const string SourceId = "points";

        private readonly ITranslator _t;
        private readonly Func<LoyaltySettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<IReadOnlyList<ICreditProducts>> _creditProducts;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public PointsService(IPluginDatabase db, ITranslator translations, Func<LoyaltySettings> settings, Func<IShop?> shop, Func<IReadOnlyList<ICreditProducts>> creditProducts, Func<DateTime> clock)
        {
            _t = translations;
            _settings = settings;
            _shop = shop;
            _creditProducts = creditProducts;
            Ledger = new Ledger<LoyaltyEntry>(db, clock);
        }

        public Ledger<LoyaltyEntry> Ledger { get; }

        public string Id => SourceId;
        public string Label => _t["loyaltypoints.checkout.label"];
        public string ReceiptName => _t["loyaltypoints.title"];
        public bool NeedsCode => false;
        public string Key => SourceId;
        string IAccountTab.Label => _t["loyaltypoints.title"];
        public string Url => PageUrl;
        public ProductPlace Place => ProductPlace.BuyBox;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public string Count(decimal points) => _t.Number(points, "N0");

        private decimal PointValue => Math.Max(0.01m, _settings().PointValue);

        public string Money(decimal amount) => _shop()?.FormatMoney(amount) ?? _t.Number(amount);

        public decimal Worth(decimal points) => Math.Max(0m, points) * PointValue;

        public decimal PointsFor(decimal spent) => spent <= 0 ? 0m : Math.Floor(spent * Math.Clamp(_settings().RewardPercent, 0m, 100m) / 100m / PointValue);

        public async Task<CreditOffer?> OfferAsync(string username, string input, decimal due)
        {
            var points = await Ledger.BalanceAsync(Ledger<LoyaltyEntry>.AccountOf(username));
            if (points <= 0)
                return null;
            var settings = _settings();
            if (points < settings.MinimumPoints)
                return new CreditOffer(0m, _t.Get("loyaltypoints.checkout.minimum", new { points = Count(points), minimum = Count(settings.MinimumPoints) }), _t["loyaltypoints.checkout.tooFew"]);
            var amount = Math.Min(Worth(points), due * Math.Clamp(settings.LargestShare, 1, 100) / 100m);
            return new CreditOffer(amount, _t.Get("loyaltypoints.checkout.balance", new { points = Count(points), amount = Money(Worth(points)) }));
        }

        public async Task<decimal> ReserveAsync(string orderNumber, string username, string input, decimal amount)
            => await Ledger.SpendAsync(Ledger<LoyaltyEntry>.AccountOf(username), orderNumber, Math.Ceiling(amount / PointValue)) ? amount : 0m;

        public Task ReleaseAsync(string orderNumber) => Ledger.GiveBackAsync(orderNumber);

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (status == OrderStatus.Pending || _shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;
            if (Pricing.CountsAsSold(status))
                await EarnAsync(shop, order);
            else
                await Ledger.TakeBackAsync(orderNumber);
        }

        public async Task<decimal> EarnAsync(IShop shop, ShopOrder order)
        {
            var account = Ledger<LoyaltyEntry>.AccountOf(order.Username);
            if (account.Length == 0)
                return 0m;

            await _gate.WaitAsync();
            try
            {
                var earned = (await Ledger.EntriesAsync(account)).Where(entry => entry.OrderNumber == order.Number && entry.Kind == Ledger<LoyaltyEntry>.Added).Sum(entry => entry.Amount);
                if (earned != 0)
                    return earned;

                var excluded = new HashSet<int>();
                foreach (var source in _creditProducts())
                    excluded.UnionWith(await source.ProductIdsAsync());
                var spent = (await shop.OrderItemsAsync(order.Id)).Where(item => !excluded.Contains(item.ProductId)).Sum(item => CreditMath.PaidShare(order, item.LineTotal, order.Currency));
                spent -= (await shop.OrderCreditsAsync(order.Number)).Where(credit => credit.SourceId == SourceId).Sum(credit => credit.Amount);
                var points = PointsFor(spent);
                if (points > 0)
                    await Ledger.AddForOrderAsync(account, order.Number, points);
                return points;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            if (!Pricing.CountsAsSold(order.Status) || _shop() is not { } shop)
                return string.Empty;
            if (order.Username.Length == 0)
                return _settings().RewardPercent > 0 ? $"<p class=\"shop-help\">{E(_t["loyaltypoints.order.guest"])}</p>" : string.Empty;
            var points = await EarnAsync(shop, order);
            return points > 0 ? $"<p class=\"shop-help\">{E(_t.Get("loyaltypoints.order.earned", new { points = Count(points) }))}</p>" : string.Empty;
        }

        public async Task<string> HtmlAsync(HttpContext http, ProductInfo product)
        {
            foreach (var source in _creditProducts())
            {
                if ((await source.ProductIdsAsync()).Contains(product.Id))
                    return string.Empty;
            }
            var points = PointsFor(product.Product.PriceNow());
            return points > 0 && product.InStock ? $"<p class=\"shop-help\">{E(_t.Get("loyaltypoints.product.earn", new { points = Count(points) }))}</p>" : string.Empty;
        }

        public static string EntryText(LoyaltyEntry entry) => entry.Kind switch
        {
            Ledger<LoyaltyEntry>.Added => entry.Amount >= 0 ? "loyaltypoints.entry.earned" : "loyaltypoints.entry.takenBack",
            Ledger<LoyaltyEntry>.Spent => entry.Amount < 0 ? "loyaltypoints.entry.spent" : "loyaltypoints.entry.returned",
            _ => "loyaltypoints.entry.adjusted"
        };

        public async Task<string> PageAsync(string username)
        {
            var account = Ledger<LoyaltyEntry>.AccountOf(username);
            var points = Math.Max(0m, await Ledger.BalanceAsync(account));
            var entries = (await Ledger.EntriesAsync(account)).Take(100).ToList();
            var html = new StringBuilder($"<header class=\"shop-head\"><h1>{E(_t["loyaltypoints.title"])}</h1></header>");
            html.Append($"<p class=\"shop-notice\"><strong>{E(_t.Get("loyaltypoints.page.balance", new { points = Count(points) }))}</strong> {E(_t.Get("loyaltypoints.page.worth", new { amount = Money(Worth(points)) }))}</p>");
            html.Append($"<p class=\"shop-help\">{E(_t.Get("loyaltypoints.page.help", new { percent = _t.Number(_settings().RewardPercent, "0.##") }))}</p>");
            if (entries.Count == 0)
                return html.Append($"<p>{E(_t["loyaltypoints.page.empty"])}</p>").ToString();
            html.Append("<ul class=\"shop-account-list\">");
            foreach (var entry in entries)
                html.Append($"<li class=\"shop-account-row\"><div>{E(_t[EntryText(entry)])}{(entry.OrderNumber.Length > 0 ? $" <bdi>{E(entry.OrderNumber)}</bdi>" : "")}{(entry.Note.Length > 0 ? $" <bdi>{E(entry.Note)}</bdi>" : "")}<p class=\"shop-help\">{E(_t.Date(entry.CreatedAt, "g"))}</p></div><strong dir=\"ltr\">{(entry.Amount > 0 ? "+" : "−")}{E(Count(Math.Abs(entry.Amount)))}</strong></li>");
            return html.Append("</ul>").ToString();
        }
    }
}
