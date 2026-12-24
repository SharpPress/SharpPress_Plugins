using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;
using SharpPress.Services;

namespace AskUs
{
    public sealed class ContactEndpoints
    {
        public const string FormAddress = "/contact";
        public const string HoneypotField = "website";

        private const string Style = """
            <style>
            .askus-form { display: grid; gap: 16px; max-width: 36rem; }
            .askus-field { display: grid; gap: 6px; }
            .askus-field > span { font-weight: 600; }
            .askus-field input, .askus-field textarea {
                width: 100%; box-sizing: border-box; padding: 10px 12px; font: inherit; color: inherit;
                background: transparent; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); border-radius: 8px;
            }
            .askus-field textarea { min-height: 9rem; resize: vertical; }
            .askus-field input:focus, .askus-field textarea:focus { outline: 2px solid var(--accent, #2f5f98); outline-offset: 1px; }
            .askus-trap { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; border: 0; overflow: hidden; clip: rect(0 0 0 0); clip-path: inset(50%); white-space: nowrap; }
            .askus-submit {
                justify-self: start; padding: 10px 20px; font: inherit; font-weight: 600; cursor: pointer;
                color: #fff; background: var(--accent, #2f5f98); border: 0; border-radius: 8px;
            }
            .askus-page { box-sizing: border-box; max-width: 36rem; margin: 0 auto; padding: 32px 16px; }
            .askus-page h1 { margin: 0 0 12px; }
            .askus-page p { margin: 0 0 16px; }
            .askus-page .askus-back { display: inline-block; margin-top: 8px; }
            .askus-field input, .askus-field textarea { transition: border-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .askus-field input:focus, .askus-field textarea:focus { border-color: var(--accent, #2f5f98); }
            .askus-submit { transition: transform 80ms cubic-bezier(0.2, 0, 0, 1), box-shadow 200ms cubic-bezier(0.2, 0, 0, 1), background-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .askus-submit:not(:disabled):active { transform: scale(0.97); }
            @media (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference) { .askus-submit:not(:disabled):hover { transform: translateY(-1px); box-shadow: 0 2px 6px rgb(0 0 0 / 0.12); } }
            @media (prefers-reduced-motion: no-preference) { .askus-page { animation: askus-in 240ms cubic-bezier(0, 0, 0.2, 1) backwards; } }
            @keyframes askus-in { from { opacity: 0; transform: translateY(6px); } }
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly RateLimiter _limiter;

        public ContactEndpoints(IPluginContext context, RateLimiter limiter)
        {
            _context = context;
            _limiter = limiter;
        }

        public void Map()
        {
            _context.MapPost(FormAddress, SubmitAsync);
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
                <form class="askus-form" method="post" action="{FormAddress}">
                  <input type="hidden" name="__RequestVerificationToken" value="{WebUtility.HtmlEncode(token)}" />
                  <label class="askus-field"><span>{t["askus.form.name"]}</span><input name="name" maxlength="{ContactRules.MaxNameLength}" required autocomplete="name" /></label>
                  <label class="askus-field"><span>{t["askus.form.email"]}</span><input name="email" type="email" dir="ltr" maxlength="{ContactRules.MaxEmailLength}" required autocomplete="email" /></label>
                  <label class="askus-field"><span>{t["askus.form.message"]}</span><textarea name="body" maxlength="{ContactRules.MaxBodyLength}" required></textarea></label>
                  <label class="askus-trap" aria-hidden="true">Website<input name="{HoneypotField}" tabindex="-1" autocomplete="off" /></label>
                  <button class="askus-submit" type="submit">{t["askus.form.send"]}</button>
                </form>
                """;
        }

        private async Task SubmitAsync(HttpContext http)
        {
            var t = AskUsPlugin.Context!.Translations;
            var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await Result(http, false, t["askus.error.expired"], StatusCodes.Status400BadRequest);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            if (!string.IsNullOrWhiteSpace(form[HoneypotField]))
            {
                await Result(http, true, t["askus.result.sent"], StatusCodes.Status200OK);
                return;
            }

            var settings = _context.Settings.Get<AskUsSettings>();
            var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!_limiter.TryHit(address, settings.MaxPerHour))
            {
                await Result(http, false, t["askus.error.rateLimit"], StatusCodes.Status429TooManyRequests);
                return;
            }

            var name = form["name"].ToString().Trim();
            var email = form["email"].ToString().Trim();
            var body = form["body"].ToString().Trim();
            var problems = ContactRules.Validate(name, email, body);
            if (problems.Count > 0)
            {
                await Result(http, false, t[problems[0]], StatusCodes.Status400BadRequest);
                return;
            }

            var message = new ContactMessage { Name = name, Email = email, Body = body, CreatedAt = DateTime.UtcNow };
            await _context.Database.SaveAsync(message);
            await NotifyAsync(http, settings, message);
            await AlertAsync(http, message);
            await Result(http, true, t["askus.result.sent"], StatusCodes.Status200OK);
        }

        private async Task AlertAsync(HttpContext http, ContactMessage message)
        {
            try
            {
                await _context.Plugins.BroadcastAsync("site.alert", new
                {
                    kind = "message",
                    title = _context.Translations["askus.menu"],
                    lines = new[] { Clean(message.Name), Clean(message.Email), message.Body },
                    url = _context.Pages.SiteUrl(http).TrimEnd('/') + "/admin/askus?status=unread"
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogWarning($"AskUs: an alert was not passed on: {ex.Message}");
            }
        }

        private async Task NotifyAsync(HttpContext http, AskUsSettings settings, ContactMessage message)
        {
            if (string.IsNullOrWhiteSpace(settings.NotifyEmail))
                return;

            var email = http.RequestServices.GetService<IEmailService>();
            if (email == null)
                return;

            var subject = "New message from " + Clean(message.Name);
            var text = $"Name: {Clean(message.Name)}\nEmail: {Clean(message.Email)}\n\n{message.Body}";
            try
            {
                await email.SendAsync(settings.NotifyEmail, subject, text).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _context.Logger.LogWarning($"AskUs: the notification email was not sent: {ex.Message}");
            }
        }

        private async Task Result(HttpContext http, bool sent, string text, int status)
        {
            var t = AskUsPlugin.Context!.Translations;
            var title = sent ? t["askus.result.sentTitle"] : t["askus.result.errorTitle"];
            var body = Style + $"""
                <section class="askus-page">
                  <h1>{WebUtility.HtmlEncode(title)}</h1>
                  <p>{WebUtility.HtmlEncode(text)}</p>
                  <a class="askus-back" href="/">{t["askus.result.back"]}</a>
                </section>
                """;
            await _context.Pages.WriteAsync(http, title, body, status);
        }

        private static string Clean(string value)
            => value.Replace('\r', ' ').Replace('\n', ' ');
    }
}
