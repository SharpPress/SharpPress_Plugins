using System.Net;
using SharpPress.Events;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace FormBuilder
{
    public class FormBuilderPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"4\" y=\"3\" width=\"16\" height=\"18\" rx=\"2\"/><path d=\"M8 8h8M8 12h8M8 16h4\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static FormService? Service { get; private set; }

        public string Name => "Form Builder";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(FormBuilderPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "formbuilder.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<BuiltForm>();
                await context.Database.CreateTableAsync<BuiltFormEntry>();
                await context.Database.CreateTableAsync<BuiltFormFile>();
                await context.Database.CreateIndexAsync<BuiltForm>(nameof(BuiltForm.Slug), unique: true);
                await context.Database.CreateIndexAsync<BuiltFormEntry>(nameof(BuiltFormEntry.FormId));
                await context.Database.CreateIndexAsync<BuiltFormEntry>(nameof(BuiltFormEntry.IsRead));
                await context.Database.CreateIndexAsync<BuiltFormFile>(nameof(BuiltFormFile.EntryId));
            });
            context.Settings.Expose<FormBuilderSettings>("formbuilder.menu");

            var forms = new FormService(context.Database, () => context.Settings.Get<FormBuilderSettings>(), Path.Combine(context.DataDirectory, "uploads"), () => DateTime.UtcNow);
            await forms.LoadAsync();
            Service = forms;
            new FormPages(context, forms, new SendLimit(() => DateTime.UtcNow)).Map();

            context.Templates.OnApply(template => forms.ImportAsync(template.Data));
            context.Events.On<UserDeletedEvent>(deleted => forms.ForgetAsync(deleted.User.Username));
            context.Scheduler.DailyAt("form-clean", new TimeOnly(4, 5), _ => forms.CleanAsync());
            context.RegisterAdminMenuItem("formbuilder.menu", Icon, "/admin/forms", 16);
            context.RegisterDashboardWidget("formbuilder.menu", async () => $"<p><a href=\"/admin/forms\">{WebUtility.HtmlEncode(context.Translations.Get("formbuilder.dashboard", new { count = (await forms.UnreadAsync()).Count }))}</a></p>", 26);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            return Task.CompletedTask;
        }
    }
}
