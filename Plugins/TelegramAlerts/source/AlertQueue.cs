using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace TelegramAlerts
{
    public class TelegramSettings
    {
        [Display(Name = "telegramalerts.settings.token", Description = "telegramalerts.settings.tokenHelp")]
        [DataType(DataType.Password)]
        [StringLength(200)]
        public string BotToken { get; set; } = string.Empty;

        [Display(Name = "telegramalerts.settings.chats", Description = "telegramalerts.settings.chatsHelp")]
        [StringLength(500)]
        public string ChatIds { get; set; } = string.Empty;

        [Display(Name = "telegramalerts.kind.order")]
        public bool Orders { get; set; } = true;

        [Display(Name = "telegramalerts.kind.payment")]
        public bool Payments { get; set; } = true;

        [Display(Name = "telegramalerts.kind.shop", Description = "telegramalerts.settings.shopHelp")]
        public bool Shop { get; set; } = true;

        [Display(Name = "telegramalerts.kind.message")]
        public bool Messages { get; set; } = true;

        [Display(Name = "telegramalerts.kind.booking")]
        public bool Bookings { get; set; } = true;

        [Display(Name = "telegramalerts.kind.comment")]
        public bool Comments { get; set; } = true;

        [Display(Name = "telegramalerts.kind.ticket")]
        public bool Tickets { get; set; } = true;

        [Display(Name = "telegramalerts.kind.forum")]
        public bool Forum { get; set; } = true;

        [Display(Name = "telegramalerts.kind.form")]
        public bool Forms { get; set; } = true;

        [Display(Name = "telegramalerts.settings.language", Description = "telegramalerts.settings.languageHelp")]
        [StringLength(10)]
        public string Language { get; set; } = string.Empty;

        [Display(Name = "telegramalerts.settings.api", Description = "telegramalerts.settings.apiHelp")]
        [StringLength(300)]
        public string ApiAddress { get; set; } = string.Empty;

        public IReadOnlyList<string> Chats()
            => ChatIds.Split(new[] { ',', ' ', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(10).ToList();
    }

    public sealed class SiteAlert
    {
        public string Kind { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string[] Lines { get; set; } = Array.Empty<string>();
        public string Url { get; set; } = string.Empty;

        public static SiteAlert From(object? payload)
        {
            if (payload == null)
                return new SiteAlert();
            var json = payload is JsonElement element ? element.GetRawText() : JsonSerializer.Serialize(payload);
            return JsonSerializer.Deserialize<SiteAlert>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new SiteAlert();
        }
    }

    public enum MessageState
    {
        Waiting,
        Sent,
        Failed
    }

    public class TelegramMessage : FeatherData
    {
        [StringLength(100)] public string ChatId { get; set; } = string.Empty;
        [StringLength(40)] public string Kind { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public MessageState State { get; set; } = MessageState.Waiting;
        public int Attempts { get; set; }
        public DateTime NextTryAt { get; set; } = DateTime.UtcNow;
        [StringLength(500)] public string Error { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed class AlertQueue
    {
        public const int MaxText = 3500;
        public static readonly string[] Kinds = { "order", "payment", "shop", "message", "booking", "bookingCancelled", "comment", "ticket", "ticketReply", "forum", "form" };
        private static readonly string[] OwnTitles = { "forum", "form" };
        public static readonly TimeSpan[] Delays = { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6) };

        private readonly IPluginDatabase _db;
        private readonly ITranslator _t;
        private readonly Func<TelegramSettings> _settings;
        private readonly TelegramClient _client;
        private readonly Func<DateTime> _clock;
        private readonly Action<string> _warn;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public AlertQueue(IPluginDatabase db, ITranslator translations, Func<TelegramSettings> settings, TelegramClient client, Func<DateTime> clock, Action<string> warn)
        {
            _db = db;
            _t = translations;
            _settings = settings;
            _client = client;
            _clock = clock;
            _warn = warn;
        }

        public static bool Wants(TelegramSettings settings, string kind) => kind switch
        {
            "order" => settings.Orders,
            "payment" => settings.Payments,
            "message" => settings.Messages,
            "booking" or "bookingCancelled" => settings.Bookings,
            "comment" => settings.Comments,
            "ticket" or "ticketReply" => settings.Tickets,
            "forum" => settings.Forum,
            "form" => settings.Forms,
            _ => settings.Shop
        };

        private static string Cut(string text, int max)
        {
            if (text.Length <= max)
                return text;
            var end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
            return text[..end] + "…";
        }

        private static string E(string text) => WebUtility.HtmlEncode(text).Replace("&#39;", "'", StringComparison.Ordinal);

        public static string Compose(string title, SiteAlert alert, string open)
        {
            var html = new StringBuilder($"<b>{E(Cut(title, 200))}</b>");
            var left = 2400;
            foreach (var line in alert.Lines.Select(line => (line ?? string.Empty).Trim()).Where(line => line.Length > 0))
            {
                if (left <= 0)
                    break;
                var text = Cut(line, Math.Min(left, 1500));
                left -= text.Length;
                html.Append('\n').Append(E(text));
            }

            if (Uri.TryCreate(alert.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                html.Append($"\n\n<a href=\"{WebUtility.HtmlEncode(alert.Url)}\">{E(open)}</a>");
            return html.ToString();
        }

        private string Text(SiteAlert alert)
        {
            var before = CultureInfo.CurrentUICulture;
            try
            {
                var language = _settings().Language.Trim();
                if (language.Length > 0)
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var title = Kinds.Contains(alert.Kind) && !(OwnTitles.Contains(alert.Kind) && alert.Title.Length > 0) ? _t["telegramalerts.kind." + alert.Kind] : alert.Title;
                return Compose(title, alert, _t["telegramalerts.message.open"]);
            }
            catch (CultureNotFoundException)
            {
                return Compose(alert.Title, alert, _t["telegramalerts.message.open"]);
            }
            finally
            {
                CultureInfo.CurrentUICulture = before;
            }
        }

        public async Task<int> AddAsync(SiteAlert alert)
        {
            var settings = _settings();
            if (settings.BotToken.Trim().Length == 0 || !Wants(settings, alert.Kind) || (alert.Title.Trim().Length == 0 && alert.Lines.Length == 0))
                return 0;
            var text = Text(alert);
            var chats = settings.Chats();
            foreach (var chat in chats)
                await _db.SaveAsync(new TelegramMessage { ChatId = chat, Kind = alert.Kind.Length > 40 ? alert.Kind[..40] : alert.Kind, Text = text, NextTryAt = _clock(), CreatedAt = _clock() });
            return chats.Count;
        }

        public async Task SendAsync(CancellationToken cancellationToken)
        {
            if (!await _gate.WaitAsync(0, CancellationToken.None))
                return;
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var now = _clock();
                    var due = (await _db.WhereAsync<TelegramMessage>(message => message.State == MessageState.Waiting && message.NextTryAt <= now)).OrderBy(message => message.Id).Take(20).ToList();
                    if (due.Count == 0)
                        return;
                    foreach (var message in due)
                    {
                        if (cancellationToken.IsCancellationRequested)
                            return;
                        await TryAsync(message, cancellationToken);
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _warn($"Telegram Alerts: sending stopped and will be tried again: {ex.Message}");
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task TryAsync(TelegramMessage message, CancellationToken cancellationToken)
        {
            var result = await _client.SendAsync(_settings(), message.ChatId, message.Text, cancellationToken);
            if (cancellationToken.IsCancellationRequested && !result.Ok)
                return;

            message.Attempts++;
            if (result.Ok)
            {
                message.State = MessageState.Sent;
                message.Error = string.Empty;
            }
            else
            {
                message.Error = result.Error.Length > 500 ? result.Error[..500] : result.Error;
                if (result.Final || message.Attempts > Delays.Length)
                {
                    message.State = MessageState.Failed;
                    _warn($"Telegram Alerts: a message was not sent: {message.Error}");
                }
                else
                {
                    var wait = Delays[message.Attempts - 1];
                    message.NextTryAt = _clock() + (result.RetryAfter > wait.TotalSeconds ? TimeSpan.FromSeconds(Math.Min(result.RetryAfter, 86400)) : wait);
                }
            }

            await _db.SaveAsync(message);
        }

        public async Task RetryAsync()
        {
            foreach (var message in await _db.WhereAsync<TelegramMessage>(message => message.State == MessageState.Failed))
            {
                message.State = MessageState.Waiting;
                message.Attempts = 0;
                message.NextTryAt = _clock();
                await _db.SaveAsync(message);
            }
        }

        public async Task CleanAsync()
        {
            var cutoff = _clock().AddDays(-14);
            foreach (var message in await _db.WhereAsync<TelegramMessage>(message => message.CreatedAt < cutoff))
                await _db.DeleteAsync<TelegramMessage>(message.Id);
        }
    }
}
