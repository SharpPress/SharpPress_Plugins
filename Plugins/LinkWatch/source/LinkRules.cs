using System.Net;
using System.Text.RegularExpressions;

namespace LinkWatch
{
    public sealed record FoundLink(string Url, int PostId, string PostTitle);

    public static class LinkRules
    {
        private static readonly Regex AttributePattern = new(
            "(?:href|src)\\s*=\\s*(?:\"(?<double>[^\"]*)\"|'(?<single>[^']*)')",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static IReadOnlyList<string> ExtractUrls(string html)
        {
            var urls = new List<string>();
            foreach (Match match in AttributePattern.Matches(html ?? string.Empty))
            {
                var raw = match.Groups["double"].Success ? match.Groups["double"].Value : match.Groups["single"].Value;
                var url = WebUtility.HtmlDecode(raw).Trim();
                if (IsCheckable(url))
                    urls.Add(url);
            }

            return urls.Distinct(StringComparer.Ordinal).ToList();
        }

        public static bool IsCheckable(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return false;

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return false;

            return !IsPrivateHost(uri.Host);
        }

        public static bool IsPrivateHost(string host)
        {
            var name = host.ToLowerInvariant();
            if (name == "localhost" || name.EndsWith(".localhost", StringComparison.Ordinal) || name.EndsWith(".local", StringComparison.Ordinal))
                return true;

            if (!IPAddress.TryParse(name, out var address))
                return false;

            if (IPAddress.IsLoopback(address))
                return true;

            var bytes = address.GetAddressBytes();
            if (bytes.Length != 4)
                return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal;

            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254)
                || bytes[0] == 0;
        }

        public static bool IsBroken(int statusCode, string error)
            => !string.IsNullOrEmpty(error) || statusCode <= 0 || statusCode >= 400;
    }
}
