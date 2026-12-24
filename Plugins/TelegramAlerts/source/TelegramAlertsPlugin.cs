using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace TelegramAlerts
{
    public class TelegramAlertsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M21 4L3 11l6 2.500L18 7l-7 8 7 5z\"/><path d=\"M9 13.500V20l3-3\"/></svg>";

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        public static IPluginContext? Context { get; private set; }
        public static AlertQueue? Queue { get; private set; }
        public static TelegramClient? Client { get; private set; }

        public string Name => "Telegram Alerts";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(TelegramAlertsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "telegramalerts.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<TelegramMessage>();
                await context.Database.CreateIndexAsync<TelegramMessage>(nameof(TelegramMessage.State));
            });
            context.Settings.Expose<TelegramSettings>("telegramalerts.settings.title");
            context.Settings.Setup(nameof(TelegramSettings.BotToken), nameof(TelegramSettings.ChatIds));

            var client = new TelegramClient(Http);
            var queue = new AlertQueue(context.Database, context.Translations, () => context.Settings.Get<TelegramSettings>(), client, () => DateTime.UtcNow, message => context.Logger.LogWarning(message));
            Client = client;
            Queue = queue;
            context.Plugins.Handle("site.alert", async payload =>
            {
                if (await queue.AddAsync(SiteAlert.From(payload)) > 0)
                    _ = Task.Run(() => queue.SendAsync(context.PluginStopping));
                return null;
            });
            context.Scheduler.Every("telegram-send", TimeSpan.FromSeconds(30), queue.SendAsync);
            context.Scheduler.DailyAt("telegram-clean", new TimeOnly(3, 40), _ => queue.CleanAsync());
            context.RegisterAdminMenuItem("telegramalerts.menu", Icon, "/admin/telegram-alerts", 45);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Queue = null;
            Client = null;
            return Task.CompletedTask;
        }
    }
}
