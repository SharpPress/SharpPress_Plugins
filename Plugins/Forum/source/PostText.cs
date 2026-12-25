using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Forum
{
    public static class PostText
    {
        private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);
        private static readonly Regex Inline = new(@"`(?<code>[^`\n]+)`|(?<url>https?://[^\s<>""'`]+)|\*\*(?<bold>[^*\n]+)\*\*", RegexOptions.CultureInvariant, Limit);

        public static string Html(string text)
        {
            var html = new StringBuilder();
            var paragraph = new List<string>();
            var items = new List<string>();
            var quote = new List<string>();
            StringBuilder? code = null;

            void Flush()
            {
                if (paragraph.Count > 0)
                    html.Append("<p dir=\"auto\">").Append(string.Join("<br />", paragraph.Select(InlineHtml))).Append("</p>");
                if (items.Count > 0)
                    html.Append("<ul>").Append(string.Concat(items.Select(item => $"<li dir=\"auto\">{InlineHtml(item)}</li>"))).Append("</ul>");
                if (quote.Count > 0)
                    html.Append("<blockquote dir=\"auto\">").Append(string.Join("<br />", quote.Select(InlineHtml))).Append("</blockquote>");
                paragraph.Clear();
                items.Clear();
                quote.Clear();
            }

            foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                if (line.StartsWith("```", StringComparison.Ordinal))
                {
                    if (code == null)
                    {
                        Flush();
                        code = new StringBuilder();
                    }
                    else
                    {
                        html.Append("<pre dir=\"ltr\"><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
                        code = null;
                    }

                    continue;
                }

                if (code != null)
                {
                    code.Append(line).Append('\n');
                    continue;
                }

                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    Flush();
                }
                else if (trimmed.StartsWith('>'))
                {
                    if (paragraph.Count + items.Count > 0)
                        Flush();
                    quote.Add(trimmed.TrimStart('>').Trim());
                }
                else if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
                {
                    if (paragraph.Count + quote.Count > 0)
                        Flush();
                    items.Add(trimmed[2..]);
                }
                else
                {
                    if (items.Count + quote.Count > 0)
                        Flush();
                    paragraph.Add(trimmed);
                }
            }

            if (code != null)
                html.Append("<pre dir=\"ltr\"><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
            Flush();
            return html.ToString();
        }

        private static string InlineHtml(string line)
        {
            var html = new StringBuilder();
            var at = 0;
            try
            {
                foreach (Match match in Inline.Matches(line))
                {
                    html.Append(WebUtility.HtmlEncode(line[at..match.Index]));
                    at = match.Index + match.Length;
                    if (match.Groups["code"].Success)
                        html.Append($"<code dir=\"ltr\">{WebUtility.HtmlEncode(match.Groups["code"].Value)}</code>");
                    else if (match.Groups["bold"].Success)
                        html.Append($"<strong>{WebUtility.HtmlEncode(match.Groups["bold"].Value)}</strong>");
                    else
                    {
                        var url = match.Groups["url"].Value;
                        var end = url.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '،', '؛', '؟', '*');
                        html.Append(Uri.TryCreate(end, UriKind.Absolute, out _)
                            ? $"<a href=\"{WebUtility.HtmlEncode(end)}\" rel=\"nofollow ugc noopener\" target=\"_blank\"><bdi dir=\"ltr\">{WebUtility.HtmlEncode(end)}</bdi></a>"
                            : WebUtility.HtmlEncode(end)).Append(WebUtility.HtmlEncode(url[end.Length..]));
                    }
                }
            }
            catch (RegexMatchTimeoutException)
            {
                return WebUtility.HtmlEncode(line);
            }

            return html.Append(WebUtility.HtmlEncode(line[at..])).ToString();
        }

        public static string Quote(string author, string text)
        {
            var lines = text.Split('\n').Where(line => !line.TrimStart().StartsWith('>') && !line.StartsWith("```", StringComparison.Ordinal) && line.Trim().Length > 0).Take(12);
            return $"> **{author}**\n" + string.Join('\n', lines.Select(line => "> " + line.Trim())) + "\n\n";
        }

        public static string Excerpt(string text, int length = 160)
        {
            var plain = string.Join(' ', text.Replace("**", string.Empty, StringComparison.Ordinal).Replace("`", string.Empty, StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return plain.Length <= length ? plain : plain[..length].TrimEnd() + "…";
        }

        public static string Slug(string title)
        {
            var slug = Regex.Replace(title.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-", RegexOptions.CultureInvariant).Trim('-');
            return slug.Length > 80 ? slug[..80].Trim('-') : slug;
        }
    }
}
