using System.ComponentModel.DataAnnotations;
using System.Net;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

namespace SupportTickets
{
    public class SupportSettings
    {
        [Display(Name = "supporttickets.settings.email", Description = "supporttickets.settings.emailHelp")]
        [StringLength(200)]
        public string NotifyEmail { get; set; } = string.Empty;

        [Display(Name = "supporttickets.settings.intro", Description = "supporttickets.settings.introHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(1000)]
        public string Intro { get; set; } = string.Empty;

        [Display(Name = "supporttickets.settings.close", Description = "supporttickets.settings.closeHelp")]
        [Range(0, 365)]
        public int CloseAfterDays { get; set; }

        [Display(Name = "supporttickets.settings.perHour", Description = "supporttickets.settings.perHourHelp")]
        [Range(1, 100)]
        public int NewPerHour { get; set; } = 5;
    }

    public enum TicketState
    {
        Open,
        Answered,
        Closed
    }

    public class SupportTicket : FeatherData
    {
        [StringLength(96)] public string Username { get; set; } = string.Empty;
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        [StringLength(160)] public string Subject { get; set; } = string.Empty;
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public TicketState State { get; set; } = TicketState.Open;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public class SupportMessage : FeatherData
    {
        public int TicketId { get; set; }
        [StringLength(96)] public string Author { get; set; } = string.Empty;
        public bool FromStaff { get; set; }
        public bool Internal { get; set; }
        public string Body { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public sealed class OrderInfo
    {
        public string Number { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime Placed { get; set; }
        public string Url { get; set; } = string.Empty;
        public string AdminUrl { get; set; } = string.Empty;
    }

    public sealed record Notice(string Kind, SupportTicket Ticket, string Author, string Body);

    public sealed class TicketService
    {
        public const int MaxSubject = 160;
        public const int MaxBody = 8000;
        public const int RepliesPerHour = 30;

        private readonly IPluginDatabase _db;
        private readonly Func<SupportSettings> _settings;
        private readonly Func<string, Task<IReadOnlyList<OrderInfo>>> _orders;
        private readonly Func<Notice, Task> _notify;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public TicketService(IPluginDatabase db, Func<SupportSettings> settings, Func<string, Task<IReadOnlyList<OrderInfo>>> orders, Func<Notice, Task> notify, Func<DateTime> clock)
        {
            _db = db;
            _settings = settings;
            _orders = orders;
            _notify = notify;
            _clock = clock;
        }

        public Task<IReadOnlyList<OrderInfo>> OrdersAsync(string username) => _orders(username);

        public async Task<IReadOnlyList<SupportTicket>> OfUserAsync(string username)
            => (await _db.WhereAsync<SupportTicket>(ticket => ticket.Username == username)).OrderByDescending(ticket => ticket.UpdatedAt).ToList();

        public async Task<SupportTicket?> FindAsync(int id, string? username = null)
            => await _db.GetAsync<SupportTicket>(id) is { } ticket && (username == null || ticket.Username.Equals(username, StringComparison.OrdinalIgnoreCase)) ? ticket : null;

        public async Task<IReadOnlyList<SupportMessage>> MessagesAsync(int ticketId, bool staff)
            => (await _db.WhereAsync<SupportMessage>(message => message.TicketId == ticketId)).Where(message => staff || !message.Internal).OrderBy(message => message.Id).ToList();

        public static string? Problem(string subject, string body)
            => subject.Length == 0 || subject.Length > MaxSubject ? "subject" : BodyProblem(body);

        public static string? BodyProblem(string body) => body.Length == 0 ? "empty" : body.Length > MaxBody ? "long" : null;

        public async Task<(SupportTicket? Ticket, string? Problem)> OpenAsync(User user, string subject, string body, string orderNumber)
        {
            subject = string.Join(' ', subject.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            body = body.Trim();
            orderNumber = orderNumber.Trim();
            if (Problem(subject, body) is { } problem)
                return (null, problem);
            if (orderNumber.Length > 0 && (await _orders(user.Username)).All(order => order.Number != orderNumber))
                return (null, "order");

            SupportTicket ticket;
            await _gate.WaitAsync();
            try
            {
                var since = _clock().AddHours(-1);
                if ((await OfUserAsync(user.Username)).Count(ticket => ticket.CreatedAt > since) >= Math.Max(1, _settings().NewPerHour))
                    return (null, "tooMany");
                ticket = new SupportTicket { Username = user.Username, Email = user.Email, Subject = subject, OrderNumber = orderNumber, CreatedAt = _clock(), UpdatedAt = _clock() };
                await _db.SaveAsync(ticket);
                await _db.SaveAsync(new SupportMessage { TicketId = ticket.Id, Author = user.Username, Body = body, CreatedAt = _clock() });
            }
            finally
            {
                _gate.Release();
            }

            await _notify(new Notice("ticket", ticket, user.Username, body));
            return (ticket, null);
        }

        public async Task<string?> ReplyAsync(int id, User user, string body)
        {
            body = body.Trim();
            if (BodyProblem(body) is { } problem)
                return problem;
            SupportTicket ticket;
            await _gate.WaitAsync();
            try
            {
                if (await FindAsync(id, user.Username) is not { } found)
                    return "missing";
                var since = _clock().AddHours(-1);
                if ((await MessagesAsync(id, true)).Count(message => !message.FromStaff && message.CreatedAt > since) >= RepliesPerHour)
                    return "tooMany";
                ticket = found;
                ticket.State = TicketState.Open;
                ticket.Email = user.Email;
                ticket.UpdatedAt = _clock();
                await _db.SaveAsync(new SupportMessage { TicketId = id, Author = user.Username, Body = body, CreatedAt = _clock() });
                await _db.SaveAsync(ticket);
            }
            finally
            {
                _gate.Release();
            }

            await _notify(new Notice("ticketReply", ticket, user.Username, body));
            return null;
        }

        public async Task<string?> AnswerAsync(int id, User staff, string body, bool isInternal, bool close)
        {
            body = body.Trim();
            if (BodyProblem(body) is { } problem)
                return problem;
            SupportTicket ticket;
            await _gate.WaitAsync();
            try
            {
                if (await FindAsync(id) is not { } found)
                    return "missing";
                ticket = found;
                await _db.SaveAsync(new SupportMessage { TicketId = id, Author = staff.Username, FromStaff = true, Internal = isInternal, Body = body, CreatedAt = _clock() });
                if (!isInternal)
                {
                    ticket.State = close ? TicketState.Closed : TicketState.Answered;
                    ticket.UpdatedAt = _clock();
                    await _db.SaveAsync(ticket);
                }
            }
            finally
            {
                _gate.Release();
            }

            if (!isInternal)
                await _notify(new Notice("answer", ticket, staff.Username, body));
            return null;
        }

        public async Task<bool> SetStateAsync(int id, TicketState state, string? username = null)
        {
            await _gate.WaitAsync();
            try
            {
                if (await FindAsync(id, username) is not { } ticket)
                    return false;
                if (ticket.State == state)
                    return true;
                ticket.State = state;
                ticket.UpdatedAt = _clock();
                await _db.SaveAsync(ticket);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task CloseOldAsync()
        {
            var days = _settings().CloseAfterDays;
            if (days <= 0)
                return;
            var cutoff = _clock().AddDays(-days);
            foreach (var ticket in (await _db.WhereAsync<SupportTicket>(ticket => ticket.UpdatedAt < cutoff)).Where(ticket => ticket.State == TicketState.Answered))
                await SetStateAsync(ticket.Id, TicketState.Closed);
        }

        public async Task DeleteAsync(int id)
        {
            foreach (var message in await _db.WhereAsync<SupportMessage>(message => message.TicketId == id))
                await _db.DeleteAsync<SupportMessage>(message.Id);
            await _db.DeleteAsync<SupportTicket>(id);
        }

        public async Task ForgetAsync(string username)
        {
            foreach (var ticket in await OfUserAsync(username))
                await DeleteAsync(ticket.Id);
        }

        public static string MailBody(ITranslator t, string text, string body, string link)
            => $"<div dir=\"{(t.IsRightToLeft ? "rtl" : "ltr")}\" style=\"font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;\"><p>{WebUtility.HtmlEncode(text)}</p><p dir=\"auto\" style=\"white-space:pre-line;padding:14px;border:1px solid #dddddd;border-radius:6px;\">{WebUtility.HtmlEncode(body)}</p><p><a href=\"{WebUtility.HtmlEncode(link)}\">{WebUtility.HtmlEncode(t["supporttickets.mail.open"])}</a></p></div>";
    }
}
