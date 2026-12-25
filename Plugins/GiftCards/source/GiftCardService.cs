using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace GiftCards
{
    public class GiftCard : FeatherData
    {
        [StringLength(20)] public string Code { get; set; } = string.Empty;
        public decimal Value { get; set; }
        [StringLength(3)] public string Currency { get; set; } = string.Empty;
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public int OrderItemId { get; set; }
        public int Position { get; set; }
        public bool Disabled { get; set; }
        [StringLength(200)] public string Note { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ExpiresAt { get; set; }

        public string Account() => "card:" + Id.ToString(CultureInfo.InvariantCulture);
    }

    public class GiftCardProduct : FeatherData
    {
        public int ProductId { get; set; }
        public int ValidDays { get; set; }
    }

    public class GiftCardEntry : LedgerEntry
    {
    }

    public sealed class GiftCardService : ICreditSource, ICreditProducts, IOrderSection, IProductEditorSection
    {
        public const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        public const int CodeLength = 16;

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<IShop?> _shop;
        private readonly Func<string, string, string, Task> _mail;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public GiftCardService(IPluginDatabase db, ITranslator translations, Func<IShop?> shop, Func<string, string, string, Task> mail, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _shop = shop;
            _mail = mail;
            _clock = clock;
            Ledger = new Ledger<GiftCardEntry>(db, clock);
        }

        public Ledger<GiftCardEntry> Ledger { get; }

        public string Id => "giftcard";
        public string Label => _t["giftcards.checkout.label"];
        public string ReceiptName => _t["giftcards.editor.title"];
        public bool NeedsCode => true;
        public string Key => "giftcard";
        public string Title => _t["giftcards.editor.title"];

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static string NewCode() => RandomNumberGenerator.GetString(Letters, CodeLength);

        public static string Normalize(string? code)
            => new((code ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Take(CodeLength + 1).ToArray());

        public static string Show(string code)
            => string.Join('-', code.Chunk(4).Select(part => new string(part)));

        public async Task<GiftCard?> FindAsync(string? rawCode)
        {
            var code = Normalize(rawCode);
            return code.Length != CodeLength ? null : await _db.FindAsync<GiftCard>(card => card.Code == code);
        }

        private string Money(decimal amount) => _shop()?.FormatMoney(amount) ?? _t.Number(amount);

        public async Task<CreditOffer?> OfferAsync(string username, string input, decimal due)
        {
            if (input.Length == 0)
                return new CreditOffer(0m);
            if (await FindAsync(input) is not { } card || !card.Currency.Equals(_shop()?.Currency, StringComparison.OrdinalIgnoreCase))
                return new CreditOffer(0m, Problem: _t["giftcards.error.unknown"]);
            if (card.Disabled)
                return new CreditOffer(0m, Problem: _t["giftcards.error.disabled"]);
            if (card.ExpiresAt is { } expires && expires <= _clock())
                return new CreditOffer(0m, Problem: _t["giftcards.error.expired"]);
            var balance = await Ledger.BalanceAsync(card.Account());
            return balance <= 0
                ? new CreditOffer(0m, Problem: _t["giftcards.error.empty"])
                : new CreditOffer(balance, _t.Get("giftcards.checkout.balance", new { amount = Money(balance) }));
        }

        public async Task<decimal> ReserveAsync(string orderNumber, string username, string input, decimal amount)
            => await FindAsync(input) is { Disabled: false } card && await Ledger.SpendAsync(card.Account(), orderNumber, amount) ? amount : 0m;

        public Task ReleaseAsync(string orderNumber) => Ledger.GiveBackAsync(orderNumber);

        public async Task<IReadOnlyCollection<int>> ProductIdsAsync()
            => (await _db.GetAllAsync<GiftCardProduct>()).Select(row => row.ProductId).ToHashSet();

        public async Task<IReadOnlyList<string>> ImportAsync(System.Text.Json.JsonElement data)
        {
            if (data.ValueKind != System.Text.Json.JsonValueKind.Object || !data.TryGetProperty("products", out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array)
                return new[] { "The starter content must have a list of products." };

            var problems = new List<string>();
            var shop = _shop();
            var products = shop == null ? Array.Empty<Product>() : await shop.ProductsAsync();
            foreach (var item in list.EnumerateArray().Where(item => item.ValueKind == System.Text.Json.JsonValueKind.Object))
            {
                var slug = item.TryGetProperty("product", out var name) && name.ValueKind == System.Text.Json.JsonValueKind.String ? name.GetString() : string.Empty;
                if (products.FirstOrDefault(product => product.Slug == slug) is not { } product)
                {
                    problems.Add($"No product has the address \"{slug}\".");
                    continue;
                }

                if (await _db.FindAsync<GiftCardProduct>(row => row.ProductId == product.Id) != null)
                    continue;
                var days = item.TryGetProperty("days", out var given) && given.ValueKind == System.Text.Json.JsonValueKind.Number && given.TryGetInt32(out var number) ? number : 0;
                await _db.SaveAsync(new GiftCardProduct { ProductId = product.Id, ValidDays = Math.Clamp(days, 0, 3650) });
                await shop!.SetShippingAsync(product.Id, false);
            }

            return problems;
        }

        public async Task<GiftCard> CreateAsync(decimal value, int validDays, string note, string by)
        {
            var card = new GiftCard
            {
                Code = NewCode(),
                Value = value,
                Currency = _shop()?.Currency ?? string.Empty,
                Note = note.Length > 200 ? note[..200] : note,
                CreatedAt = _clock(),
                ExpiresAt = validDays > 0 ? _clock().AddDays(validDays) : null
            };
            await _db.SaveAsync(card);
            await Ledger.AdjustAsync(card.Account(), value, card.Note, by);
            return card;
        }

        public async Task<IReadOnlyList<GiftCard>> ForOrderAsync(string orderNumber)
            => (await _db.WhereAsync<GiftCard>(card => card.OrderNumber == orderNumber)).OrderBy(card => card.Id).ToList();

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (status == OrderStatus.Pending || _shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;

            var created = new List<GiftCard>();
            await _gate.WaitAsync();
            try
            {
                var cards = await ForOrderAsync(orderNumber);
                if (!Pricing.CountsAsSold(status))
                {
                    await Ledger.TakeBackAsync(orderNumber);
                    foreach (var card in cards.Where(card => !card.Disabled))
                    {
                        card.Disabled = true;
                        await _db.SaveAsync(card);
                    }
                    return;
                }

                var products = (await _db.GetAllAsync<GiftCardProduct>()).GroupBy(row => row.ProductId).ToDictionary(group => group.Key, group => group.First());
                foreach (var item in (await shop.OrderItemsAsync(order.Id)).Where(item => item.Quantity > 0))
                {
                    var known = cards.Where(card => card.OrderItemId == item.Id).ToDictionary(card => card.Position);
                    if (known.Count == 0 && !products.ContainsKey(item.ProductId))
                        continue;
                    var value = CreditPlan.Floor(CreditMath.PaidShare(order, item.LineTotal, order.Currency) / item.Quantity, DigiShop.Money.Digits(order.Currency));
                    if (value <= 0)
                        continue;
                    for (var position = 1; position <= item.Quantity; position++)
                    {
                        if (!known.TryGetValue(position, out var card))
                        {
                            var days = products.GetValueOrDefault(item.ProductId)?.ValidDays ?? 0;
                            card = new GiftCard
                            {
                                Code = NewCode(),
                                Value = value,
                                Currency = order.Currency,
                                OrderNumber = orderNumber,
                                OrderItemId = item.Id,
                                Position = position,
                                CreatedAt = _clock(),
                                ExpiresAt = days > 0 ? _clock().AddDays(days) : null
                            };
                            await _db.SaveAsync(card);
                            created.Add(card);
                        }
                        else if (card.Disabled && await WasTakenBackAsync(card))
                        {
                            card.Disabled = false;
                            await _db.SaveAsync(card);
                        }

                        await Ledger.AddForOrderAsync(card.Account(), orderNumber, card.Value);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }

            if (created.Count > 0 && order.Email.Length > 0)
                await _mail(order.Email, _t.Get("giftcards.mail.subject", new { number = order.Number }), Mail(created));
        }

        private async Task<bool> WasTakenBackAsync(GiftCard card)
            => (await Ledger.EntriesAsync(card.Account())).Where(entry => entry.Kind == Ledger<GiftCardEntry>.Added).Sum(entry => entry.Amount) == 0m;

        private string Until(GiftCard card)
            => card.ExpiresAt is { } expires ? _t.Get("giftcards.order.until", new { date = _t.Date(expires, "d") }) : _t["giftcards.order.noExpiry"];

        private string Mail(IReadOnlyList<GiftCard> cards)
        {
            var html = new StringBuilder($"<div dir=\"{(_t.IsRightToLeft ? "rtl" : "ltr")}\" style=\"font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;\"><p>{E(_t["giftcards.mail.body"])}</p>");
            foreach (var card in cards)
                html.Append($"<p style=\"padding:14px;border:1px solid #dddddd;border-radius:6px;\"><strong>{E(Money(card.Value))}</strong><br /><span dir=\"ltr\" style=\"font-size:20px;font-family:Consolas,monospace;\">{E(Show(card.Code))}</span><br />{E(Until(card))}</p>");
            return html.Append($"<p>{E(_t["giftcards.order.help"])}</p></div>").ToString();
        }

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var cards = await ForOrderAsync(order.Number);
            if (cards.Count == 0)
            {
                var gifts = await ProductIdsAsync();
                return order.Status == OrderStatus.Pending && items.Any(item => gifts.Contains(item.ProductId))
                    ? $"<h2>{E(_t["giftcards.order.title"])}</h2><p class=\"shop-help\">{E(_t["giftcards.order.later"])}</p>"
                    : string.Empty;
            }

            if (!Pricing.CountsAsSold(order.Status))
                return string.Empty;
            var html = new StringBuilder($"<h2>{E(_t["giftcards.order.title"])}</h2><p class=\"shop-help\">{E(_t["giftcards.order.help"])}</p><ul class=\"shop-mini-lines\">");
            foreach (var card in cards)
                html.Append($"<li><span class=\"shop-mini-name\"><code dir=\"ltr\">{E(Show(card.Code))}</code> <small>{E(card.Disabled ? _t["giftcards.error.disabled"] : Until(card))}</small></span><strong>{E(Money(Math.Max(0m, await Ledger.BalanceAsync(card.Account()))))}</strong></li>");
            return html.Append("</ul>").ToString();
        }

        public async Task<string> HtmlAsync(Product product)
        {
            var row = await _db.FindAsync<GiftCardProduct>(row => row.ProductId == product.Id);
            return $"""
                <p class="help">{E(_t["giftcards.editor.help"])}</p>
                <label class="check"><input type="checkbox" name="giftcard-on" value="true"{(row != null ? " checked" : "")} /> {E(_t["giftcards.editor.on"])}</label>
                <div class="form-group"><label for="giftcard-days">{E(_t["giftcards.editor.days"])}</label><input id="giftcard-days" name="giftcard-days" type="number" min="0" max="3650" value="{row?.ValidDays ?? 0}" /><p class="field-help">{E(_t["giftcards.editor.daysHelp"])}</p></div>
                """;
        }

        public async Task<string?> SaveAsync(Product product, IFormCollection form)
        {
            var row = await _db.FindAsync<GiftCardProduct>(row => row.ProductId == product.Id);
            if (!form["giftcard-on"].Contains("true"))
            {
                if (row != null)
                    await _db.DeleteAsync<GiftCardProduct>(row.Id);
                return null;
            }

            row ??= new GiftCardProduct { ProductId = product.Id };
            row.ValidDays = int.TryParse(form["giftcard-days"], out var days) ? Math.Clamp(days, 0, 3650) : 0;
            await _db.SaveAsync(row);
            if (_shop() is { } shop)
                await shop.SetShippingAsync(product.Id, false);
            return null;
        }
    }
}
