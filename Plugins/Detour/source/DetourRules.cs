using System.Globalization;
using SharpPress.Models;

namespace Detour
{
    public static class DetourRules
    {
        public const int MaxPathLength = 500;
        public const int MaxTargetLength = 1000;

        public static string NormalizePath(string? path)
        {
            var value = Uri.UnescapeDataString(path ?? string.Empty).Trim().ToLowerInvariant();
            if (value.Length == 0)
                return "/";

            if (!value.StartsWith('/'))
                value = "/" + value;

            return value.Length > 1 ? value.TrimEnd('/') : value;
        }

        public static string? Validate(string? source, string? target, int statusCode)
        {
            var from = (source ?? string.Empty).Trim();
            var to = (target ?? string.Empty).Trim();
            if (from.Length == 0 || from.Length > MaxPathLength || !from.StartsWith('/') || from.StartsWith("//") || from.Any(char.IsWhiteSpace))
                return "detour.error.source";

            if (to.Length == 0 || to.Length > MaxTargetLength || !IsLocalOrHttp(to))
                return "detour.error.target";

            if (NormalizePath(from) == NormalizePath(to) && to.StartsWith('/'))
                return "detour.error.loop";

            if (statusCode != 301 && statusCode != 302)
                return "detour.error.status";

            return null;
        }

        private static bool IsLocalOrHttp(string value)
        {
            if (value.StartsWith('/'))
                return !value.StartsWith("//") && !value.Contains('\\') && value.All(c => !char.IsControl(c));

            return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        public static string PostPath(Post post, string pattern)
        {
            var slug = Uri.EscapeDataString(post.Slug ?? string.Empty);
            if (string.IsNullOrEmpty(pattern))
                return "/" + TypePrefix(post.Type) + "/" + slug;

            if (post.Type == PostType.Page)
                return "/" + slug;

            var when = post.PublishedAt ?? post.ScheduledAt ?? post.UpdatedAt;
            return pattern
                .Replace("{year}", when.ToString("yyyy", CultureInfo.InvariantCulture))
                .Replace("{month}", when.ToString("MM", CultureInfo.InvariantCulture))
                .Replace("{day}", when.ToString("dd", CultureInfo.InvariantCulture))
                .Replace("{slug}", slug)
                .Replace("{id}", post.Id.ToString(CultureInfo.InvariantCulture))
                .Replace("{type}", TypePrefix(post.Type));
        }

        private static string TypePrefix(PostType type) => type switch
        {
            PostType.Page => "page",
            PostType.Article => "article",
            _ => "blog"
        };
    }
}
