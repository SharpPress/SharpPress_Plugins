using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.7.6")]
[assembly: PluginDependency("Custom Checkout Fields", MinVersion = "1.1.0")]

namespace RankRun
{
    public class RankRunPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M4 17l5-5 4 4 7-8\"/><path d=\"M14 8h6v6\"/><path d=\"M4 21h16\"/></svg>";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        public static IPluginContext? Context { get; private set; }
        public static RankService? Service { get; private set; }
        public static RankEditor? Editor { get; private set; }

        public string Name => "RankRun";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(RankRunPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "rankrun.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<RankProduct>();
                await context.Database.CreateTableAsync<RankDelivery>();
                await context.Database.CreateIndexAsync<RankProduct>(nameof(RankProduct.ProductId));
                await context.Database.CreateIndexAsync<RankDelivery>(nameof(RankDelivery.OrderNumber));
            });
            context.Settings.Expose<RankRunSettings>("rankrun.settings.title");

            var client = new PufferlandClient(Http, () => context.Settings.Get<RankRunSettings>());
            var service = new RankService(new DatabaseRows(context.Database), client, () => context.Plugins.Get<IShop>(), context.Translations,
                () => DateTime.UtcNow, message => context.Logger.Log(message),
                ids => context.Plugins.CallAsync("ccf.setFieldProducts", new { key = RankService.PlayerKey, productIds = ids }));
            var editor = new RankEditor(service, context.Translations, () => DateTime.UtcNow);
            Service = service;
            Editor = editor;

            var ranked = (await new DatabaseRows(context.Database).ProductsAsync()).Where(item => item.Commands.Length > 0).Select(item => item.ProductId).ToArray();
            var ensured = await context.Plugins.CallAsync("ccf.ensureField", new
            {
                key = RankService.PlayerKey,
                label = context.Translations["rankrun.field.label"],
                type = "text",
                required = true,
                maxLength = 16,
                pattern = "[A-Za-z0-9_]{3,16}",
                help = context.Translations["rankrun.field.help"],
                productIds = ranked
            });
            if (ensured is string answer && answer != RankService.PlayerKey)
                context.Logger.LogWarning($"RankRun: the player field could not be added to checkout: {answer}");
            await service.SyncFieldAsync();

            context.Plugins.Provide<IProductEditorSection>(editor, editor.Key);
            context.Plugins.Provide<IOrderSection>(service);
            context.Events.On<OrderStatusChangedEvent>(changed => service.StatusChangedAsync(changed.Number, changed.Status));
            context.Scheduler.Every("rankrun:deliver", RankService.RetryEvery, service.RunDueAsync);
            context.RegisterAdminMenuItem("rankrun.menu", Icon, "/admin/shop/rankrun", 15);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Service = null;
            Editor = null;
            return Task.CompletedTask;
        }
    }
}
