using System.Net;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace SupportTickets
{
    public sealed class SupportPages
    {
        public const string Url = "/support";

        private const string Style = """
            <style>
            .st-page{--st-accent:var(--accent,var(--site-accent,#2f5f98));--st-line:var(--border,color-mix(in srgb,currentColor 18%,transparent));box-sizing:border-box;width:min(100%,48rem);margin:0 auto;padding:24px 16px 48px;display:grid;gap:20px}
            .st-page h1,.st-page h2,.st-page p,.st-page ul,.st-page ol{margin:0}
            .st-page ul,.st-page ol{padding:0;list-style:none;display:grid;gap:12px}
            .st-head{display:flex;flex-wrap:wrap;gap:12px;align-items:center;justify-content:space-between}
            .st-card{display:grid;gap:8px;padding:16px;border:1px solid var(--st-line);border-radius:var(--radius,10px);background:var(--surface,transparent);min-width:0}
            .st-row{display:flex;flex-wrap:wrap;gap:8px 16px;align-items:center;justify-content:space-between}
            .st-muted{font-size:.9rem;opacity:.8}
            .st-state{padding:2px 12px;border:1px solid var(--st-line);border-radius:999px;font-size:.85rem;font-weight:600;white-space:nowrap}
            .st-state-answered{color:var(--st-accent);border-color:currentColor}
            .st-staff{border-inline-start:4px solid var(--st-accent)}
            .st-body{white-space:pre-wrap;overflow-wrap:anywhere}
            .st-form{display:grid;gap:16px}
            .st-field{display:grid;gap:6px}
            .st-field label{font-weight:600}
            .st-page :is(input[type=text],select,textarea){width:100%;box-sizing:border-box;padding:10px 12px;font:inherit;color:inherit;background:var(--surface,transparent);border:1px solid var(--st-line);border-radius:var(--radius-small,8px)}
            .st-page textarea{min-height:9rem;resize:vertical}
            .st-page a.st-button,.st-page button{display:inline-block;justify-self:start;min-height:44px;box-sizing:border-box;padding:10px 20px;color:var(--on-accent,#fff);background:var(--st-accent);border:1px solid var(--st-accent);border-radius:var(--radius-small,8px);font:inherit;font-weight:600;text-decoration:none;cursor:pointer}
            .st-page button.st-quiet{color:inherit;background:transparent;border-color:var(--st-line)}
            .st-notice{padding:12px 16px;border:1px solid var(--st-line);border-inline-start:4px solid var(--st-accent);border-radius:var(--radius-small,8px)}
            .st-error{border-inline-start-color:#c62f2f}
            </style>
            """;

        private static readonly string[] Problems = { "subject", "empty", "long", "order", "tooMany", "missing" };
        private static readonly string[] Notices = { "sent", "closed" };

        private readonly IPluginContext _context;
        private readonly TicketService _tickets;

        public SupportPages(IPluginContext context, TicketService tickets)
        {
            _context = context;
            _tickets = tickets;
        }

        private ITranslator T => _context.Translations;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public void Map()
        {
            _context.MapGet(Url, ListAsync);
            _context.MapGet(Url + "/new", (HttpContext http) => NewAsync(http, string.Empty, string.Empty, http.Request.Query["order"].ToString(), null));
            _context.MapPost(Url, OpenAsync);
            _context.MapGet(Url + "/{id:int}", TicketAsync);
            _context.MapPost(Url + "/{id:int}/reply", ReplyAsync);
            _context.MapPost(Url + "/{id:int}/close", CloseAsync);
        }

        private static async Task<User?> UserAsync(HttpContext http)
            => http.User.Identity?.IsAuthenticated == true ? await http.RequestServices.GetRequiredService<IUserService>().GetUserAsync(http.User) is { } user && user.Roles != UserRole.Banned ? user : null : null;

        private static string Token(HttpContext http)
        {
            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            return $"<input type=\"hidden\" name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\" />";
        }

        private Task WriteAsync(HttpContext http, string title, string body, int status = StatusCodes.Status200OK)
        {
            http.Response.Headers.CacheControl = "private, no-store";
            return _context.Pages.WritePageAsync(http, new PluginPage { Title = title, Body = Style + $"<div class=\"st-page\">{body}</div>", StatusCode = status, Robots = "noindex,nofollow", BodyClass = "support-page" });
        }

        private Task SignInAsync(HttpContext http)
        {
            var back = Uri.EscapeDataString(http.Request.PathBase + Url);
            return WriteAsync(http, T["supporttickets.title"], $"<h1>{E(T["supporttickets.title"])}</h1>{Intro()}<p>{E(T["supporttickets.public.signIn"])}</p><p><a class=\"st-button\" href=\"{E(http.Request.PathBase)}/login?returnUrl={back}\">{E(T["supporttickets.public.signInButton"])}</a></p>");
        }

        private string Intro()
        {
            var intro = _context.Settings.Get<SupportSettings>().Intro.Trim();
            return intro.Length > 0 ? $"<p dir=\"auto\" class=\"st-body\">{E(intro)}</p>" : string.Empty;
        }

        private string State(TicketState state) => $"<span class=\"st-state st-state-{state.ToString().ToLowerInvariant()}\">{E(T["supporttickets.state." + state])}</span>";

        private async Task ListAsync(HttpContext http)
        {
            if (await UserAsync(http) is not { } user)
            {
                await SignInAsync(http);
                return;
            }

            var root = E(http.Request.PathBase + Url);
            var html = new StringBuilder($"<div class=\"st-head\"><h1>{E(T["supporttickets.title"])}</h1><a class=\"st-button\" href=\"{root}/new\">{E(T["supporttickets.public.new"])}</a></div>{Intro()}");
            if (user.HasRole(UserRole.Support))
                html.Append($"<p class=\"st-notice\"><a href=\"{E(http.Request.PathBase + SupportTicketsPlugin.DeskUrl)}\" hx-boost=\"false\">{E(T["supporttickets.public.desk"])}</a></p>");
            var tickets = await _tickets.OfUserAsync(user.Username);
            if (tickets.Count == 0)
                html.Append($"<p>{E(T["supporttickets.public.none"])}</p>");
            else
            {
                html.Append("<ul>");
                foreach (var ticket in tickets.Take(200))
                    html.Append($"<li class=\"st-card\"><div class=\"st-row\"><a href=\"{root}/{ticket.Id}\"><bdi>#{ticket.Id}</bdi> <bdi>{E(ticket.Subject)}</bdi></a>{State(ticket.State)}</div><p class=\"st-muted\">{E(T.Get("supporttickets.public.updated", new { date = T.Date(ticket.UpdatedAt, "g") }))}</p></li>");
                html.Append("</ul>");
            }

            await WriteAsync(http, T["supporttickets.title"], html.ToString());
        }

        private async Task NewAsync(HttpContext http, string subject, string body, string order, string? problem)
        {
            if (await UserAsync(http) is not { } user)
            {
                await SignInAsync(http);
                return;
            }

            var orders = await _tickets.OrdersAsync(user.Username);
            var html = new StringBuilder($"<h1>{E(T["supporttickets.public.new"])}</h1>");
            if (problem != null)
                html.Append($"<p class=\"st-notice st-error\" role=\"alert\">{E(T["supporttickets.problem." + problem])}</p>");
            html.Append($"<form class=\"st-form\" method=\"post\" action=\"{E(http.Request.PathBase + Url)}\" hx-boost=\"false\">{Token(http)}");
            html.Append($"<div class=\"st-field\"><label for=\"st-subject\">{E(T["supporttickets.form.subject"])}</label><input id=\"st-subject\" name=\"subject\" type=\"text\" required maxlength=\"{TicketService.MaxSubject}\" dir=\"auto\" value=\"{E(subject)}\" /></div>");
            if (orders.Count > 0)
            {
                html.Append($"<div class=\"st-field\"><label for=\"st-order\">{E(T["supporttickets.form.order"])}</label><select id=\"st-order\" name=\"order\"><option value=\"\">{E(T["supporttickets.form.noOrder"])}</option>");
                foreach (var item in orders)
                    html.Append($"<option value=\"{E(item.Number)}\"{(item.Number == order ? " selected" : "")}>{E($"{item.Number} · {T.Date(item.Placed, "d")} · {item.Status}")}</option>");
                html.Append("</select></div>");
            }

            html.Append($"<div class=\"st-field\"><label for=\"st-body\">{E(T["supporttickets.form.body"])}</label><textarea id=\"st-body\" name=\"body\" required maxlength=\"{TicketService.MaxBody}\" dir=\"auto\">{E(body)}</textarea></div>");
            html.Append($"<button type=\"submit\">{E(T["supporttickets.form.send"])}</button></form>");
            await WriteAsync(http, T["supporttickets.public.new"], html.ToString(), problem == null ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity);
        }

        private async Task<(User User, IFormCollection Form)?> PostedAsync(HttpContext http)
        {
            try
            {
                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await WriteAsync(http, T["supporttickets.title"], $"<h1>{E(T["supporttickets.title"])}</h1><p class=\"st-notice st-error\" role=\"alert\">{E(T["supporttickets.problem.expired"])}</p>", StatusCodes.Status400BadRequest);
                return null;
            }

            if (await UserAsync(http) is not { } user)
            {
                await SignInAsync(http);
                return null;
            }

            return (user, await http.Request.ReadFormAsync(http.RequestAborted));
        }

        private async Task OpenAsync(HttpContext http)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            string Value(string key) => posted.Form[key].ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
            var (ticket, problem) = await _tickets.OpenAsync(posted.User, Value("subject"), Value("body"), Value("order"));
            if (ticket == null)
                await NewAsync(http, Value("subject"), Value("body"), Value("order"), problem);
            else
                http.Response.Redirect($"{http.Request.PathBase}{Url}/{ticket.Id}?done=sent");
        }

        private Task MissingAsync(HttpContext http)
            => WriteAsync(http, T["supporttickets.title"], $"<h1>{E(T["supporttickets.title"])}</h1><p>{E(T["supporttickets.problem.missing"])}</p><p><a href=\"{E(http.Request.PathBase + Url)}\">{E(T["supporttickets.public.back"])}</a></p>", StatusCodes.Status404NotFound);

        private async Task TicketAsync(HttpContext http, int id)
        {
            if (await UserAsync(http) is not { } user)
            {
                await SignInAsync(http);
                return;
            }

            if (await _tickets.FindAsync(id, user.Username) is not { } ticket)
            {
                await MissingAsync(http);
                return;
            }

            var root = E(http.Request.PathBase + Url);
            var html = new StringBuilder($"<p><a href=\"{root}\">{E(T["supporttickets.public.back"])}</a></p><div class=\"st-head\"><h1><bdi>#{ticket.Id}</bdi> <bdi>{E(ticket.Subject)}</bdi></h1>{State(ticket.State)}</div>");
            var done = http.Request.Query["done"].ToString();
            var problem = http.Request.Query["problem"].ToString();
            if (Notices.Contains(done))
                html.Append($"<p class=\"st-notice\" role=\"status\">{E(T["supporttickets.done." + done])}</p>");
            if (Problems.Contains(problem))
                html.Append($"<p class=\"st-notice st-error\" role=\"alert\">{E(T["supporttickets.problem." + problem])}</p>");
            if (ticket.OrderNumber.Length > 0)
            {
                var order = (await _tickets.OrdersAsync(user.Username)).FirstOrDefault(order => order.Number == ticket.OrderNumber);
                html.Append($"<p>{E(T["supporttickets.form.order"])}: {(order != null && order.Url.StartsWith('/') ? $"<a href=\"{E(http.Request.PathBase + order.Url)}\"><bdi>{E(order.Number)}</bdi></a>" : $"<bdi>{E(ticket.OrderNumber)}</bdi>")}</p>");
            }

            html.Append("<ol>");
            foreach (var message in await _tickets.MessagesAsync(id, false))
                html.Append($"<li class=\"st-card{(message.FromStaff ? " st-staff" : "")}\"><p class=\"st-muted\"><strong>{E(message.FromStaff ? T["supporttickets.public.staff"] : message.Author)}</strong> · {E(T.Date(message.CreatedAt, "g"))}</p><p class=\"st-body\" dir=\"auto\">{E(message.Body)}</p></li>");
            html.Append($"</ol><form class=\"st-form\" method=\"post\" action=\"{root}/{id}/reply\" hx-boost=\"false\">{Token(http)}<div class=\"st-field\"><label for=\"st-reply\">{E(T[ticket.State == TicketState.Closed ? "supporttickets.form.reopen" : "supporttickets.form.reply"])}</label><textarea id=\"st-reply\" name=\"body\" required maxlength=\"{TicketService.MaxBody}\" dir=\"auto\"></textarea></div><button type=\"submit\">{E(T["supporttickets.form.send"])}</button></form>");
            if (ticket.State != TicketState.Closed)
                html.Append($"<form method=\"post\" action=\"{root}/{id}/close\" hx-boost=\"false\">{Token(http)}<button type=\"submit\" class=\"st-quiet\">{E(T["supporttickets.form.close"])}</button></form>");
            await WriteAsync(http, ticket.Subject, html.ToString());
        }

        private async Task ReplyAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            var problem = await _tickets.ReplyAsync(id, posted.User, posted.Form["body"].ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
            if (problem == "missing")
                await MissingAsync(http);
            else
                http.Response.Redirect($"{http.Request.PathBase}{Url}/{id}?{(problem == null ? "done=sent" : "problem=" + problem)}");
        }

        private async Task CloseAsync(HttpContext http, int id)
        {
            if (await PostedAsync(http) is not { } posted)
                return;
            if (await _tickets.SetStateAsync(id, TicketState.Closed, posted.User.Username))
                http.Response.Redirect($"{http.Request.PathBase}{Url}/{id}?done=closed");
            else
                await MissingAsync(http);
        }
    }
}
