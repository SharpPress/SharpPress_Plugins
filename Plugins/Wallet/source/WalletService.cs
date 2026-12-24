using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace Wallet
{
    public class WalletSettings
    {
        [Display(Name = "wallet.settings.refund", Description = "wallet.settings.refundHelp")]
        public bool RefundToWallet { get; set; }
    }

    public class WalletProduct : FeatherData
    {
        public int ProductId { get; set; }
    }

    public class WalletEntry : LedgerEntry
    {
    }

    public sealed class WalletService : ICreditSource, ICreditProducts, IOrderSection, IProductEditorSection, IAccountTab
    {
        public const string PageUrl = "/shop/wallet";
        public const string SourceId = "wallet";
        public const string RefundPrefix = "refund:";

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<WalletSettings> _settings;
        private readonly Func<IShop?> _shop;

        public WalletService(IPluginDatabase db, ITranslator translations, Func<WalletSettings> settings, Func<IShop?> shop, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _shop = shop;
            Ledger = new Ledger<WalletEntry>(db, clock);
        }

        public Ledger<WalletEntry> Ledger { get; }

        public string Id => SourceId;
        public string Label => _t["wallet.checkout.label"];
        public string ReceiptName => _t["wallet.title"];
        public bool NeedsCode => false;
        public string Key => SourceId;
        string IAccountTab.Label => _t["wallet.title"];
        public string Title => _t["wallet.editor.title"];
        public string Url => PageUrl;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public string Money(decimal amount) => _shop()?.FormatMoney(amount) ?? _t.Number(amount);

        public async Task<CreditOffer?> OfferAsync(string username, string input, decimal due)
        {
            var balance = await Ledger.BalanceAsync(Ledger<WalletEntry>.AccountOf(username));
            return balance <= 0 ? null : new CreditOffer(balance, _t.Get("wallet.checkout.balance", new { amount = Money(balance) }));
        }

        public async Task<decimal> ReserveAsync(string orderNumber, string username, string input, decimal amount)
            => await Ledger.SpendAsync(Ledger<WalletEntry>.AccountOf(username), orderNumber, amount) ? amount : 0m;

        public Task ReleaseAsync(string orderNumber) => Ledger.GiveBackAsync(orderNumber);

        public async Task<IReadOnlyCollection<int>> ProductIdsAsync()
            => (await _db.GetAllAsync<WalletProduct>()).Select(row => row.ProductId).ToHashSet();

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (status == OrderStatus.Pending || _shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;

            if (Pricing.CountsAsSold(status))
            {
                await Ledger.TakeBackAsync(RefundPrefix + orderNumber);
                await TopUpAsync(shop, order);
                return;
            }

            await Ledger.TakeBackAsync(orderNumber);
            if (status == OrderStatus.Refunded && _settings().RefundToWallet && order.PaidAt != null && order.Username.Length > 0 && order.Due() > 0)
                await Ledger.AddForOrderAsync(Ledger<WalletEntry>.AccountOf(order.Username), RefundPrefix + orderNumber, order.Due());
        }

        public async Task<decimal> TopUpAsync(IShop shop, ShopOrder order)
        {
            var account = Ledger<WalletEntry>.AccountOf(order.Username);
            if (account.Length == 0)
                return 0m;
            var added = (await Ledger.EntriesAsync(account)).Where(entry => entry.OrderNumber == order.Number && entry.Kind == Ledger<WalletEntry>.Added).Sum(entry => entry.Amount);
            if (added != 0)
                return added;
            var products = await ProductIdsAsync();
            var amount = (await shop.OrderItemsAsync(order.Id)).Where(item => products.Contains(item.ProductId)).Sum(item => CreditMath.PaidShare(order, item.LineTotal, order.Currency));
            if (amount > 0)
                await Ledger.AddForOrderAsync(account, order.Number, amount);
            return amount;
        }

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            if (_shop() is not { } shop)
                return string.Empty;
            var products = await ProductIdsAsync();
            if (!items.Any(item => products.Contains(item.ProductId)))
                return string.Empty;
            if (order.Username.Length == 0)
                return $"<p class=\"shop-notice\">{E(_t["wallet.order.guest"])}</p>";
            if (!Pricing.CountsAsSold(order.Status))
                return string.Empty;
            return $"<p class=\"shop-notice\">{E(_t.Get("wallet.order.added", new { amount = Money(await TopUpAsync(shop, order)) }))} <a href=\"{PageUrl}\">{E(_t["wallet.title"])}</a></p>";
        }

        public async Task<string> HtmlAsync(Product product)
        {
            var on = await _db.FindAsync<WalletProduct>(row => row.ProductId == product.Id) != null;
            return $"<p class=\"help\">{E(_t["wallet.editor.help"])}</p><label class=\"check\"><input type=\"checkbox\" name=\"wallet-on\" value=\"true\"{(on ? " checked" : "")} /> {E(_t["wallet.editor.on"])}</label>";
        }

        public async Task<string?> SaveAsync(Product product, IFormCollection form)
        {
            var row = await _db.FindAsync<WalletProduct>(row => row.ProductId == product.Id);
            var on = form["wallet-on"].Contains("true");
            if (!on && row != null)
                await _db.DeleteAsync<WalletProduct>(row.Id);
            if (on && row == null)
                await _db.SaveAsync(new WalletProduct { ProductId = product.Id });
            if (on && _shop() is { } shop)
                await shop.SetShippingAsync(product.Id, false);
            return null;
        }

        public static string EntryText(WalletEntry entry) => entry.Kind switch
        {
            Ledger<WalletEntry>.Added when entry.OrderNumber.StartsWith(RefundPrefix, StringComparison.Ordinal) => entry.Amount >= 0 ? "wallet.entry.refund" : "wallet.entry.refundTaken",
            Ledger<WalletEntry>.Added => entry.Amount >= 0 ? "wallet.entry.topUp" : "wallet.entry.topUpTaken",
            Ledger<WalletEntry>.Spent => entry.Amount < 0 ? "wallet.entry.spent" : "wallet.entry.returned",
            _ => "wallet.entry.adjusted"
        };

        public static string OrderOf(WalletEntry entry)
            => entry.OrderNumber.StartsWith(RefundPrefix, StringComparison.Ordinal) ? entry.OrderNumber[RefundPrefix.Length..] : entry.OrderNumber;

        public async Task<string> PageAsync(string username, string antiforgery)
        {
            var account = Ledger<WalletEntry>.AccountOf(username);
            var html = new StringBuilder($"<header class=\"shop-head\"><h1>{E(_t["wallet.title"])}</h1></header>");
            html.Append($"<p class=\"shop-notice\">{E(_t["wallet.page.balance"])} <strong>{E(Money(await Ledger.BalanceAsync(account)))}</strong></p><p class=\"shop-help\">{E(_t["wallet.page.help"])}</p>");

            var products = _shop() is { } shop ? (await shop.ProductInfoAsync((await ProductIdsAsync()).ToList())).Where(product => product.InStock).ToList() : new List<ProductInfo>();
            if (products.Count > 0)
            {
                html.Append($"<h2>{E(_t["wallet.page.topUp"])}</h2><div class=\"shop-chips\">");
                foreach (var product in products)
                {
                    if (product.Variants.Count == 0)
                        html.Append(Button(product.Id, 0, product.Price, antiforgery));
                    foreach (var variant in product.Variants.Where(variant => !product.Product.TrackStock || variant.Stock > 0))
                        html.Append(Button(product.Id, variant.Id, Money(Pricing.UnitPrice(product.Product, variant)), antiforgery));
                }
                html.Append("</div>");
            }

            var entries = (await Ledger.EntriesAsync(account)).Take(100).ToList();
            html.Append($"<h2>{E(_t["wallet.page.history"])}</h2>");
            if (entries.Count == 0)
                return html.Append($"<p class=\"shop-help\">{E(_t["wallet.page.empty"])}</p>").ToString();
            html.Append("<ul class=\"shop-account-list\">");
            foreach (var entry in entries)
                html.Append($"<li class=\"shop-account-row\"><div>{E(_t[EntryText(entry)])}{(entry.OrderNumber.Length > 0 ? $" <bdi>{E(OrderOf(entry))}</bdi>" : "")}{(entry.Note.Length > 0 ? $" <bdi>{E(entry.Note)}</bdi>" : "")}<p class=\"shop-help\">{E(_t.Date(entry.CreatedAt, "g"))}</p></div><strong>{(entry.Amount > 0 ? "+" : "−")} <bdi>{E(Money(Math.Abs(entry.Amount)))}</bdi></strong></li>");
            return html.Append("</ul>").ToString();
        }

        private static string Button(int productId, int variantId, string label, string antiforgery)
            => $"<form method=\"post\" action=\"/shop/cart/add\" hx-boost=\"false\">{antiforgery}<input type=\"hidden\" name=\"productId\" value=\"{productId}\" /><input type=\"hidden\" name=\"variantId\" value=\"{variantId}\" /><input type=\"hidden\" name=\"quantity\" value=\"1\" /><button type=\"submit\" class=\"shop-button-quiet\">{E(label)}</button></form>";
    }
}
