using System.ComponentModel.DataAnnotations;
using DigiShop.Extensions;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.7.6")]

namespace CustomCheckoutFields
{
    public class CheckoutFieldsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"4\" y=\"3\" width=\"16\" height=\"18\" rx=\"2\"/><path d=\"M8 8h8M8 12h8M8 16h5\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static FieldStore? Store { get; private set; }

        public string Name => "Custom Checkout Fields";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CheckoutFieldsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "ccf.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<CheckoutFieldRow>();
                await context.Database.CreateTableAsync<CheckoutBuiltIns>();
            });
            await context.Database.MigrateAsync(2, () => context.Database.CreateTableAsync<CheckoutFieldRow>());
            await context.Database.MigrateAsync(3, () => context.Database.CreateTableAsync<CheckoutFieldRow>());
            var store = new FieldStore(new DatabaseRows(context.Database));
            await store.ReloadAsync();
            Store = store;
            context.Plugins.Provide<ICheckoutFieldSource>(store);
            context.Plugins.Handle(FieldStore.EnsureMessage, async payload => await store.EnsureAsync(FieldRequest.From(payload)));
            context.Plugins.Handle(FieldStore.ProductsMessage, async payload => await store.SetProductsAsync(FieldRequest.From(payload)));
            context.RegisterAdminMenuItem("ccf.menu", Icon, FieldStore.AdminUrl, 13);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Store = null;
            return Task.CompletedTask;
        }
    }

    public class CheckoutFieldRow : FeatherData
    {
        [StringLength(40)] public string Key { get; set; } = string.Empty;
        [StringLength(120)] public string Label { get; set; } = string.Empty;
        [StringLength(20)] public string Type { get; set; } = "text";
        public bool Required { get; set; }
        public int MaxLength { get; set; } = 100;
        [StringLength(300)] public string Pattern { get; set; } = string.Empty;
        [StringLength(300)] public string Help { get; set; } = string.Empty;
        public string Options { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        [StringLength(2000)] public string ProductIds { get; set; } = string.Empty;
        public string Texts { get; set; } = string.Empty;
    }

    public sealed class FieldText
    {
        public string Label { get; set; } = string.Empty;
        public string Help { get; set; } = string.Empty;
    }

    public sealed class FieldRequest
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Type { get; set; } = "text";
        public bool Required { get; set; }
        public int MaxLength { get; set; } = 100;
        public string Pattern { get; set; } = string.Empty;
        public string Help { get; set; } = string.Empty;
        public int[] ProductIds { get; set; } = Array.Empty<int>();
        public Dictionary<string, FieldText> Texts { get; set; } = new();

        public static FieldRequest From(object? payload)
        {
            if (payload == null)
                return new FieldRequest();
            var json = payload is System.Text.Json.JsonElement element ? element.GetRawText() : System.Text.Json.JsonSerializer.Serialize(payload);
            return System.Text.Json.JsonSerializer.Deserialize<FieldRequest>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new FieldRequest();
        }
    }

    public class CheckoutBuiltIns : FeatherData
    {
        public FieldMode Email { get; set; } = FieldMode.Required;
        public FieldMode Phone { get; set; } = FieldMode.Optional;
        public FieldMode Notes { get; set; } = FieldMode.Optional;
    }

    public interface IFieldRows
    {
        Task<IReadOnlyList<CheckoutFieldRow>> FieldsAsync();
        Task<CheckoutFieldRow?> FieldAsync(int id);
        Task SaveAsync(CheckoutFieldRow row);
        Task DeleteAsync(int id);
        Task<CheckoutBuiltIns?> BuiltInsAsync();
        Task SaveAsync(CheckoutBuiltIns builtIns);
    }

    public sealed class DatabaseRows : IFieldRows
    {
        private readonly IPluginDatabase _db;

        public DatabaseRows(IPluginDatabase db) => _db = db;

        public async Task<IReadOnlyList<CheckoutFieldRow>> FieldsAsync() => await _db.GetAllAsync<CheckoutFieldRow>();
        public Task<CheckoutFieldRow?> FieldAsync(int id) => _db.GetAsync<CheckoutFieldRow>(id);
        public Task SaveAsync(CheckoutFieldRow row) => _db.SaveAsync(row);
        public Task DeleteAsync(int id) => _db.DeleteAsync<CheckoutFieldRow>(id);
        public async Task<CheckoutBuiltIns?> BuiltInsAsync() => (await _db.GetAllAsync<CheckoutBuiltIns>()).FirstOrDefault();
        public Task SaveAsync(CheckoutBuiltIns builtIns) => _db.SaveAsync(builtIns);
    }

    public sealed class FieldStore : ICheckoutFieldSource
    {
        public const string AdminUrl = "/admin/shop/checkout-fields";
        public const string EnsureMessage = "ccf.ensureField";
        public const string ProductsMessage = "ccf.setFieldProducts";
        public const int MaxFields = 20;
        private static readonly string[] Reserved = { "name", "email", "phone", "address", "city", "region", "postalcode", "notes", "gatewayid", "shippingmethodid" };

        private readonly IFieldRows _rows;
        private IReadOnlyList<CheckoutFieldRow> _all = Array.Empty<CheckoutFieldRow>();
        private IReadOnlyList<CheckoutField> _fields = Array.Empty<CheckoutField>();
        private CheckoutBuiltIns _builtIns = new();

        public FieldStore(IFieldRows rows) => _rows = rows;

        public IReadOnlyList<CheckoutField> Fields => Localized(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

        public IReadOnlyList<CheckoutField> Localized(string language)
        {
            if (_all.All(row => row.Texts.Length == 0))
                return _fields;
            return _all.Where(row => row.IsActive).Select(row =>
            {
                var field = ToField(row);
                var texts = ParseTexts(row.Texts);
                if (!texts.TryGetValue(language, out var text))
                    return field;
                var label = text.Label.Length > 0 && texts.Values.Any(entry => entry.Label == row.Label) ? text.Label : row.Label;
                var help = texts.Values.Any(entry => entry.Help == row.Help) ? text.Help : row.Help;
                return field with { Label = label, Help = help };
            }).ToList();
        }

        public static Dictionary<string, FieldText> ParseTexts(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new Dictionary<string, FieldText>();
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, FieldText>>(raw) ?? new Dictionary<string, FieldText>();
            }
            catch (System.Text.Json.JsonException)
            {
                return new Dictionary<string, FieldText>();
            }
        }

        public static string JoinTexts(Dictionary<string, FieldText>? texts)
            => texts == null || texts.Count == 0 ? string.Empty : System.Text.Json.JsonSerializer.Serialize(texts
                .Where(pair => pair.Key.Length is > 0 and <= 10 && pair.Value != null)
                .ToDictionary(pair => pair.Key.ToLowerInvariant(), pair => new FieldText { Label = Cut(pair.Value.Label, 120), Help = Cut(pair.Value.Help, 300) }));

        private static string Cut(string? value, int max)
        {
            var text = (value ?? string.Empty).Trim();
            return text.Length > max ? text[..max] : text;
        }
        public IReadOnlyList<CheckoutFieldRow> All => _all;
        public CheckoutBuiltIns BuiltIns => _builtIns;

        public FieldMode? Mode(string builtInKey) => builtInKey switch
        {
            "email" => _builtIns.Email,
            "phone" => _builtIns.Phone,
            "notes" => _builtIns.Notes,
            _ => null
        };

        public async Task ReloadAsync()
        {
            _all = (await _rows.FieldsAsync()).OrderBy(row => row.SortOrder).ThenBy(row => row.Id).ToList();
            _builtIns = await _rows.BuiltInsAsync() ?? new CheckoutBuiltIns();
            _fields = _all.Where(row => row.IsActive).Select(ToField).ToList();
        }

        public static CheckoutField ToField(CheckoutFieldRow row)
            => new(row.Key, row.Label, row.Type, row.Required, row.MaxLength, row.Pattern, row.Help, row.Type == "select" ? SplitOptions(row.Options) : null,
                ParseIds(row.ProductIds) is { Count: > 0 } ids ? ids : null);

        public static IReadOnlyList<int> ParseIds(string? raw)
            => (raw ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0).Distinct().OrderBy(id => id).ToList();

        public static string JoinIds(IEnumerable<int> ids) => string.Join(',', ParseIds(string.Join(',', ids)));

        public async Task<object?> EnsureAsync(FieldRequest request)
        {
            var key = request.Key.Trim().ToLowerInvariant();
            if (_all.FirstOrDefault(row => row.Key == key) is { } existing)
            {
                var texts = JoinTexts(request.Texts);
                if (texts.Length > 0 && texts != existing.Texts)
                {
                    existing.Texts = texts;
                    await _rows.SaveAsync(existing);
                    await ReloadAsync();
                }
                return existing.Key;
            }

            var problem = await SaveAsync(new CheckoutFieldRow
            {
                Key = key,
                Label = request.Label,
                Type = request.Type,
                Required = request.Required,
                MaxLength = request.MaxLength,
                Pattern = request.Pattern,
                Help = request.Help,
                ProductIds = JoinIds(request.ProductIds),
                Texts = JoinTexts(request.Texts),
                SortOrder = _all.Count
            });
            return problem ?? key;
        }

        public async Task<object?> SetProductsAsync(FieldRequest request)
        {
            var key = request.Key.Trim().ToLowerInvariant();
            if (_all.FirstOrDefault(row => row.Key == key) is not { } row)
                return "ccf.error.missing";
            var ids = JoinIds(request.ProductIds);
            if (row.ProductIds != ids)
            {
                row.ProductIds = ids;
                await _rows.SaveAsync(row);
                await ReloadAsync();
            }
            return key;
        }

        public static IReadOnlyList<string> SplitOptions(string options)
            => options.Split('\n').Select(option => option.Trim()).Where(option => option.Length > 0).Distinct().Take(50).ToList();

        public string? Problem(CheckoutFieldRow row)
        {
            row.Key = row.Key.Trim().ToLowerInvariant();
            row.Label = row.Label.Trim();
            row.Pattern = row.Pattern.Trim();
            row.Help = row.Help.Trim();
            row.Options = string.Join('\n', SplitOptions(row.Options));
            row.ProductIds = JoinIds(ParseIds(row.ProductIds));

            if (!CheckoutLayout.ValidKey(row.Key) || Reserved.Contains(row.Key))
                return "ccf.error.key";
            if (_all.Any(other => other.Key == row.Key && other.Id != row.Id))
                return "ccf.error.keyTaken";
            if (row.Label.Length is 0 or > 120)
                return "ccf.error.label";
            if (!CheckoutLayout.Types.Contains(row.Type))
                return "ccf.error.type";
            if (row.MaxLength is < 1 or > 1000)
                return "ccf.error.maxLength";
            if (row.Type == "select" && row.Options.Length == 0)
                return "ccf.error.options";
            if (row.Pattern.Length > 0)
            {
                try
                {
                    _ = new System.Text.RegularExpressions.Regex(row.Pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(200));
                }
                catch (ArgumentException)
                {
                    return "ccf.error.pattern";
                }
            }
            if (row.Id == 0 && _all.Count >= MaxFields)
                return "ccf.error.tooMany";
            return null;
        }

        public async Task<string?> SaveAsync(CheckoutFieldRow row)
        {
            if (Problem(row) is { } problem)
                return problem;
            await _rows.SaveAsync(row);
            await ReloadAsync();
            return null;
        }

        public async Task DeleteAsync(int id)
        {
            await _rows.DeleteAsync(id);
            await ReloadAsync();
        }

        public async Task SaveBuiltInsAsync(FieldMode email, FieldMode phone, FieldMode notes)
        {
            var row = await _rows.BuiltInsAsync() ?? new CheckoutBuiltIns();
            row.Email = Enum.IsDefined(email) ? email : FieldMode.Required;
            row.Phone = Enum.IsDefined(phone) ? phone : FieldMode.Optional;
            row.Notes = notes == FieldMode.Required || !Enum.IsDefined(notes) ? FieldMode.Optional : notes;
            await _rows.SaveAsync(row);
            await ReloadAsync();
        }
    }
}
