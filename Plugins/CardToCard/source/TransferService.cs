using System.ComponentModel.DataAnnotations;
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

namespace CardToCard
{
    public class CardToCardSettings
    {
        [Display(Name = "cardtocard.settings.card", Description = "cardtocard.settings.cardHelp")]
        [StringLength(30)]
        public string CardNumber { get; set; } = string.Empty;

        [Display(Name = "cardtocard.settings.holder")]
        [StringLength(120)]
        public string HolderName { get; set; } = string.Empty;

        [Display(Name = "cardtocard.settings.bank")]
        [StringLength(80)]
        public string BankName { get; set; } = string.Empty;

        [Display(Name = "cardtocard.settings.iban", Description = "cardtocard.settings.ibanHelp")]
        [StringLength(40)]
        public string Iban { get; set; } = string.Empty;

        [Display(Name = "cardtocard.settings.note", Description = "cardtocard.settings.noteHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(1000)]
        public string Note { get; set; } = string.Empty;

        [Display(Name = "cardtocard.settings.hours", Description = "cardtocard.settings.hoursHelp")]
        [Range(0, 720)]
        public int HoursToPay { get; set; }
    }

    public enum TransferState
    {
        Waiting,
        Approved,
        Rejected
    }

    public class CardTransfer : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        [StringLength(3)] public string Currency { get; set; } = string.Empty;
        [StringLength(4)] public string PayerCard { get; set; } = string.Empty;
        [StringLength(60)] public string Reference { get; set; } = string.Empty;
        [StringLength(80)] public string FileName { get; set; } = string.Empty;
        public TransferState State { get; set; } = TransferState.Waiting;
        [StringLength(500)] public string Note { get; set; } = string.Empty;
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
        public DateTime? ReviewedAt { get; set; }
        [StringLength(50)] public string ReviewedBy { get; set; } = string.Empty;
    }

    public sealed class TransferService : IPaymentGateway, IOrderSection, IOrderMailSection, IAdminOrderSection
    {
        public const string Url = "/shop/card-to-card";
        public const string ReceiptUrl = "/admin/shop/card-receipt";
        public const string AdminUrl = "/admin/shop/card-transfers";
        public const int MaxBytes = 5 * 1024 * 1024;
        public const int MaxAttempts = 5;
        public static readonly string[] Problems = { "noFile", "tooBig", "badFile", "waiting", "closed", "tooMany" };

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<CardToCardSettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<HttpContext, string> _antiforgery;
        private readonly string _folder;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public TransferService(IPluginDatabase db, ITranslator translations, Func<CardToCardSettings> settings, Func<IShop?> shop, Func<HttpContext, string> antiforgery, string folder, Func<DateTime> clock)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _shop = shop;
            _antiforgery = antiforgery;
            _folder = folder;
            _clock = clock;
        }

        public string Id => "card-to-card";
        public string Name => _t["cardtocard.name"];
        public string Description => _t["cardtocard.help"];
        public bool WaitsForShop => true;
        public bool OnTop => true;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public string Money(decimal amount, string currency) => DigiShop.Money.Format(amount, currency, _t.Culture);

        public static string Digits(string? value)
            => string.Concat((value ?? string.Empty).Where(char.IsDigit).Select(digit => ((int)char.GetNumericValue(digit)).ToString(System.Globalization.CultureInfo.InvariantCulture)));

        public static string Latin(string? value, int max)
        {
            var text = string.Concat((value ?? string.Empty).Trim().Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c));
            return text.Length > max ? text[..max] : text;
        }

        public static bool CardLooksRight(string? value)
        {
            var digits = Digits(value);
            if (digits.Length is < 16 or > 19)
                return false;
            var sum = 0;
            for (var i = 0; i < digits.Length; i++)
            {
                var digit = digits[digits.Length - 1 - i] - '0';
                if (i % 2 == 1 && (digit *= 2) > 9)
                    digit -= 9;
                sum += digit;
            }

            return sum % 10 == 0;
        }

