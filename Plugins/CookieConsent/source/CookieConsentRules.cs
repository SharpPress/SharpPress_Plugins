using System.Net;

namespace CookieConsent
{
    public sealed record CookieConsentText(string Message, string PolicyLink, string Accept, string Decline, string Manage, string Label, bool RightToLeft);

    public static class CookieConsentRules
    {
        public const string CookieName = "sp_cookie_consent";
        public const string ActivationSelector = "script[type=\"text/plain\"][data-consent]";

        public static string Inject(string footer, CookieConsentSettings settings, CookieConsentText text)
        {
            return settings.Enabled ? footer + Banner(settings, text) : footer;
        }

        public static string Banner(CookieConsentSettings settings, CookieConsentText text)
        {
            var direction = text.RightToLeft ? "rtl" : "ltr";
            var policy = string.IsNullOrWhiteSpace(settings.PolicyUrl)
                ? string.Empty
                : $" <a href=\"{Encode(settings.PolicyUrl.Trim())}\">{Encode(text.PolicyLink)}</a>";
            var days = Math.Clamp(settings.RememberDays, 1, 3650);

            return $$"""
<style>
.sp-cc{position:fixed;inset-inline:0;bottom:0;z-index:2147483000;display:flex;flex-wrap:wrap;gap:12px;align-items:center;justify-content:space-between;padding:14px 18px;background:#1f2328;color:#fff;font:14px/1.7 system-ui,"Segoe UI",Tahoma,sans-serif;box-shadow:0 -4px 16px rgba(0,0,0,.2)}
.sp-cc[hidden]{display:none}
.sp-cc p{margin:0;flex:1 1 320px}
.sp-cc a{color:inherit}
.sp-cc-actions{display:flex;gap:8px}
.sp-cc button{font:inherit;border-radius:6px;padding:8px 14px;cursor:pointer}
.sp-cc-accept{border:0;background:#2f81f7;color:#fff}
.sp-cc-decline{border:1px solid #fff;background:transparent;color:#fff}
.sp-cc-manage{border:0;background:none;color:inherit;font:inherit;padding:0;text-decoration:underline;cursor:pointer}
</style>
<div id="sp-cookie-consent" class="sp-cc" role="dialog" aria-label="{{Encode(text.Label)}}" dir="{{direction}}" hidden>
<p>{{Encode(text.Message)}}{{policy}}</p>
<div class="sp-cc-actions">
<button type="button" class="sp-cc-decline" data-consent="decline">{{Encode(text.Decline)}}</button>
<button type="button" class="sp-cc-accept" data-consent="accept">{{Encode(text.Accept)}}</button>
</div>
</div>
<button type="button" class="sp-cc-manage" data-consent="manage">{{Encode(text.Manage)}}</button>
<script>
(function () {
var name = '{{CookieName}}';
var days = {{days}};
var selector = '{{ActivationSelector}}';
var banner = document.getElementById('sp-cookie-consent');
function read() {
var match = document.cookie.match(new RegExp('(?:^|; )' + name + '=([^;]*)'));
return match ? decodeURIComponent(match[1]) : '';
}
function write(value) {
var expires = new Date(Date.now() + days * 864e5).toUTCString();
document.cookie = name + '=' + encodeURIComponent(value) + '; expires=' + expires + '; path=/; SameSite=Lax' + (location.protocol === 'https:' ? '; Secure' : '');
}
function activate() {
document.querySelectorAll(selector).forEach(function (original) {
var script = document.createElement('script');
Array.prototype.forEach.call(original.attributes, function (attribute) {
if (attribute.name !== 'type') script.setAttribute(attribute.name, attribute.value);
});
script.text = original.text;
original.parentNode.replaceChild(script, original);
});
}
function choose(value) {
var previous = read();
write(value);
banner.hidden = true;
if (value === 'accepted') {
activate();
} else if (previous === 'accepted') {
location.reload();
}
}
banner.addEventListener('click', function (event) {
var button = event.target.closest('button[data-consent]');
if (!button) return;
var choice = button.getAttribute('data-consent');
if (choice === 'accept') choose('accepted');
if (choice === 'decline') choose('declined');
});
document.querySelector('.sp-cc-manage').addEventListener('click', function () {
banner.hidden = false;
});
var current = read();
if (current === 'accepted') {
activate();
} else if (current !== 'declined') {
banner.hidden = false;
}
})();
</script>
""";
        }

        private static string Encode(string value) => WebUtility.HtmlEncode(value);
    }
}
