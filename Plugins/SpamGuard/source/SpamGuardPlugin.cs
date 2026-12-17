using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace SpamGuard
{
    public sealed class TokenCodec
    {
        private readonly Func<string, string> _protect;
        private readonly Func<string, string> _unprotect;

        public TokenCodec(Func<string, string> protect, Func<string, string> unprotect)
        {
            _protect = protect;
            _unprotect = unprotect;
        }

        public static TokenCodec From(IDataProtectionProvider provider)
        {
            var protector = provider.CreateProtector("SpamGuard.FormTime.v1");
            return new TokenCodec(protector.Protect, protector.Unprotect);
        }

        public string Issue(DateTime now) => _protect(now.Ticks.ToString(CultureInfo.InvariantCulture));

        public DateTime? Read(string token)
        {
            try
            {
                return long.TryParse(_unprotect(token), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks
                    ? new DateTime(ticks, DateTimeKind.Utc)
                    : null;
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        public static string SafeToken(string token)
            => new string(token.Where(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_').ToArray());

        public static string Script(string token) => $$"""
<script>
(function () {
var token = '{{SafeToken(token)}}';
function guard(root) {
(root.querySelectorAll ? root : document).querySelectorAll('form').forEach(function (form) {
if ((form.getAttribute('method') || '').toLowerCase() !== 'post' || form.querySelector('input[name="{{SpamRules.TokenField}}"]')) return;
var stamp = document.createElement('input');
stamp.type = 'hidden';
stamp.name = '{{SpamRules.TokenField}}';
stamp.value = token;
form.appendChild(stamp);
var trap = document.createElement('input');
trap.type = 'text';
trap.name = '{{SpamRules.TrapField}}';
trap.tabIndex = -1;
trap.autocomplete = 'off';
trap.setAttribute('aria-hidden', 'true');
trap.style.cssText = 'position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);opacity:0;';
form.appendChild(trap);
});
}
guard(document);
document.addEventListener('htmx:load', function (event) { guard(event.target); });
})();
</script>
""";
    }

    public class SpamGuardPlugin : IPlugin
    {
        private readonly HourlyLimiter _limiter = new(() => DateTime.UtcNow);
        private IPluginContext? _context;
        private TokenCodec? _codec;

        public string Name => "SpamGuard";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(SpamGuardPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "spamguard.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            _context = context;
            _codec = TokenCodec.From(context.ServiceProvider.GetRequiredService<IDataProtectionProvider>());
            await context.Database.MigrateAsync(1, () => context.Database.CreateTableAsync<BlockedAttempt>());

            context.Settings.Expose<SpamGuardSettings>("spamguard.settings.title");
            context.Filters.Add<string>(FilterKeys.PageFooter, footer => Footer(context, footer), 90);
            context.UseMiddleware(GuardAsync, -50);
            context.RegisterDashboardWidget("spamguard.dashboard.title", DashboardAsync, 60);
            context.Logger.Log("SpamGuard: public forms are checked for spam before they are saved.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            _context = null;
            return Task.CompletedTask;
        }

        private string Footer(IPluginContext context, string footer)
        {
            var settings = context.Settings.Get<SpamGuardSettings>();
            return settings.Enabled && _codec != null ? footer + TokenCodec.Script(_codec.Issue(DateTime.UtcNow)) : footer;
        }

        private async Task GuardAsync(HttpContext http, Func<Task> next)
        {
            var context = _context;
            if (context == null || _codec == null || !HttpMethods.IsPost(http.Request.Method) || !http.Request.HasFormContentType)
            {
                await next();
                return;
            }

            var settings = context.Settings.Get<SpamGuardSettings>();
            var path = http.Request.Path.Value ?? "/";
            if (!settings.Enabled || !SpamRules.IsGuarded(path, SpamRules.Lines(settings.GuardedPaths)))
            {
                await next();
                return;
            }

            var form = await http.Request.ReadFormAsync();
            var fields = form.Keys.ToDictionary(key => key, key => form[key].ToString());
            var token = fields.TryGetValue(SpamRules.TokenField, out var raw) && raw.Length > 0 ? raw : null;
            var submission = new Submission(path, fields, token == null ? null : _codec.Read(token), token != null, DateTime.UtcNow);
            var reason = SpamRules.Check(submission, settings);
            var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (reason == null && !_limiter.TryHit(address, settings.MaxPerHour))
                reason = "rate";

            if (reason == null)
            {
                await next();
                return;
            }

            await context.Database.SaveAsync(new BlockedAttempt { Path = path.Length > 200 ? path[..200] : path, Reason = reason, At = DateTime.UtcNow });
            var t = context.Translations;
            var title = t["spamguard.blocked.title"];
            var message = reason is "tooFast" or "expired" or "noToken" or "badToken" ? t["spamguard.blocked.retry"] : reason == "rate" ? t["spamguard.blocked.rate"] : t["spamguard.blocked.text"];
            var body = $"<section class=\"sp-spamguard\" style=\"max-width:36rem;margin:0 auto;padding:32px 16px\"><h1>{WebUtility.HtmlEncode(title)}</h1><p>{WebUtility.HtmlEncode(message)}</p><p><a href=\"/\">{WebUtility.HtmlEncode(t["spamguard.blocked.back"])}</a></p></section>";
            await context.Pages.WriteAsync(http, title, body, reason == "rate" ? StatusCodes.Status429TooManyRequests : StatusCodes.Status400BadRequest);
        }

        private async Task<string> DashboardAsync()
        {
            var context = _context!;
            var since = DateTime.UtcNow.AddDays(-30);
            foreach (var old in await context.Database.WhereAsync<BlockedAttempt>(item => item.At < since))
                await context.Database.DeleteAsync<BlockedAttempt>(old.Id);

            var week = DateTime.UtcNow.AddDays(-7);
            var recent = await context.Database.WhereAsync<BlockedAttempt>(item => item.At >= week);
            var t = context.Translations;
            var lines = recent.GroupBy(item => item.Reason).OrderByDescending(group => group.Count())
                .Select(group => $"<li>{WebUtility.HtmlEncode(t["spamguard.reason." + group.Key])}: {group.Count()}</li>");
            var summary = WebUtility.HtmlEncode(t.Get("spamguard.dashboard.week", new { count = recent.Count }));
            return recent.Count == 0 ? $"<p>{summary}</p>" : $"<p>{summary}</p><ul>{string.Concat(lines)}</ul>";
        }
    }
}
