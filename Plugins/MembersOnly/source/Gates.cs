using System.Text;
using System.Text.RegularExpressions;
using SharpPress.Models;

namespace MembersOnly
{
    public sealed record Viewer(User? User)
    {
        public bool SignedIn => User != null;
        public bool IsAdmin => User?.HasRole(UserRole.Admin) == true;
        public string Name => User?.Username ?? string.Empty;
    }

    public sealed record Gate(IReadOnlyList<UserRole> Roles, IReadOnlyList<string> Products, bool Broken = false)
    {
        public static readonly Gate Members = new(Array.Empty<UserRole>(), Array.Empty<string>());

        private static readonly char[] Separators = { ',', ';', '\n', '\r', '،' };

        private static IReadOnlyList<string> Split(string? text)
            => (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public static Gate Create(string? roles, string? products)
        {
            var known = new List<UserRole>();
            var broken = false;
            foreach (var name in Split(roles))
            {
                if (!int.TryParse(name, out _) && Enum.TryParse<UserRole>(name, true, out var role) && role is UserRole.User or UserRole.Moderator or UserRole.Support or UserRole.Admin)
                    known.Add(role);
                else
                    broken = true;
            }

            return new Gate(known.Distinct().ToList(), Split(products).Select(Slug).Where(slug => slug.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), broken);
        }

        public static string Slug(string product)
        {
            var text = product.Trim().TrimEnd('/');
            var cut = text.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
                text = text[..cut].TrimEnd('/');
            var last = text.LastIndexOf('/');
            return Uri.UnescapeDataString(last < 0 ? text : text[(last + 1)..]);
        }

        public static Gate? FromMeta(string? signedIn, string? roles, string? products)
        {
            var gate = Create(roles, products);
            return signedIn == "true" || gate.Roles.Count > 0 || gate.Products.Count > 0 || gate.Broken ? gate : null;
        }

        public async Task<bool> AllowsAsync(Viewer viewer, Func<string, IReadOnlyList<string>, Task<bool>> bought)
        {
            if (viewer.User is not { } user)
                return false;
            if (viewer.IsAdmin)
                return true;
            if (user.Roles == UserRole.Banned)
                return false;
            if (Roles.Count == 0 && Products.Count == 0)
                return !Broken;
            return Roles.Any(user.HasRole) || (Products.Count > 0 && await bought(user.Username, Products));
        }
    }

    public static class LockedParts
    {
        private static readonly Regex Tag = new(@"\[(?<end>/)?members(?<attrs>(?:\s[^\]]*)?)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Attribute = new(@"(?<key>[\w-]+)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s\]""']+))", RegexOptions.Compiled);

        public static bool Has(string? html) => !string.IsNullOrEmpty(html) && Tag.IsMatch(html);

        public static Gate GateOf(string attributes)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Attribute.Matches(System.Net.WebUtility.HtmlDecode(attributes).Replace('“', '"').Replace('”', '"')))
                values[match.Groups["key"].Value] = match.Groups["value"].Value;
            var gate = Gate.Create(values.GetValueOrDefault("roles") ?? values.GetValueOrDefault("role"), values.GetValueOrDefault("products") ?? values.GetValueOrDefault("product"));
            return attributes.Trim().Length > 0 && gate.Roles.Count == 0 && gate.Products.Count == 0 ? gate with { Broken = true } : gate;
        }

        public static async Task<string> RenderAsync(string html, Func<Gate, Task<bool>> allows, Func<Gate, Task<string>> locked)
        {
            var result = new StringBuilder();
            var position = 0;
            var open = new Stack<bool>();
            var hidden = 0;
            foreach (Match tag in Tag.Matches(html))
            {
                if (hidden == 0)
                    result.Append(html, position, tag.Index - position);
                position = tag.Index + tag.Length;

                if (tag.Groups["end"].Success)
                {
                    if (open.Count > 0 && !open.Pop())
                        hidden--;
                    continue;
                }

                var gate = GateOf(tag.Groups["attrs"].Value);
                var allowed = await allows(gate);
                if (!allowed)
                {
                    if (hidden == 0)
                        result.Append(await locked(gate));
                    hidden++;
                }

                open.Push(allowed);
            }

            if (hidden == 0)
                result.Append(html, position, html.Length - position);
            return result.ToString();
        }
    }
}
