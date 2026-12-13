using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ReadingTime
{
    public sealed record Heading(int Level, string Text, string Id);

    public static class ReadingTimeRules
    {
        private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex Headings = new("<h([2-4])([^>]*)>(.*?)</h\\1>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        private static readonly Regex IdAttribute = new("\\sid\\s*=\\s*\"([^\"]*)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Spaces = new("\\s+", RegexOptions.Compiled);

        public static string Apply(string html, ReadingTimeSettings settings, string minutesLabel, string contentsLabel)
        {
            var content = html ?? string.Empty;
            var headings = FindHeadings(content);
            var withIds = AddIds(content, headings);
            var minutes = Minutes(CountWords(content), settings.WordsPerMinute);
            var builder = new StringBuilder();

            if (settings.ShowReadingTime)
                builder.Append("<p class=\"rt-time\">").Append(WebUtility.HtmlEncode(minutesLabel.Replace("{count}", minutes.ToString(CultureInfo.InvariantCulture)))).Append("</p>");

            if (settings.ShowContents && headings.Count >= Math.Max(1, settings.MinHeadings))
                builder.Append(Contents(headings, contentsLabel));

            if (builder.Length == 0)
                return withIds;

            return "<style>.rt-time{margin:0 0 12px;font-size:.9375rem;opacity:.75}.rt-toc{margin:0 0 24px;padding:14px 16px;border:1px solid color-mix(in srgb,currentColor 16%,transparent);border-radius:10px}.rt-toc p{margin:0 0 6px;font-weight:600}.rt-toc ol{margin:0;padding-inline-start:20px}.rt-toc li{margin:4px 0}.rt-toc .rt-l3{margin-inline-start:16px}.rt-toc .rt-l4{margin-inline-start:32px}.rt-toc a{transition:color .15s cubic-bezier(.2,0,0,1)}</style>"
                + "<div class=\"rt-box\">" + builder + "</div>" + withIds;
        }

        public static int CountWords(string html)
        {
            var text = WebUtility.HtmlDecode(Tags.Replace(html ?? string.Empty, " "));
            return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(token => token.Any(char.IsLetterOrDigit));
        }

        public static int Minutes(int words, int wordsPerMinute)
        {
            var speed = Math.Max(50, wordsPerMinute);
            return Math.Max(1, (int)Math.Ceiling(words / (double)speed));
        }

        public static IReadOnlyList<Heading> FindHeadings(string html)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<Heading>();
            foreach (Match match in Headings.Matches(html ?? string.Empty))
            {
                var level = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var text = Spaces.Replace(WebUtility.HtmlDecode(Tags.Replace(match.Groups[3].Value, " ")), " ").Trim();
                if (text.Length == 0)
                    continue;

                var existing = IdAttribute.Match(match.Groups[2].Value);
                var id = existing.Success && existing.Groups[1].Value.Length > 0 ? existing.Groups[1].Value : Slug(text, used);
                used.Add(id);
                result.Add(new Heading(level, text, id));
            }

            return result;
        }

        public static string Slug(string text, ISet<string> used)
        {
            var builder = new StringBuilder();
            foreach (var character in text.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(character))
                    builder.Append(character);
                else if (builder.Length > 0 && builder[^1] != '-')
                    builder.Append('-');
            }

            var baseId = builder.ToString().Trim('-');
            if (baseId.Length == 0)
                baseId = "section";

            var candidate = baseId;
            for (var suffix = 2; used.Contains(candidate); suffix++)
                candidate = baseId + "-" + suffix.ToString(CultureInfo.InvariantCulture);
            return candidate;
        }

        public static string AddIds(string html, IReadOnlyList<Heading> headings)
        {
            var index = 0;
            return Headings.Replace(html, match =>
            {
                if (index >= headings.Count)
                    return match.Value;

                var heading = headings[index++];
                if (IdAttribute.IsMatch(match.Groups[2].Value))
                    return match.Value;

                return "<h" + match.Groups[1].Value + " id=\"" + WebUtility.HtmlEncode(heading.Id) + "\"" + match.Groups[2].Value + ">" + match.Groups[3].Value + "</h" + match.Groups[1].Value + ">";
            });
        }

        public static string Contents(IReadOnlyList<Heading> headings, string label)
        {
            var builder = new StringBuilder("<nav class=\"rt-toc\" aria-label=\"")
                .Append(WebUtility.HtmlEncode(label)).Append("\"><p>")
                .Append(WebUtility.HtmlEncode(label)).Append("</p><ol>");
            foreach (var heading in headings)
            {
                builder.Append("<li class=\"rt-l").Append(heading.Level.ToString(CultureInfo.InvariantCulture)).Append("\"><a href=\"#")
                    .Append(WebUtility.HtmlEncode(heading.Id)).Append("\">")
                    .Append(WebUtility.HtmlEncode(heading.Text)).Append("</a></li>");
            }

            return builder.Append("</ol></nav>").ToString();
        }
    }
}
