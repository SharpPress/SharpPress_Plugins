using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using SharpPress.Models;

namespace DigiShop.Extensions
{
    public enum FieldMode
    {
        Optional,
        Required,
        Hidden
    }

    public sealed record CheckoutField(
        string Key,
        string Label,
        string Type = "text",
        bool Required = false,
        int MaxLength = 200,
        string Pattern = "",
        string Help = "",
        IReadOnlyList<string>? Options = null,
        IReadOnlyList<int>? ProductIds = null)
    {
        public CheckoutField(string Key, string Label, string Type, bool Required, int MaxLength, string Pattern, string Help, IReadOnlyList<string>? Options)
            : this(Key, Label, Type, Required, MaxLength, Pattern, Help, Options, null)
        {
        }

        public bool AppliesTo(IEnumerable<int> cartProductIds)
            => ProductIds is not { Count: > 0 } || cartProductIds.Any(ProductIds.Contains);
    }

    public interface ICheckoutFieldSource
    {
        FieldMode? Mode(string builtInKey);
        IReadOnlyList<CheckoutField> Fields { get; }
    }

    public interface IOrderSection
    {
        bool OnTop => false;
        Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items);
        Task<string> PageHtmlAsync(Microsoft.AspNetCore.Http.HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items) => HtmlAsync(order, items);
    }

    public interface IOrderMailSection
    {
        Task<string> MailHtmlAsync(ShopOrder order, OrderStatus status);
    }

    public interface IProductEditorSection
    {
        string Key { get; }
        string Title { get; }
        Task<string> HtmlAsync(Product product);
        Task<string?> SaveAsync(Product product, Microsoft.AspNetCore.Http.IFormCollection form);
    }

    public class ShopOrderField : FeatherData
    {
        public int OrderId { get; set; }
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        [StringLength(40)] public string Key { get; set; } = string.Empty;
        [StringLength(120)] public string Label { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }

    public sealed class CheckoutLayout
    {
        public static readonly string[] Hideable = { "email", "phone", "notes" };
        public static readonly string[] Types = { "text", "number", "email", "tel", "select" };
        public const string ProblemPrefix = "field:";
        public const string InputPrefix = "f-";
        private static readonly Regex KeyRule = new("^[a-z][a-z0-9_]{0,39}$", RegexOptions.CultureInvariant);

        public static readonly CheckoutLayout Default = new(FieldMode.Required, FieldMode.Optional, FieldMode.Optional, Array.Empty<CheckoutField>());

        public CheckoutLayout(FieldMode email, FieldMode phone, FieldMode notes, IReadOnlyList<CheckoutField> fields)
        {
            Email = email;
            Phone = phone;
            Notes = notes;
            Fields = fields;
        }

        public FieldMode Email { get; }
        public FieldMode Phone { get; }
        public FieldMode Notes { get; }
        public IReadOnlyList<CheckoutField> Fields { get; }

        public FieldMode ModeOf(string key) => key switch
        {
            "email" => Email,
            "phone" => Phone,
            "notes" => Notes,
            _ => FieldMode.Optional
        };

        public CheckoutField? Field(string key) => Fields.FirstOrDefault(field => field.Key == key);

        public CheckoutLayout ForCart(IEnumerable<int> productIds)
        {
            var ids = productIds.ToList();
            return Fields.All(field => field.AppliesTo(ids)) ? this : new CheckoutLayout(Email, Phone, Notes, Fields.Where(field => field.AppliesTo(ids)).ToList());
        }

        public static bool ValidKey(string key) => KeyRule.IsMatch(key);

        public static CheckoutLayout From(IEnumerable<ICheckoutFieldSource> sources)
        {
            var list = sources.ToList();
            if (list.Count == 0)
                return Default;

            FieldMode Pick(string key, FieldMode fallback) => list.Select(source => source.Mode(key)).FirstOrDefault(mode => mode != null) ?? fallback;
            var fields = new List<CheckoutField>();
            foreach (var field in list.SelectMany(source => source.Fields))
            {
                if (ValidKey(field.Key) && fields.All(existing => existing.Key != field.Key) && Types.Contains(field.Type))
                    fields.Add(field with { MaxLength = Math.Clamp(field.MaxLength, 1, 1000) });
            }

            return new CheckoutLayout(Pick("email", FieldMode.Required), Pick("phone", FieldMode.Optional), Pick("notes", FieldMode.Optional), fields);
        }

        public string? Problem(IReadOnlyDictionary<string, string> values)
        {
            foreach (var field in Fields)
            {
                var value = values.GetValueOrDefault(field.Key)?.Trim() ?? string.Empty;
                if (!Accepts(field, value))
                    return ProblemPrefix + field.Key;
            }

            return null;
        }

        public static bool Accepts(CheckoutField field, string value)
        {
            if (value.Length == 0)
                return !field.Required;
            if (value.Length > field.MaxLength)
                return false;

            var typed = field.Type switch
            {
                "number" => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
                "email" => new EmailAddressAttribute().IsValid(value),
                "tel" => value.All(c => char.IsDigit(c) || c is '+' or ' ' or '-' or '(' or ')'),
                "select" => field.Options?.Contains(value) == true,
                _ => true
            };
            if (!typed)
                return false;

            if (field.Pattern.Length == 0)
                return true;
            try
            {
                return Regex.IsMatch(value, "^(?:" + field.Pattern + ")$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                return false;
            }
        }
    }
}
