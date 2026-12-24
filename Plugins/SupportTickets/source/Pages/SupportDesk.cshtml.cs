using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace SupportTickets.Pages
{
    public class SupportDeskModel : PageModel
    {
        public const int MaxRows = 200;
        public static readonly string[] Shows = { "open", "answered", "closed", "all" };

        private readonly IUserService _users;

        public SupportDeskModel(IUserService users) => _users = users;

        public ITranslator T => SupportTicketsPlugin.Context!.Translations;
        public TicketService Tickets => SupportTicketsPlugin.Tickets!;
        public bool IsAdmin { get; private set; }
        public string Show { get; private set; } = "open";
        public string Search { get; private set; } = string.Empty;
        public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();
        public IReadOnlyList<SupportTicket> Rows { get; private set; } = Array.Empty<SupportTicket>();
        public SupportTicket? Ticket { get; private set; }
        public IReadOnlyList<SupportMessage> Messages { get; private set; } = Array.Empty<SupportMessage>();
        public OrderInfo? Order { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> StaffAsync()
        {
            if (SupportTicketsPlugin.Tickets == null)
                return null;
            var user = await _users.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Support))
                return null;
            IsAdmin = user.HasRole(UserRole.Admin);
            return user;
        }

        public static string BadgeOf(TicketState state) => state switch
        {
            TicketState.Open => "badge-warning",
            TicketState.Answered => "badge-success",
            _ => ""
        };

        public async Task<IActionResult> OnGetAsync(int id, string? show, string? q)
        {
            if (await StaffAsync() == null)
                return RedirectToPage("/Login");

            if (id > 0 && await Tickets.FindAsync(id) is { } found)
            {
                Ticket = found;
                Messages = await Tickets.MessagesAsync(id, true);
                if (found.OrderNumber.Length > 0)
                    Order = (await Tickets.OrdersAsync(found.Username)).FirstOrDefault(order => order.Number == found.OrderNumber);
                return Page();
            }

            Show = Shows.Contains(show) ? show! : "open";
            Search = (q ?? string.Empty).Trim();
            var all = await SupportTicketsPlugin.Context!.Database.GetAllAsync<SupportTicket>();
            Counts = Shows.ToDictionary(key => key, key => all.Count(ticket => Matches(ticket, key)));
            Rows = all.Where(ticket => Matches(ticket, Show))
                .Where(ticket => Search.Length == 0 || ticket.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == Search.TrimStart('#')
                    || ticket.Subject.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || ticket.Username.Contains(Search, StringComparison.OrdinalIgnoreCase) || ticket.OrderNumber.Contains(Search, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(ticket => ticket.UpdatedAt).Take(MaxRows).ToList();
            if (Show == "open")
                Rows = Rows.Reverse().ToList();
            return Page();
        }

        private static bool Matches(SupportTicket ticket, string show) => show == "all" || ticket.State.ToString().Equals(show, StringComparison.OrdinalIgnoreCase);

        public async Task<IActionResult> OnPostAnswerAsync(int id, string? body, string? action)
        {
            if (await StaffAsync() is not { } staff)
                return RedirectToPage("/Login");
            var problem = await Tickets.AnswerAsync(id, staff, (body ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal), action == "note", action == "close");
            if (problem != null)
                FlashError = T["supporttickets.problem." + problem];
            else
                Flash = T[action == "note" ? "supporttickets.desk.noted" : "supporttickets.desk.answered"];
            return RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostStateAsync(int id, TicketState state)
        {
            if (await StaffAsync() == null)
                return RedirectToPage("/Login");
            if (Enum.IsDefined(state) && await Tickets.SetStateAsync(id, state))
                Flash = T["supporttickets.desk.saved"];
            return RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (await StaffAsync() == null || !IsAdmin)
                return RedirectToPage("/Login");
            await Tickets.DeleteAsync(id);
            Flash = T["supporttickets.desk.deleted"];
            return RedirectToPage(new { id = (int?)null });
        }
    }
}
