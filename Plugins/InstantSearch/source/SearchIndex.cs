using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpPress.Models;

namespace InstantSearch
{
    public class SearchSettings
    {
        [Display(Name = "instantsearch.settings.count", Description = "instantsearch.settings.countHelp")]
        [Range(1, 12)]
        public int ResultsPerGroup { get; set; } = 5;

        [Display(Name = "instantsearch.settings.posts")]
        public bool Posts { get; set; } = true;

        [Display(Name = "instantsearch.settings.pages")]
        public bool Pages { get; set; } = true;

        [Display(Name = "instantsearch.settings.others", Description = "instantsearch.settings.othersHelp")]
        public bool Others { get; set; } = true;

        [Display(Name = "instantsearch.settings.window", Description = "instantsearch.settings.windowHelp")]
        public bool OpenWindow { get; set; } = true;
    }

    public sealed class FoundItem
    {
        public string Title { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Image { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
    }

    public sealed class FoundGroup
    {
        public string Label { get; set; } = string.Empty;
        public int Order { get; set; } = 50;
        public string More { get; set; } = string.Empty;
        public List<FoundItem> Items { get; set; } = new();

        public static FoundGroup? From(object? answer, int limit)
        {
            if (answer == null)
                return null;
            try
            {
                var json = answer is JsonElement element ? element.GetRawText() : JsonSerializer.Serialize(answer);
                var group = JsonSerializer.Deserialize<FoundGroup>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (group == null)
                    return null;
                group.Items = (group.Items ?? new()).Where(item => item != null && !string.IsNullOrWhiteSpace(item.Title) && SearchIndex.SafeUrl(item.Url).Length > 0).Take(limit).ToList();
                foreach (var item in group.Items)
                    item.Image = SearchIndex.SafeUrl(item.Image);
                group.More = SearchIndex.SafeUrl(group.More);
                return group.Items.Count == 0 ? null : group;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public sealed class SearchIndex
    {
        public const int MaxQuery = 100;

        private static readonly Regex Members = new(@"\[(?<end>/)?members(?:\s[^\]]*)?\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Shortcodes = new(@"\[/?[A-Za-z][\w-]*(?:\s+[\w-]+=""[^""]*"")*\s*\]", RegexOptions.Compiled);
        private static readonly Regex Scripts = new(@"<(script|style)\b.*?</\1>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

        private sealed record Entry(Post Post, string Title, string Excerpt, string Body, string Detail);

        private readonly List<Entry> _entries;

        public SearchIndex(IEnumerable<Post> posts, IReadOnlyCollection<int> locked)
            => _entries = posts.Where(post => post.Status == PostStatus.Published).OrderByDescending(post => post.PublishedAt ?? post.CreatedAt).Select(post => Read(post, locked)).ToList();

        private static Entry Read(Post post, IReadOnlyCollection<int> locked)
        {
            var secret = !string.IsNullOrEmpty(post.Password);
            var excerpt = secret ? string.Empty : Text(post.Excerpt);
            return new Entry(post, Normalize(post.Title), Normalize(excerpt), secret || locked.Contains(post.Id) ? string.Empty : Normalize(Text(post.Content)), excerpt.Length > 110 ? excerpt[..110].TrimEnd() + "…" : excerpt);
        }

        private static string WithoutMembers(string html)
        {
            var result = new StringBuilder();
            var position = 0;
            var depth = 0;
            foreach (Match tag in Members.Matches(html))
            {
                if (depth == 0)
                    result.Append(html, position, tag.Index - position).Append(' ');
                position = tag.Index + tag.Length;
                depth = tag.Groups["end"].Success ? Math.Max(0, depth - 1) : depth + 1;
            }

            return depth == 0 ? result.Append(html, position, html.Length - position).ToString() : result.ToString();
        }

        public static string Text(string? html)
        {
            var text = WithoutMembers(html ?? string.Empty);
            text = Tags.Replace(Scripts.Replace(Shortcodes.Replace(text, " "), " "), " ");
            return Spaces.Replace(WebUtility.HtmlDecode(text), " ").Trim();
        }

        public static string Normalize(string? text)
        {
            var result = new StringBuilder();
            foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
            {
                if (c is '‌' or '‍' or 'ـ' || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;
                result.Append(c switch
                {
                    'ي' or 'ى' => 'ی',
                    'ك' => 'ک',
                    'ة' => 'ه',
                    _ when char.IsDigit(c) => (char)('0' + (int)char.GetNumericValue(c)),
                    _ => char.ToLowerInvariant(c)
                });
            }

            return result.ToString();
        }

        public static IReadOnlyList<string> Words(string? query)
        {
            var text = query ?? string.Empty;
            return Normalize(text.Length > MaxQuery ? text[..MaxQuery] : text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().Take(8).ToList();
        }

        public static string SafeUrl(string? url)
        {
            var value = (url ?? string.Empty).Trim();
            if (value.StartsWith('/') && !value.StartsWith("//", StringComparison.Ordinal) && !value.StartsWith("/\\", StringComparison.Ordinal))
                return value;
            return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? value : string.Empty;
        }

        public static string LinkOf(Post post) => (post.Type == PostType.Page ? "/page/" : "/blog/") + Uri.EscapeDataString(post.Slug);

        private static int Score(Entry entry, IReadOnlyList<string> words)
        {
            var score = 0;
            foreach (var word in words)
            {
                var title = entry.Title.StartsWith(word, StringComparison.Ordinal) || entry.Title.Contains(" " + word, StringComparison.Ordinal) ? 12 : entry.Title.Contains(word, StringComparison.Ordinal) ? 8 : 0;
                var points = title + (entry.Excerpt.Contains(word, StringComparison.Ordinal) ? 3 : 0) + (entry.Body.Contains(word, StringComparison.Ordinal) ? 1 : 0);
                if (points == 0)
                    return 0;
                score += points;
            }

            return score;
        }

        public IReadOnlyList<FoundItem> Find(string? query, bool pages, int limit)
        {
            var words = Words(query);
            if (words.Count == 0)
                return Array.Empty<FoundItem>();
            return _entries.Where(entry => (entry.Post.Type == PostType.Page) == pages)
                .Select(entry => (Entry: entry, Score: Score(entry, words)))
                .Where(match => match.Score > 0)
                .OrderByDescending(match => match.Score)
                .Take(limit)
                .Select(match => new FoundItem { Title = match.Entry.Post.Title, Url = LinkOf(match.Entry.Post), Image = SafeUrl(match.Entry.Post.FeaturedImage), Detail = match.Entry.Detail })
                .ToList();
        }
    }
}
