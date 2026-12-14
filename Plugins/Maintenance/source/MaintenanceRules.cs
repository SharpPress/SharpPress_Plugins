using System.Net;
using System.Text;

namespace Maintenance
{
    public sealed record MaintenanceText(string Title, string Message, string ExpectedBack, string Language, bool RightToLeft);

    public static class MaintenanceRules
    {
        private static readonly string[] OpenPrefixes = { "/admin", "/login", "/logout", "/setup", "/health" };

        public static bool ShouldBlock(MaintenanceSettings settings, string path, bool isAdmin, string? remoteAddress)
        {
            if (!settings.Enabled || isAdmin || IsOpenPath(path) || IsAllowedAddress(settings.AllowedIps, remoteAddress))
            {
                return false;
            }

            return true;
        }

        public static bool IsOpenPath(string path)
        {
            foreach (var prefix in OpenPrefixes)
            {
                if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsAllowedAddress(string allowedAddresses, string? remoteAddress)
        {
            if (string.IsNullOrWhiteSpace(allowedAddresses) || string.IsNullOrWhiteSpace(remoteAddress))
            {
                return false;
            }

            var remote = ParseAddress(remoteAddress);
            if (remote is null)
            {
                return false;
            }

            return allowedAddresses
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(ParseAddress)
                .Any(allowed => allowed is not null && allowed.Equals(remote));
        }

        public static int StatusCode(MaintenanceSettings settings) => settings.SendServiceUnavailable ? 503 : 200;

        public static string Page(MaintenanceText text)
        {
            var language = Encode(text.Language);
            var direction = text.RightToLeft ? "rtl" : "ltr";
            var title = Encode(text.Title);
            var message = Lines(text.Message);
            var expected = string.IsNullOrWhiteSpace(text.ExpectedBack)
                ? string.Empty
                : $"<p class=\"expected\">{Encode(text.ExpectedBack)}</p>";

            return $$"""
<!doctype html>
<html lang="{{language}}" dir="{{direction}}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex, nofollow">
<title>{{title}}</title>
<style>
:root{color-scheme:light dark}
html,body{height:100%;margin:0}
body{display:flex;align-items:center;justify-content:center;padding:16px;box-sizing:border-box;font-family:system-ui,"Segoe UI",Tahoma,sans-serif;background:#f6f6f4;color:#1f2328}
main{max-width:36rem;text-align:center}
h1{font-size:1.75rem;margin:0 0 .75rem}
p{line-height:1.8;margin:.5rem 0}
.expected{font-weight:600}
@media (prefers-color-scheme:dark){
body{background:#16181c;color:#e6e8eb}
}
</style>
</head>
<body>
<main>
<h1>{{title}}</h1>
<p>{{message}}</p>
{{expected}}
</main>
</body>
</html>
""";
        }

        private static IPAddress? ParseAddress(string value)
        {
            if (!IPAddress.TryParse(value.Trim(), out var address))
            {
                return null;
            }

            return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        }

        private static string Encode(string value) => WebUtility.HtmlEncode(value);

        private static string Lines(string value) => Encode(value).Replace("\r\n", "\n").Replace("\n", "<br>");
    }
}