        public static string ShowCard(string? value) => string.Join(' ', Digits(value).Chunk(4).Select(part => new string(part)));

        public static string? ImageExtension(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return ".jpg";
            if (bytes.Length > 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
                return ".png";
            if (bytes.Length > 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
                return ".webp";
            return null;
        }

        public PaymentOffer Offer(PaymentTerms terms) => new(CardLooksRight(_settings().CardNumber));

        public Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken cancellationToken)
            => Task.FromResult(PaymentStart.Done(PaymentResult.Pending()));

        public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken cancellationToken)
            => Task.FromResult(PaymentResult.Pending());

        private bool IsOurs(ShopOrder order) => order.GatewayId.Equals(Id, StringComparison.OrdinalIgnoreCase);

        public async Task<IReadOnlyList<CardTransfer>> ForOrderAsync(string orderNumber)
            => (await _db.WhereAsync<CardTransfer>(transfer => transfer.OrderNumber == orderNumber)).OrderByDescending(transfer => transfer.Id).ToList();

        public async Task<string?> SendAsync(ShopOrder order, byte[] image, string? card, string? reference)
        {
            if (!IsOurs(order) || order.Status != OrderStatus.Pending)
                return "closed";
            if (image.Length == 0)
                return "noFile";
            if (image.Length > MaxBytes)
                return "tooBig";
            if (ImageExtension(image) is not { } extension)
                return "badFile";

            var payer = Digits(card);
            var transfer = new CardTransfer
            {
                OrderNumber = order.Number,
                Amount = order.Due(),
                Currency = order.Currency,
                PayerCard = payer.Length > 4 ? payer[^4..] : payer,
                Reference = Latin(reference, 60),
                FileName = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant() + extension,
                SentAt = _clock()
            };

            await _gate.WaitAsync();
            try
            {
                var earlier = await ForOrderAsync(order.Number);
                if (earlier.Any(item => item.State == TransferState.Waiting))
                    return "waiting";
                if (earlier.Count >= MaxAttempts)
                    return "tooMany";
                Directory.CreateDirectory(_folder);
                await File.WriteAllBytesAsync(Path.Combine(_folder, transfer.FileName), image);
                await _db.SaveAsync(transfer);
            }
            finally
            {
                _gate.Release();
            }

            if (_shop() is { } shop)
                await shop.MailOwnerAsync(order.Number, _t.Get("cardtocard.mail.owner.subject", new { number = order.Number }),
                    $"<p>{E(_t.Get("cardtocard.mail.owner.body", new { number = order.Number, amount = Money(transfer.Amount, transfer.Currency) }))}</p>");
            return null;
        }

        public async Task<(string? Path, string Type)> ReceiptAsync(int id)
        {
            if (await _db.GetAsync<CardTransfer>(id) is not { FileName.Length: > 0 } transfer)
                return (null, string.Empty);
            var path = Path.Combine(_folder, Path.GetFileName(transfer.FileName));
            var type = Path.GetExtension(path) switch { ".jpg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", _ => string.Empty };
            return File.Exists(path) && type.Length > 0 ? (path, type) : (null, string.Empty);
        }

