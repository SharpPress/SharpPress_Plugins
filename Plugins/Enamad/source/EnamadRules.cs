using System.Net;
using System.Text.RegularExpressions;

namespace Enamad
{
    public static class EnamadRules
    {
        private static readonly Regex Seal = new(
            @"https://trustseal\.enamad\.ir/(?:logo\.aspx)?\?id=(?<id>\d{1,12})(?:&amp;|&)Code=(?<code>[A-Za-z0-9]{6,64})(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            TimeSpan.FromSeconds(1));

        public static (string Id, string Code)? Parse(string? pasted)
        {
            if (string.IsNullOrWhiteSpace(pasted) || pasted.Length > 4000)
            {
                return null;
            }

            try
            {
                var match = Seal.Match(pasted);
                return match.Success ? (match.Groups["id"].Value, match.Groups["code"].Value) : null;
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }

        public static string Badge(string id, string code, string label)
        {
            var query = $"id={id}&amp;Code={code}";
            var text = WebUtility.HtmlEncode(label);
            return $"<a class=\"enamad-seal\" href=\"https://trustseal.enamad.ir/?{query}\" target=\"_blank\" rel=\"noopener\" referrerpolicy=\"origin\">"
                + $"<img src=\"https://trustseal.enamad.ir/logo.aspx?{query}\" alt=\"{text}\" referrerpolicy=\"origin\" code=\"{code}\" />"
                + "</a>";
        }

        public static string Add(string badges, EnamadSettings settings, string label)
        {
            if (!settings.Enabled)
            {
                return badges;
            }

            var seal = Parse(settings.Code);
            return seal is null ? badges : badges + Badge(seal.Value.Id, seal.Value.Code, label);
        }
    }
}
