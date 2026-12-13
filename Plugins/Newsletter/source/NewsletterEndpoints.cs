using System.Net;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Newsletter
{
    public sealed class NewsletterEndpoints
    {
        public const string SubscribeAddress = "/newsletter/subscribe";
        public const string ConfirmAddress = "/newsletter/confirm";
        public const string UnsubscribeAddress = "/newsletter/unsubscribe";
        public const string ExportAddress = "/admin/newsletter/export.csv";
        public const string HoneypotField = "website";

        private const string Style = """
            <style>
            .nl-form { display: grid; gap: 12px; max-width: 36rem; }
            .nl-form label { display: grid; gap: 6px; font-weight: 600; }
            .nl-form input {
                width: 100%; box-sizing: border-box; padding: 10px 12px; font: inherit; font-weight: 400; color: inherit;
                background: transparent; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); border-radius: 8px;
            }
            .nl-form input:focus { outline: 2px solid var(--accent, #2f5f98); outline-offset: 1px; }
            .nl-trap { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; border: 0; overflow: hidden; clip: rect(0 0 0 0); clip-path: inset(50%); white-space: nowrap; }
            .nl-submit {
                justify-self: start; padding: 10px 20px; font: inherit; font-weight: 600; cursor: pointer;
                color: #fff; background: var(--accent, #2f5f98); border: 0; border-radius: 8px;
            }
            .nl-page { box-sizing: border-box; max-width: 36rem; margin: 0 auto; padding: 32px 16px; }
            .nl-page h1 { margin: 0 0 12px; }
            .nl-page p { margin: 0 0 16px; }
            .nl-form input { transition: border-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .nl-form input:focus { border-color: var(--accent, #2f5f98); }
            .nl-submit { transition: transform 80ms cubic-bezier(0.2, 0, 0, 1), box-shadow 200ms cubic-bezier(0.2, 0, 0, 1), background-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .nl-submit:not(:disabled):active { transform: scale(0.97); }
            @media (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference) { .nl-submit:not(:disabled):hover { transform: translateY(-1px); box-shadow: 0 2px 6px rgb(0 0 0 / 0.12); } }
            @media (prefers-reduced-motion: no-preference) { .nl-page { animation: nl-in 240ms cubic-bezier(0, 0, 0.2, 1) backwards; } }
            @keyframes nl-in { from { opacity: 0; transform: translateY(6px); } }
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly SubscriptionService _service;

        public NewsletterEndpoints(IPluginContext context, SubscriptionService service)
        {
            _context = context;
            _service = service;
        }

        public void Map()
        {
            _context.MapPost(SubscribeAddress, SubscribeAsync);
            _context.MapGet(ConfirmAddress, ConfirmAsync);
            _context.MapGet(UnsubscribeAddress, UnsubscribeAsync);
            _context.MapRoute("GET", ExportAddress, ExportAsync, new PluginRouteOptions { RequiredRole = UserRole.Admin });
        }

        public static string Form(ITranslator t, HttpContext? http)
        {
            var token = string.Empty;
            if (http != null)
            {
                var antiforgery = http.RequestServices.GetService<IAntiforgery>();
                if (antiforgery != null)
                    token = antiforgery.GetAndStoreTokens(http).RequestToken ?? string.Empty;
            }

            return Style + $"""
                <form class="nl-form" method="post" action="{SubscribeAddress}">
                  <input type="hidden" name="__RequestVerificationToken" value="{WebUtility.HtmlEncode(token)}" />
                  <label><span>{t["newsletter.form.email"]}</span><input name="email" type="email" dir="ltr" maxlength="{SubscriptionService.MaxEmailLength}" required autocomplete="email" /></label>
                  <label class="nl-trap" aria-hidden="true">Website<input name="{HoneypotField}" tabindex="-1" autocomplete="off" /></label>
                  <button class="nl-submit" type="submit">{t["newsletter.form.subscribe"]}</button>
                </form>
                """;
        }

        private async Task SubscribeAsync(HttpContext http)
        {
            var t = NewsletterPlugin.Context!.Translations;
            var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await Page(http, false, t["newsletter.error.expired"], StatusCodes.Status400BadRequest);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            if (!string.IsNullOrWhiteSpace(form[HoneypotField]))
            {
                await Page(http, true, t["newsletter.result.checkEmail"], StatusCodes.Status200OK);
                return;
            }

            var settings = _context.Settings.Get<NewsletterSettings>();
            var result = await _service.RequestAsync(form["email"], settings.DoubleOptIn);
            if (result.Outcome == SubscribeOutcome.Invalid)
            {
                await Page(http, false, t["newsletter.error.email"], StatusCodes.Status400BadRequest);
                return;
            }

            if (result.Outcome == SubscribeOutcome.Subscribed)
            {
                await Page(http, true, t["newsletter.result.subscribed"], StatusCodes.Status200OK);
                return;
            }

            if (string.IsNullOrEmpty(result.Token))
            {
                await Page(http, true, t["newsletter.result.checkEmail"], StatusCodes.Status200OK);
                return;
            }

            var link = $"{_context.Pages.SiteUrl(http)}{ConfirmAddress}?token={Uri.EscapeDataString(result.Token)}";
            var body = t.Get("newsletter.mail.body", new { list = settings.ListName, link });
            var sent = await SendAsync(http, result.Email, t.Get("newsletter.mail.subject", new { list = settings.ListName }), body);
            if (!sent)
            {
                await Page(http, false, t["newsletter.error.mail"], StatusCodes.Status503ServiceUnavailable);
                return;
            }

            await Page(http, true, t["newsletter.result.checkEmail"], StatusCodes.Status200OK);
        }

        private async Task ConfirmAsync(HttpContext http)
        {
            var t = NewsletterPlugin.Context!.Translations;
            var token = http.Request.Query["token"].ToString();
            var subscriber = await _service.ConfirmAsync(token);
            if (subscriber == null)
            {
                await Page(http, false, t["newsletter.error.badLink"], StatusCodes.Status404NotFound);
                return;
            }

            await Page(http, true, t["newsletter.result.confirmed"], StatusCodes.Status200OK);
        }

        private async Task UnsubscribeAsync(HttpContext http)
        {
            var t = NewsletterPlugin.Context!.Translations;
            var token = http.Request.Query["token"].ToString();
            var removed = await _service.RemoveByTokenAsync(token);
            if (!removed)
            {
                await Page(http, false, t["newsletter.error.badLink"], StatusCodes.Status404NotFound);
                return;
            }

            await Page(http, true, t["newsletter.result.unsubscribed"], StatusCodes.Status200OK);
        }

        private async Task ExportAsync(HttpContext http)
        {
            var rows = await _context.Database.GetAllAsync<Subscriber>();
            var csv = new StringBuilder("email,status,subscribed_at_utc\n");
            foreach (var row in rows.Where(row => row.ConfirmedAt != null).OrderBy(row => row.CreatedAt))
                csv.Append(Csv(row.Email)).Append(',').Append("confirmed").Append(',').Append(row.CreatedAt.ToString("yyyy-MM-dd HH:mm")).Append('\n');

            http.Response.Headers.ContentDisposition = "attachment; filename=\"subscribers.csv\"";
            http.Response.ContentType = "text/csv; charset=utf-8";
            await http.Response.WriteAsync(csv.ToString());
        }

        private async Task<bool> SendAsync(HttpContext http, string to, string subject, string body)
        {
            var email = http.RequestServices.GetService<IEmailService>();
            if (email == null)
                return false;

            try
            {
                await email.SendAsync(to, subject, body).WaitAsync(TimeSpan.FromSeconds(10));
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _context.Logger.LogWarning($"Newsletter: the confirmation email was not sent: {ex.Message}");
                return false;
            }
        }

        private async Task Page(HttpContext http, bool ok, string text, int status)
        {
            var t = NewsletterPlugin.Context!.Translations;
            var title = ok ? t["newsletter.result.title"] : t["newsletter.error.title"];
            var body = Style + $"""
                <section class="nl-page">
                  <h1>{WebUtility.HtmlEncode(title)}</h1>
                  <p>{WebUtility.HtmlEncode(text)}</p>
                  <a href="/">{t["newsletter.result.back"]}</a>
                </section>
                """;
            await _context.Pages.WriteAsync(http, title, body, status);
        }

        private static string Csv(string value)
            => value.Contains(',') || value.Contains('"') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
