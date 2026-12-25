using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace GiftCards
{
    public class GiftCardsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"8\" width=\"18\" height=\"12\" rx=\"2\"/><path d=\"M3 13h18M12 8v12M12 8c-2-5-7-3.500-5 0M12 8c2-5 7-3.500 5 0\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static GiftCardService? Cards { get; private set; }

        public string Name => "Gift Cards";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(GiftCardsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "giftcards.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<GiftCard>();
                await context.Database.CreateTableAsync<GiftCardProduct>();
                await context.Database.CreateTableAsync<GiftCardEntry>();
                await context.Database.CreateIndexAsync<GiftCard>(nameof(GiftCard.Code), unique: true);
                await context.Database.CreateIndexAsync<GiftCard>(nameof(GiftCard.OrderNumber));
                await context.Database.CreateIndexAsync<GiftCardProduct>(nameof(GiftCardProduct.ProductId), unique: true);
                await context.Database.CreateIndexAsync<GiftCardEntry>(nameof(GiftCardEntry.Account));
                await context.Database.CreateIndexAsync<GiftCardEntry>(nameof(GiftCardEntry.OrderNumber));
            });

            var cards = new GiftCardService(context.Database, context.Translations, () => context.Plugins.Get<IShop>(), async (to, subject, body) =>
            {
                try
                {
                    if (context.ServiceProvider.GetService<IEmailService>() is { } email)
                        await email.SendAsync(to, subject, body, true).WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    context.Logger.LogWarning($"Gift Cards: the email with the codes was not sent. The codes are on the order page. {ex.Message}");
                }
            }, () => DateTime.UtcNow);
            Cards = cards;
            context.Templates.OnApply(template => cards.ImportAsync(template.Data));
            context.Plugins.Provide<ICreditSource>(cards, cards.Key);
            context.Events.On<OrderStatusChangedEvent>(changed => cards.StatusChangedAsync(changed.Number, changed.Status));
            context.RegisterAdminMenuItem("giftcards.menu", Icon, "/admin/shop/gift-cards", 17);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Cards = null;
            return Task.CompletedTask;
        }
    }
}
