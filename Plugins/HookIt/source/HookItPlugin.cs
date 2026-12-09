using System.Reflection;
using HookIt.Events;
using HookIt.Models;
using HookIt.Services;
using SharpPress.Events;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace HookIt
{
    public class HookItPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\"><path d=\"M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71\"/><path d=\"M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71\"/></svg>";

        public string Name => "HookIt";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(HookItPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "hookit.description";

        public static IPluginContext? Context { get; private set; }
        public static WebhookDeliveryService? Delivery { get; private set; }

        public static IReadOnlyList<Type> EventTypes => typeof(BaseEvent).Assembly.GetTypes()
            .Append(typeof(TestWebhookEvent))
            .Where(type => type.IsClass && !type.IsAbstract && type.IsSubclassOf(typeof(BaseEvent)))
            .OrderBy(type => type.Name)
            .ToList();

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            Delivery = new WebhookDeliveryService(context.Database, context.Logger);

            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<WebhookConfig>();
                await context.Database.CreateTableAsync<WebhookDeliveryLog>();
            });

            var subscribe = typeof(HookItPlugin).GetMethod(nameof(Subscribe), BindingFlags.NonPublic | BindingFlags.Static)!;
            foreach (var eventType in EventTypes)
                subscribe.MakeGenericMethod(eventType).Invoke(null, new object[] { context });

            context.RegisterAdminMenuItem("hookit.menu", Icon, "/admin/webhooks", 5);
            context.Logger.Log($"HookIt: listening to {EventTypes.Count} event types.");
        }

        private static void Subscribe<T>(IPluginContext context) where T : BaseEvent
            => context.Events.On<T>(async eventData =>
            {
                var name = typeof(T).Name;
                var hooks = await context.Database.WhereAsync<WebhookConfig>(hook => hook.EventTypeName == name && hook.IsEnabled);
                await Task.WhenAll(hooks.Select(hook => Delivery!.DeliverAsync(hook, eventData)));
            });

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Delivery?.Dispose();
            Delivery = null;
            Context = null;
            return Task.CompletedTask;
        }
    }
}
