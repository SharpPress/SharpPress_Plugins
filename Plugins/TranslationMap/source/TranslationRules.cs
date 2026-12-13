using System.Globalization;
using SharpPress.Models;

namespace TranslationMap
{
    public static class TranslationRules
    {
        public static readonly string[] Languages = { "en", "fa", "ar", "de", "fr", "es", "tr", "ru", "zh", "ja" };

        public static bool IsLanguage(string? code)
            => code is { Length: >= 2 and <= 10 } && char.IsAsciiLetterLower(code[0]) && code.All(c => char.IsAsciiLetterLower(c) || c == '-');

        public static string? Validate(int postId, string language, int originalId, IReadOnlyDictionary<int, TranslationLink> links)
        {
            if (!IsLanguage(language))
                return "translations.error.language";

            if (originalId == postId)
                return "translations.error.self";

            if (originalId != 0)
            {
                if (links.TryGetValue(originalId, out var original) && original.OriginalPostId != 0)
                    return "translations.error.chain";

                if (links.Values.Any(link => link.OriginalPostId == postId))
                    return "translations.error.hasTranslations";
            }

            return null;
        }

        public static IReadOnlyList<int> GroupOf(int postId, IReadOnlyDictionary<int, TranslationLink> links)
        {
            var original = links.TryGetValue(postId, out var own) && own.OriginalPostId != 0 ? own.OriginalPostId : postId;
            var members = new List<int> { original };
            members.AddRange(links.Values.Where(link => link.OriginalPostId == original && link.PostId != original).Select(link => link.PostId).OrderBy(id => id));
            return members;
        }

        public static string PostPath(Post post, string pattern)
        {
            var slug = Uri.EscapeDataString(post.Slug ?? string.Empty);
            if (string.IsNullOrEmpty(pattern))
                return "/" + (post.Type == PostType.Page ? "page" : post.Type == PostType.Article ? "article" : "blog") + "/" + slug;

            if (post.Type == PostType.Page)
                return "/" + slug;

            var when = post.PublishedAt ?? post.ScheduledAt ?? post.UpdatedAt;
            return pattern
                .Replace("{year}", when.ToString("yyyy", CultureInfo.InvariantCulture))
                .Replace("{month}", when.ToString("MM", CultureInfo.InvariantCulture))
                .Replace("{day}", when.ToString("dd", CultureInfo.InvariantCulture))
                .Replace("{slug}", slug)
                .Replace("{id}", post.Id.ToString(CultureInfo.InvariantCulture))
                .Replace("{type}", post.Type == PostType.Page ? "page" : post.Type == PostType.Article ? "article" : "blog");
        }
    }
}
