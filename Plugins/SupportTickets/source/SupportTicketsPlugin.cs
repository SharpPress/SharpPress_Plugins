using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace SupportTickets
{
    public class SupportTicketsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><circle cx=\"12\" cy=\"12\" r=\"3.500\"/><path d=\"M5.700 5.700l3.800 3.800M14.500 14.500l3.800 3.800M18.300 5.700l-3.800 3.800M9.500 14.500l-3.800 3.800\"/></svg>";

        public const string DeskUrl = "/admin/support";

        public static IPluginContext? Context { get; private set; }
        public static TicketService? Tickets { get; private set; }

        private string _site = string.Empty;

        public string Name => "Support Tickets";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(SupportTicketsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "supporttickets.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<SupportTicket>();
                await context.Database.CreateTableAsync<SupportMessage>();
                await context.Database.CreateIndexAsync<SupportTicket>(nameof(SupportTicket.Username));
                await context.Database.CreateIndexAsync<SupportTicket>(nameof(SupportTicket.State));
                await context.Database.CreateIndexAsync<SupportMessage>(nameof(SupportMessage.TicketId));
            });
            context.Settings.Expose<SupportSettings>("supporttickets.settings.title");

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var tickets = new TicketService(context.Database, () => context.Settings.Get<SupportSettings>(),
                async username => await context.Plugins.CallAsync<List<OrderInfo>>("digishop.orders", new { username }) ?? new List<OrderInfo>(),
                notice => NotifyAsync(context, accessor.HttpContext, notice), () => DateTime.UtcNow);
            Tickets = tickets;
            new SupportPages(context, tickets).Map();

            context.Plugins.Handle("digishop.accountTabs", _ => Task.FromResult<object?>(new { key = "support", label = context.Translations["supporttickets.title"], url = SupportPages.Url }));
            context.Events.On<UserDeletedEvent>(deleted => tickets.ForgetAsync(deleted.User.Username));
            context.Scheduler.DailyAt("support-close", new TimeOnly(3, 50), _ => tickets.CloseOldAsync());
            context.RegisterAdminMenuItem("supporttickets.title", Icon, DeskUrl, 22);
            context.RegisterDashboardWidget("supporttickets.title", () => DashboardAsync(context), 21);
        }

        private static async Task<string> DashboardAsync(IPluginContext context)
        {
            var open = (await context.Database.WhereAsync<SupportTicket>(ticket => ticket.State == TicketState.Open)).Count;
            return $"<p><a href=\"{DeskUrl}\">{System.Net.WebUtility.HtmlEncode(context.Translations.Get("supporttickets.dashboard", new { count = open }))}</a></p>";
        }

        private async Task NotifyAsync(IPluginContext context, HttpContext? http, Notice notice)
        {
            if (http != null)
                _site = context.Pages.SiteUrl(http).TrimEnd('/');
            var t = context.Translations;
            var ticket = notice.Ticket;
            var args = new { id = ticket.Id, subject = ticket.Subject, author = notice.Author };
            if (notice.Kind == "answer")
            {
                await MailAsync(context, ticket.Email, t.Get("supporttickets.mail.answer.subject", args), TicketService.MailBody(t, t.Get("supporttickets.mail.answer.body", args), notice.Body, $"{_site}{SupportPages.Url}/{ticket.Id}"));
                return;
            }

            var link = $"{_site}{DeskUrl}?id={ticket.Id}";
            await MailAsync(context, context.Settings.Get<SupportSettings>().NotifyEmail, t.Get($"supporttickets.mail.{notice.Kind}.subject", args), TicketService.MailBody(t, t.Get($"supporttickets.mail.{notice.Kind}.body", args), notice.Body, link));
            try
            {
                await context.Plugins.BroadcastAsync("site.alert", new { kind = notice.Kind, title = t["supporttickets.title"], lines = new[] { $"#{ticket.Id} {ticket.Subject}", notice.Author, ticket.OrderNumber, notice.Body }.Where(line => line.Length > 0).ToArray(), url = link });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                context.Logger.LogWarning($"Support Tickets: an alert was not passed on: {ex.Message}");
            }
        }

        private static async Task MailAsync(IPluginContext context, string to, string subject, string body)
        {
            if (string.IsNullOrWhiteSpace(to) || context.ServiceProvider.GetService<IEmailService>() is not { } email)
                return;
            try
            {
                await email.SendAsync(to.Trim(), subject, body, true).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                context.Logger.LogWarning($"Support Tickets: an email was not sent: {ex.Message}");
            }
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Tickets = null;
            return Task.CompletedTask;
        }
    }
}
