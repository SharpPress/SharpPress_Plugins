using DigiShop.Tests;
using SharpPress.Models;
using Xunit;

namespace SupportTickets.Tests
{
    public class TicketServiceTests
    {
        private static readonly User Sara = new() { Username = "sara", Email = "sara@example.test" };
        private static readonly User Ali = new() { Username = "ali", Email = "ali@example.test" };
        private static readonly User Staff = new() { Username = "sam", Roles = UserRole.Support };

        private readonly SupportSettings _settings = new();
        private readonly List<Notice> _notices = new();
        private readonly TicketService _tickets;
        private DateTime _now = DateTime.UtcNow;

        public TicketServiceTests()
            => _tickets = new TicketService(new MemoryDatabase(), () => _settings,
                name => Task.FromResult<IReadOnlyList<OrderInfo>>(name == "sara" ? new[] { new OrderInfo { Number = "N1" } } : Array.Empty<OrderInfo>()),
                notice => { _notices.Add(notice); return Task.CompletedTask; }, () => _now);

        private async Task<int> Open() => (await _tickets.OpenAsync(Sara, "Help", "Please", "")).Ticket!.Id;

        [Fact]
        public async Task ATicketMovesBetweenCustomerAndTeam()
        {
            var (ticket, problem) = await _tickets.OpenAsync(Sara, "  Help \n me ", " Please ", "N1");
            Assert.Null(problem);
            Assert.Equal(("Help me", "N1", TicketState.Open), (ticket!.Subject, ticket.OrderNumber, ticket.State));

            Assert.Null(await _tickets.AnswerAsync(ticket.Id, Staff, "Done", false, false));
            Assert.Equal(TicketState.Answered, (await _tickets.FindAsync(ticket.Id))!.State);
            Assert.Null(await _tickets.ReplyAsync(ticket.Id, Sara, "Thanks"));
            Assert.Equal(TicketState.Open, (await _tickets.FindAsync(ticket.Id))!.State);
            await _tickets.AnswerAsync(ticket.Id, Staff, "Bye", false, true);
            Assert.Equal(TicketState.Closed, (await _tickets.FindAsync(ticket.Id))!.State);
            Assert.Equal(new[] { "ticket", "answer", "ticketReply", "answer" }, _notices.Select(notice => notice.Kind));
        }

        [Fact]
        public async Task InternalNotesStayInternal()
        {
            var id = await Open();
            await _tickets.AnswerAsync(id, Staff, "He is rude", true, true);
            Assert.Single(await _tickets.MessagesAsync(id, false));
            Assert.Equal(2, (await _tickets.MessagesAsync(id, true)).Count);
            Assert.Equal(TicketState.Open, (await _tickets.FindAsync(id))!.State);
            Assert.Single(_notices);
        }

        [Fact]
        public async Task OtherPeoplesTicketsAreOutOfReach()
        {
            var id = await Open();
            Assert.Null(await _tickets.FindAsync(id, "ali"));
            Assert.Equal("missing", await _tickets.ReplyAsync(id, Ali, "Hi"));
            Assert.False(await _tickets.SetStateAsync(id, TicketState.Closed, "ali"));
            Assert.Equal("order", (await _tickets.OpenAsync(Ali, "Mine", "x", "N1")).Problem);
        }

        [Fact]
        public async Task BadInputIsRefused()
        {
            Assert.Equal("subject", (await _tickets.OpenAsync(Sara, " ", "x", "")).Problem);
            Assert.Equal("subject", (await _tickets.OpenAsync(Sara, new string('x', 161), "x", "")).Problem);
            Assert.Equal("empty", (await _tickets.OpenAsync(Sara, "x", " \n ", "")).Problem);
            Assert.Equal("long", (await _tickets.OpenAsync(Sara, "x", new string('x', 8001), "")).Problem);
            Assert.Empty(_notices);
        }

        [Fact]
        public async Task OneAccountCannotFloodTheTeam()
        {
            _settings.NewPerHour = 2;
            var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => _tickets.OpenAsync(Sara, "x", "x", ""))));
            Assert.Equal(2, results.Count(result => result.Ticket != null));
            _now = _now.AddMinutes(61);
            Assert.Null((await _tickets.OpenAsync(Sara, "x", "x", "")).Problem);
        }

        [Fact]
        public async Task OnlyOldAnsweredTicketsClose()
        {
            var waiting = await Open();
            var answered = await Open();
            await _tickets.AnswerAsync(answered, Staff, "x", false, false);
            _now = _now.AddDays(8);
            await _tickets.CloseOldAsync();
            Assert.Equal(TicketState.Answered, (await _tickets.FindAsync(answered))!.State);
            _settings.CloseAfterDays = 7;
            await _tickets.CloseOldAsync();
            Assert.Equal(TicketState.Closed, (await _tickets.FindAsync(answered))!.State);
            Assert.Equal(TicketState.Open, (await _tickets.FindAsync(waiting))!.State);
        }

        [Fact]
        public async Task ADeletedUserLeavesNothingBehind()
        {
            var id = await Open();
            await _tickets.ForgetAsync("sara");
            Assert.Null(await _tickets.FindAsync(id));
            Assert.Empty(await _tickets.MessagesAsync(id, true));
        }

        [Fact]
        public void EmailsAreEscaped() => Assert.DoesNotContain("<b>", TicketService.MailBody(new KeyText(), "<b>", "<b>", "https://x.test/?a=\"<b>"));
    }
}
