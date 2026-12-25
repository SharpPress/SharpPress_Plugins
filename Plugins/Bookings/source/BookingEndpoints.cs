using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Bookings
{
    public sealed class BookingEndpoints
    {
        public const string PageAddress = "/book";
        public const string CancelAddress = "/book/cancel";

        public const string Style = """
            <style>
            .bk-page { box-sizing: border-box; max-width: 40rem; margin: 0 auto; padding: 32px 16px; display: grid; gap: 20px; }
            .bk-page h1 { margin: 0; }
            .bk-page p { margin: 0; }
            .bk-form { display: grid; gap: 16px; }
            .bk-field { display: grid; gap: 6px; }
            .bk-field > span, .bk-legend { font-weight: 600; }
            .bk-field input, .bk-field select, .bk-field textarea {
                width: 100%; box-sizing: border-box; padding: 10px 12px; font: inherit; color: inherit;
                background: transparent; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); border-radius: 8px;
            }
            .bk-field textarea { min-height: 6rem; resize: vertical; }
            .bk-field :focus-visible, .bk-time input:focus-visible + span { outline: 2px solid var(--accent, #2f5f98); outline-offset: 1px; }
            .bk-times { display: flex; flex-wrap: wrap; gap: 8px; border: 0; padding: 0; margin: 0; }
            .bk-time { position: relative; }
            .bk-time input { position: absolute; opacity: 0; inset: 0; }
            .bk-time span { display: inline-block; min-width: 4.5rem; text-align: center; padding: 10px 12px; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); border-radius: 8px; cursor: pointer; }
            .bk-time input:checked + span { background: var(--accent, #2f5f98); border-color: var(--accent, #2f5f98); color: #fff; }
            .bk-service { padding: 12px 14px; border: 1px solid color-mix(in srgb, currentColor 18%, transparent); border-radius: 8px; }
            .bk-muted { opacity: .75; }
            .bk-submit { justify-self: start; padding: 10px 20px; font: inherit; font-weight: 600; cursor: pointer; color: #fff; background: var(--accent, #2f5f98); border: 0; border-radius: 8px; }
            .bk-error { padding: 10px 12px; border-radius: 8px; border: 1px solid #b42318; color: #b42318; }
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly Func<DateTime> _clock;

        public BookingEndpoints(IPluginContext context, Func<DateTime> clock)
        {
            _context = context;
            _clock = clock;
        }

        private ITranslator T => _context.Translations;

        private string LocalDate(DateTime siteTime, string format) => LocalDate(T, siteTime, format);

        public static string LocalDate(ITranslator text, DateTime siteTime, string format) => text.Date(SiteTime.FromSite(siteTime), format);

        public void Map()
        {
            _context.MapGet(PageAddress, ShowAsync);
            _context.MapPost(PageAddress, BookAsync);
            _context.MapGet(CancelAddress, ShowCancelAsync);
            _context.MapPost(CancelAddress, CancelAsync);
            _context.Pages.Share("bookings", async http => await SharedAsync(http));
        }

        private async Task<IReadOnlyDictionary<string, object?>> SharedAsync(HttpContext http)
        {
            var culture = T.Culture;
            var now = SiteTime.ToSite(_clock());
            var hours = await _context.Database.GetAllAsync<OpeningHour>();
            string Time(TimeOnly time) => LocalDate(now.Date + time.ToTimeSpan(), "t");
            return new Dictionary<string, object?>
            {
                ["url"] = http.Request.PathBase.Value + PageAddress,
                ["openNow"] = BookingRules.IsOpen(hours, now),
                ["hours"] = BookingRules.Week(hours, culture.DateTimeFormat.FirstDayOfWeek).Select(day => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["day"] = culture.DateTimeFormat.GetDayName(day.Day),
                    ["today"] = day.Day == now.DayOfWeek,
                    ["closed"] = day.Times.Count == 0,
                    ["times"] = day.Times.Select(time => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["opens"] = Time(time.Opens), ["closes"] = Time(time.Closes) }).ToList()
                }).ToList(),
                ["services"] = (await ServicesAsync()).Select(service => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["name"] = service.Name,
                    ["description"] = service.Description,
                    ["price"] = service.Price,
                    ["minutes"] = service.DurationMinutes,
                    ["url"] = http.Request.PathBase.Value + PageAddress + "?service=" + service.Id.ToString(CultureInfo.InvariantCulture)
                }).ToList()
            };
        }

        public static string Link(ITranslator t)
            => Style + $"<p><a class=\"bk-submit\" href=\"{PageAddress}\">{Encode(t["bookings.public.bookNow"])}</a></p>";

        private async Task<List<BookingService>> ServicesAsync()
            => (await _context.Database.WhereAsync<BookingService>(service => service.IsActive)).OrderBy(service => service.SortOrder).ThenBy(service => service.Name).ToList();

        public async Task<IReadOnlyList<TimeOnly>> FreeTimesAsync(BookingService service, DateOnly day)
        {
            var settings = _context.Settings.Get<BookingSettings>();
            var hours = await _context.Database.GetAllAsync<OpeningHour>();
            var from = SiteTime.FromSite(day.ToDateTime(TimeOnly.MinValue)).AddDays(-1);
            var to = from.AddDays(3);
            var taken = (await _context.Database.WhereAsync<Booking>(booking => booking.StartsAt >= from && booking.StartsAt < to))
                .Where(booking => booking.Status != BookingStatus.Cancelled)
                .Select(booking => new Period(SiteTime.ToSite(booking.StartsAt), SiteTime.ToSite(booking.EndsAt)));
            return BookingRules.Slots(day, hours, service.DurationMinutes, settings.StepMinutes, taken, SiteTime.ToSite(_clock()), settings.MinNoticeHours, settings.PerSlot);
        }

        private async Task ShowAsync(HttpContext http)
        {
            var services = await ServicesAsync();
            var settings = _context.Settings.Get<BookingSettings>();
            var title = T["bookings.public.title"];
            var body = new StringBuilder(Style).Append("<section class=\"bk-page\">").Append($"<h1>{Encode(title)}</h1>");
            if (services.Count == 0)
            {
                body.Append($"<p>{Encode(T["bookings.public.closed"])}</p></section>");
                await _context.Pages.WriteAsync(http, title, body.ToString());
                return;
            }

            var chosen = int.TryParse(http.Request.Query["service"], out var serviceId) ? services.FirstOrDefault(service => service.Id == serviceId) : null;
            var nowLocal = SiteTime.ToSite(_clock());
            var day = BookingRules.Day(http.Request.Query["date"]);
            var today = DateOnly.FromDateTime(nowLocal);
            var last = today.AddDays(Math.Clamp(settings.MaxDaysAhead, 1, 365));
            body.Append(ChooseForm(services, chosen, day, today, last));

            if (chosen != null && day is { } picked)
            {
                if (!BookingRules.InRange(picked, nowLocal, settings.MaxDaysAhead))
                    body.Append($"<p class=\"bk-error\" role=\"alert\">{Encode(T["bookings.error.dayRange"])}</p>");
                else
                    body.Append(TimesForm(http, chosen, picked, await FreeTimesAsync(chosen, picked), null, null));
            }

            body.Append("</section>");
            await _context.Pages.WriteAsync(http, title, body.ToString());
        }

        private string ChooseForm(IReadOnlyList<BookingService> services, BookingService? chosen, DateOnly? day, DateOnly today, DateOnly last)
        {
            var options = new StringBuilder();
            foreach (var service in services)
            {
                var detail = T.Number(service.DurationMinutes) + " " + T["bookings.public.minutes"] + (service.Price.Length > 0 ? " · " + service.Price : "");
                options.Append($"<option value=\"{service.Id}\"{(chosen?.Id == service.Id ? " selected" : "")}>{Encode(service.Name)} ({Encode(detail)})</option>");
            }

            var description = chosen != null && chosen.Description.Length > 0 ? $"<p class=\"bk-service bk-muted\" dir=\"auto\">{Encode(chosen.Description)}</p>" : "";
            return $"""
                <form class="bk-form" method="get" action="{PageAddress}">
                  <label class="bk-field"><span>{Encode(T["bookings.public.service"])}</span><select name="service" required>{options}</select></label>
                  {description}
                  <label class="bk-field"><span>{Encode(T["bookings.public.date"])}</span><input type="date" name="date" required min="{today:yyyy-MM-dd}" max="{last:yyyy-MM-dd}" value="{(day is { } value ? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")}" dir="ltr" /></label>
                  <button class="bk-submit" type="submit">{Encode(T["bookings.public.seeTimes"])}</button>
                </form>
                """;
        }

        private string TimesForm(HttpContext http, BookingService service, DateOnly day, IReadOnlyList<TimeOnly> times, IFormCollection? typed, string? error)
        {
            if (times.Count == 0)
                return $"<p>{Encode(T["bookings.public.noTimes"])}</p>";

            string Typed(string key) => typed == null ? "" : Encode(typed[key].ToString());
            var chosenTime = typed?["time"].ToString();
            var buttons = new StringBuilder();
            foreach (var time in times)
            {
                var value = time.ToString("HH:mm", CultureInfo.InvariantCulture);
                var label = LocalDate(day.ToDateTime(time), "t");
                buttons.Append($"<label class=\"bk-time\"><input type=\"radio\" name=\"time\" value=\"{value}\" required{(value == chosenTime ? " checked" : "")} /><span dir=\"ltr\">{Encode(label)}</span></label>");
            }

            var alert = error == null ? "" : $"<p class=\"bk-error\" role=\"alert\">{Encode(error)}</p>";
            return $"""
                <form class="bk-form" method="post" action="{PageAddress}">
                  {alert}
                  <input type="hidden" name="__RequestVerificationToken" value="{Encode(Token(http))}" />
                  <input type="hidden" name="service" value="{service.Id}" />
                  <input type="hidden" name="date" value="{day:yyyy-MM-dd}" />
                  <fieldset class="bk-times"><legend class="bk-legend">{Encode(T.Get("bookings.public.times", new { date = LocalDate(day.ToDateTime(TimeOnly.MinValue), "D") }))}</legend>{buttons}</fieldset>
                  <label class="bk-field"><span>{Encode(T["bookings.public.name"])}</span><input name="name" maxlength="{BookingRules.MaxNameLength}" required autocomplete="name" value="{Typed("name")}" /></label>
                  <label class="bk-field"><span>{Encode(T["bookings.public.email"])}</span><input name="email" type="email" dir="ltr" maxlength="{BookingRules.MaxEmailLength}" required autocomplete="email" value="{Typed("email")}" /></label>
                  <label class="bk-field"><span>{Encode(T["bookings.public.phone"])}</span><input name="phone" type="tel" dir="ltr" maxlength="{BookingRules.MaxPhoneLength}" autocomplete="tel" value="{Typed("phone")}" /></label>
                  <label class="bk-field"><span>{Encode(T["bookings.public.note"])}</span><textarea name="note" maxlength="{BookingRules.MaxNoteLength}" dir="auto">{Typed("note")}</textarea></label>
                  <button class="bk-submit" type="submit">{Encode(T["bookings.public.confirm"])}</button>
                </form>
                """;
        }

        private static string Token(HttpContext http)
            => http.RequestServices.GetService<IAntiforgery>()?.GetAndStoreTokens(http).RequestToken ?? "";

        private async Task<bool> ValidAsync(HttpContext http)
        {
            var antiforgery = http.RequestServices.GetService<IAntiforgery>();
            if (antiforgery == null)
                return true;
            try
            {
                await antiforgery.ValidateRequestAsync(http);
                return true;
            }
            catch (AntiforgeryValidationException)
            {
                return false;
            }
        }

        private async Task BookAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
            {
                await MessageAsync(http, T["bookings.result.errorTitle"], T["bookings.error.expired"], StatusCodes.Status400BadRequest);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            var services = await ServicesAsync();
            var service = int.TryParse(form["service"], out var serviceId) ? services.FirstOrDefault(item => item.Id == serviceId) : null;
            var day = BookingRules.Day(form["date"]);
            var time = BookingRules.Clock(form["time"]);
            var settings = _context.Settings.Get<BookingSettings>();
            if (service == null || day is not { } picked || !BookingRules.InRange(picked, SiteTime.ToSite(_clock()), settings.MaxDaysAhead))
            {
                await MessageAsync(http, T["bookings.result.errorTitle"], T["bookings.error.choice"], StatusCodes.Status400BadRequest);
                return;
            }

            var free = await FreeTimesAsync(service, picked);
            var name = BookingRules.OneLine(form["name"].ToString());
            var email = form["email"].ToString().Trim();
            var phone = BookingRules.OneLine(form["phone"].ToString());
            var note = form["note"].ToString().Trim();
            var problems = BookingRules.Validate(name, email, phone, note).ToList();
            if (time is not { } chosen || !free.Contains(chosen))
                problems.Insert(0, "bookings.error.timeTaken");
            if (problems.Count > 0)
            {
                var page = new StringBuilder(Style).Append("<section class=\"bk-page\">").Append($"<h1>{Encode(T["bookings.public.title"])}</h1>")
                    .Append(TimesForm(http, service, picked, free, form, T[problems[0]])).Append("</section>");
                await _context.Pages.WriteAsync(http, T["bookings.public.title"], page.ToString(), StatusCodes.Status400BadRequest);
                return;
            }

            var startLocal = picked.ToDateTime(time!.Value);
            var booking = new Booking
            {
                ServiceId = service.Id,
                ServiceName = service.Name,
                StartsAt = SiteTime.FromSite(startLocal),
                EndsAt = SiteTime.FromSite(startLocal.AddMinutes(service.DurationMinutes)),
                Name = name,
                Email = email,
                Phone = phone,
                Note = note,
                Status = settings.AutoConfirm ? BookingStatus.Confirmed : BookingStatus.Pending,
                Token = BookingRules.NewToken(),
                CreatedAt = _clock()
            };
            await _context.Database.SaveAsync(booking);

            var when = LocalDate(startLocal, "f");
            var cancel = $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}{CancelAddress}?token={booking.Token}";
            await SendAsync(http, booking.Email, T.Get("bookings.mail.customerSubject", new { service = service.Name }),
                T.Get(settings.AutoConfirm ? "bookings.mail.customerConfirmed" : "bookings.mail.customerPending", new { name, service = service.Name, when, cancel }));
            if (settings.NotifyEmail.Trim().Length > 0)
                await SendAsync(http, settings.NotifyEmail.Trim(), T.Get("bookings.mail.ownerSubject", new { name, when }),
                    T.Get("bookings.mail.ownerBody", new { name, email, phone, service = service.Name, when, note }));
            await AlertAsync(http, "booking", T.Get("bookings.mail.ownerSubject", new { name, when }), service.Name, when, name, phone, email, note);

            var text = T.Get(settings.AutoConfirm ? "bookings.result.confirmed" : "bookings.result.pending", new { service = service.Name, when });
            await MessageAsync(http, T["bookings.result.title"], text, StatusCodes.Status200OK, $"<p><a href=\"{CancelAddress}?token={booking.Token}\">{Encode(T["bookings.result.cancelLink"])}</a></p>");
        }

        private async Task<Booking?> FindAsync(string? token)
        {
            var value = (token ?? "").Trim();
            return value.Length == 32 ? await _context.Database.FindAsync<Booking>(booking => booking.Token == value) : null;
        }

        private async Task ShowCancelAsync(HttpContext http)
        {
            var booking = await FindAsync(http.Request.Query["token"]);
            if (booking == null)
            {
                await MessageAsync(http, T["bookings.result.errorTitle"], T["bookings.error.notFound"], StatusCodes.Status404NotFound);
                return;
            }

            var when = T.Date(booking.StartsAt, "f");
            var summary = T.Get("bookings.cancel.summary", new { service = booking.ServiceName, when });
            if (!BookingRules.CanCancel(booking, _clock()))
            {
                await MessageAsync(http, T["bookings.cancel.title"], summary + " " + T[booking.Status == BookingStatus.Cancelled ? "bookings.cancel.already" : "bookings.cancel.past"], StatusCodes.Status200OK);
                return;
            }

            var form = $"""
                <form class="bk-form" method="post" action="{CancelAddress}">
                  <input type="hidden" name="__RequestVerificationToken" value="{Encode(Token(http))}" />
                  <input type="hidden" name="token" value="{booking.Token}" />
                  <button class="bk-submit" type="submit">{Encode(T["bookings.cancel.button"])}</button>
                </form>
                """;
            await MessageAsync(http, T["bookings.cancel.title"], summary, StatusCodes.Status200OK, form);
        }

        private async Task CancelAsync(HttpContext http)
        {
            if (!await ValidAsync(http))
            {
                await MessageAsync(http, T["bookings.result.errorTitle"], T["bookings.error.expired"], StatusCodes.Status400BadRequest);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            var booking = await FindAsync(form["token"]);
            if (booking == null || !BookingRules.CanCancel(booking, _clock()))
            {
                await MessageAsync(http, T["bookings.result.errorTitle"], T["bookings.error.notFound"], StatusCodes.Status404NotFound);
                return;
            }

            booking.Status = BookingStatus.Cancelled;
            await _context.Database.SaveAsync(booking);
            var when = T.Date(booking.StartsAt, "f");
            var settings = _context.Settings.Get<BookingSettings>();
            if (settings.NotifyEmail.Trim().Length > 0)
                await SendAsync(http, settings.NotifyEmail.Trim(), T.Get("bookings.mail.cancelledSubject", new { name = booking.Name, when }), T.Get("bookings.mail.cancelledBody", new { name = booking.Name, service = booking.ServiceName, when }));
            await AlertAsync(http, "bookingCancelled", T.Get("bookings.mail.cancelledSubject", new { name = booking.Name, when }), booking.ServiceName, when, booking.Name);
            await MessageAsync(http, T["bookings.cancel.title"], T["bookings.cancel.done"], StatusCodes.Status200OK);
        }

        private async Task AlertAsync(HttpContext http, string kind, string title, params string[] lines)
        {
            try
            {
                await _context.Plugins.BroadcastAsync("site.alert", new
                {
                    kind,
                    title,
                    lines = lines.Where(line => line.Length > 0).ToArray(),
                    url = _context.Pages.SiteUrl(http).TrimEnd('/') + "/admin/bookings"
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogWarning($"Bookings: an alert was not passed on: {ex.Message}");
            }
        }

        private async Task SendAsync(HttpContext http, string to, string subject, string body)
        {
            var email = http.RequestServices.GetService<IEmailService>();
            if (email == null)
                return;
            try
            {
                await email.SendAsync(to, BookingRules.OneLine(subject), body).WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _context.Logger.LogWarning($"Bookings: an email was not sent: {ex.Message}");
            }
        }

        private async Task MessageAsync(HttpContext http, string title, string text, int status, string extra = "")
        {
            var body = Style + $"<section class=\"bk-page\"><h1>{Encode(title)}</h1><p>{Encode(text)}</p>{extra}<p><a href=\"/\">{Encode(T["bookings.result.home"])}</a></p></section>";
            await _context.Pages.WriteAsync(http, title, body, status);
        }

        private static string Encode(string value) => WebUtility.HtmlEncode(value);
    }
}