        public async Task<string?> ApproveAsync(int id, string by)
        {
            await _gate.WaitAsync();
            try
            {
                if (_shop() is not { } shop || await _db.GetAsync<CardTransfer>(id) is not { State: not TransferState.Approved } transfer || await shop.FindOrderAsync(transfer.OrderNumber) is not { } order)
                    return "missing";
                if (!IsOurs(order) || order.Status is not (OrderStatus.Pending or OrderStatus.Failed))
                    return "closed";

                await shop.ApplyPaymentAsync(order.Number, Id, PaymentResult.Paid(transfer.Reference));
                if ((await shop.FindOrderAsync(order.Number))?.PaidAt == null)
                    return "notPaid";
                transfer.State = TransferState.Approved;
                transfer.Note = string.Empty;
                transfer.ReviewedAt = _clock();
                transfer.ReviewedBy = by;
                await _db.SaveAsync(transfer);
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<string?> RejectAsync(int id, string? note, string by)
        {
            CardTransfer transfer;
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<CardTransfer>(id) is not { State: TransferState.Waiting } found)
                    return "missing";
                transfer = found;
                var text = (note ?? string.Empty).Trim();
                transfer.State = TransferState.Rejected;
                transfer.Note = text.Length > 500 ? text[..500] : text;
                transfer.ReviewedAt = _clock();
                transfer.ReviewedBy = by;
                await _db.SaveAsync(transfer);
            }
            finally
            {
                _gate.Release();
            }

            if (_shop() is { } shop)
                await shop.MailCustomerAsync(transfer.OrderNumber, _t.Get("cardtocard.mail.rejected.subject", new { number = transfer.OrderNumber }),
                    $"<p>{E(_t["cardtocard.mail.rejected.body"])}</p>{(transfer.Note.Length > 0 ? $"<p dir=\"auto\"><strong>{E(transfer.Note)}</strong></p>" : "")}");
            return null;
        }

        public async Task ExpireAsync()
        {
            var hours = _settings().HoursToPay;
            if (hours <= 0 || _shop() is not { } shop)
                return;

            foreach (var order in (await _db.WhereAsync<ShopOrder>(order => order.GatewayId == "card-to-card")).Where(order => order.Status == OrderStatus.Pending))
            {
                var latest = (await ForOrderAsync(order.Number)).FirstOrDefault();
                if (latest?.State == TransferState.Waiting || _clock() - (latest?.ReviewedAt ?? order.CreatedAt) < TimeSpan.FromHours(hours))
                    continue;
                await shop.ApplyPaymentAsync(order.Number, Id, PaymentResult.Failed(_t["cardtocard.order.expired"]));
            }
        }

        private string CardHtml(ShopOrder order, bool mail)
        {
            var settings = _settings();
            var code = mail ? " style=\"font-size:18px;font-weight:bold;\"" : " class=\"shop-copy\"";
            var html = new StringBuilder($"<p><strong>{E(_t.Get("cardtocard.order.pay", new { amount = Money(order.Due(), order.Currency) }))}</strong></p>");
            html.Append($"<p><span{code} dir=\"ltr\">{E(ShowCard(settings.CardNumber))}</span></p>");
            var owner = string.Join(" · ", new[] { settings.HolderName.Trim(), settings.BankName.Trim() }.Where(part => part.Length > 0));
            if (owner.Length > 0)
                html.Append($"<p><bdi>{E(owner)}</bdi></p>");
            if (settings.Iban.Trim().Length > 0)
                html.Append($"<p>{E(_t["cardtocard.order.iban"])} <span{code} dir=\"ltr\">{E(settings.Iban.Trim())}</span></p>");
            if (settings.Note.Trim().Length > 0)
                html.Append($"<p dir=\"auto\" style=\"white-space:pre-line\">{E(settings.Note.Trim())}</p>");
            if (settings.HoursToPay > 0)
                html.Append($"<p>{E(_t.Get("cardtocard.order.hours", new { hours = _t.Number(settings.HoursToPay) }))}</p>");
            return html.ToString();
        }

        public Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items) => Task.FromResult(string.Empty);

        public async Task<string> PageHtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            if (!IsOurs(order) || order.Status != OrderStatus.Pending)
                return string.Empty;

            var transfers = await ForOrderAsync(order.Number);
            var latest = transfers.FirstOrDefault();
            var html = new StringBuilder("<section class=\"shop-panel\" id=\"card-to-card\">");
            if (latest?.State == TransferState.Waiting)
                return html.Append($"<p role=\"status\"><strong>{E(_t["cardtocard.order.received"])}</strong></p><p class=\"shop-help\">{E(_t.Get("cardtocard.order.receivedHelp", new { date = _t.Date(latest.SentAt, "g") }))}</p></section>").ToString();

            var problem = http.Request.Query["receipt"].ToString();
            if (Problems.Contains(problem))
                html.Append($"<p class=\"shop-notice shop-notice-error\" role=\"alert\">{E(_t["cardtocard.problem." + problem])}</p>");
            else if (latest?.State == TransferState.Rejected)
                html.Append($"<div class=\"shop-notice shop-notice-error\" role=\"alert\"><p>{E(_t["cardtocard.order.rejected"])}</p>{(latest.Note.Length > 0 ? $"<p dir=\"auto\">{E(latest.Note)}</p>" : "")}</div>");
            if (transfers.Count >= MaxAttempts)
                return html.Append($"<p>{E(_t["cardtocard.problem.tooMany"])}</p></section>").ToString();

            html.Append(CardHtml(order, false));
            html.Append($"<form method=\"post\" action=\"{E(http.Request.PathBase + Url + "/" + Uri.EscapeDataString(order.Number))}\" enctype=\"multipart/form-data\" hx-boost=\"false\">{_antiforgery(http)}<input type=\"hidden\" name=\"key\" value=\"{E(order.AccessKey)}\" />");
            html.Append($"<div class=\"shop-field\"><label for=\"c2c-receipt\">{E(_t["cardtocard.form.receipt"])}</label><input id=\"c2c-receipt\" name=\"receipt\" type=\"file\" accept=\"image/jpeg,image/png,image/webp\" required aria-describedby=\"c2c-receipt-help\" /><p class=\"shop-help\" id=\"c2c-receipt-help\">{E(_t["cardtocard.form.receiptHelp"])}</p></div>");
            html.Append($"<div class=\"shop-field\"><label for=\"c2c-card\">{E(_t["cardtocard.form.card"])} <span class=\"shop-optional\">{E(_t["cardtocard.form.optional"])}</span></label><input id=\"c2c-card\" name=\"card\" type=\"text\" inputmode=\"numeric\" maxlength=\"4\" dir=\"ltr\" autocomplete=\"off\" /></div>");
            html.Append($"<div class=\"shop-field\"><label for=\"c2c-reference\">{E(_t["cardtocard.form.reference"])} <span class=\"shop-optional\">{E(_t["cardtocard.form.optional"])}</span></label><input id=\"c2c-reference\" name=\"reference\" type=\"text\" maxlength=\"60\" dir=\"ltr\" autocomplete=\"off\" /></div>");
            return html.Append($"<button type=\"submit\" class=\"shop-button\">{E(_t["cardtocard.form.send"])}</button></form></section>").ToString();
        }

        public Task<string> MailHtmlAsync(ShopOrder order, OrderStatus status)
            => Task.FromResult(IsOurs(order) && status == OrderStatus.Pending ? CardHtml(order, true) + $"<p>{E(_t["cardtocard.mail.next"])}</p>" : string.Empty);

        public async Task<string> HtmlAsync(HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            if (!IsOurs(order))
                return string.Empty;
            var latest = (await ForOrderAsync(order.Number)).FirstOrDefault();
            if (latest == null)
                return order.Status == OrderStatus.Pending ? $"<p class=\"help\">{E(_t["cardtocard.admin.noReceipt"])}</p>" : string.Empty;
            return $"<p><span class=\"badge {BadgeOf(latest.State)}\">{E(_t["cardtocard.state." + latest.State])}</span> <a class=\"btn\" href=\"{E(http.Request.PathBase + AdminUrl)}?order={E(Uri.EscapeDataString(order.Number))}\">{E(_t["cardtocard.admin.view"])}</a></p>";
        }

        public static string BadgeOf(TransferState state) => state switch
        {
            TransferState.Approved => "badge-success",
            TransferState.Rejected => "badge-danger",
            _ => "badge-warning"
        };
    }
}
