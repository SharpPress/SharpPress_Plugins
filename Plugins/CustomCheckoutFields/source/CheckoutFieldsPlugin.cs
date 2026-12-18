using System.ComponentModel.DataAnnotations;
using DigiShop.Extensions;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.6.6")]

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
            var store = new FieldStore(new DatabaseRows(context.Database));
            await store.ReloadAsync();
            Store = store;
            context.Plugins.Provide<ICheckoutFieldSource>(store);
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
        public const int MaxFields = 20;
        private static readonly string[] Reserved = { "name", "email", "phone", "address", "city", "region", "postalcode", "notes", "gatewayid", "shippingmethodid" };

        private readonly IFieldRows _rows;
        private IReadOnlyList<CheckoutFieldRow> _all = Array.Empty<CheckoutFieldRow>();
        private IReadOnlyList<CheckoutField> _fields = Array.Empty<CheckoutField>();
        private CheckoutBuiltIns _builtIns = new();

        public FieldStore(IFieldRows rows) => _rows = rows;

        public IReadOnlyList<CheckoutField> Fields => _fields;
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
            => new(row.Key, row.Label, row.Type, row.Required, row.MaxLength, row.Pattern, row.Help, row.Type == "select" ? SplitOptions(row.Options) : null);

        public static IReadOnlyList<string> SplitOptions(string options)
            => options.Split('\n').Select(option => option.Trim()).Where(option => option.Length > 0).Distinct().Take(50).ToList();

        public string? Problem(CheckoutFieldRow row)
        {
            row.Key = row.Key.Trim().ToLowerInvariant();
            row.Label = row.Label.Trim();
            row.Pattern = row.Pattern.Trim();
            row.Help = row.Help.Trim();
            row.Options = string.Join('\n', SplitOptions(row.Options));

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
