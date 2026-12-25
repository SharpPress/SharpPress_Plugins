using DigiShop.Extensions;
using DigiShop.Payments;
using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.9.6")]

namespace DonationGoals
{
    public class DonationGoalsPlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M12 20s-7.500-4.600-7.500-10A4.200 4.200 0 0 1 12 7.500 4.200 4.200 0 0 1 19.500 10c0 5.400-7.500 10-7.500 10z\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static DonationService? Donations { get; private set; }

        public string Name => "Donation Goals";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(DonationGoalsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "donationgoals.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<DonationGoal>();
                await context.Database.CreateTableAsync<DonationEntry>();
                await context.Database.CreateIndexAsync<DonationGoal>(nameof(DonationGoal.Slug), unique: true);
                await context.Database.CreateIndexAsync<DonationEntry>(nameof(DonationEntry.GoalId));
                await context.Database.CreateIndexAsync<DonationEntry>(nameof(DonationEntry.OrderNumber));
            });

            var donations = new DonationService(context.Database, context.Translations, () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow);
            await donations.LoadAsync();
            Donations = donations;
            context.Plugins.Provide<IOpenPrices>(donations, "donation-goals");
            context.Plugins.Provide<ICreditProducts>(donations, "donation-goals");
            context.Plugins.Provide<ICheckoutFieldSource>(donations, "donation-goals");
            new DonationPages(context, donations).Map();
            context.Templates.OnApply(template => donations.ImportAsync(template.Data));

            context.Events.On<DigiShop.OrderStatusChangedEvent>(changed => donations.OrderChangedAsync(changed.Number));
            context.Events.On<UserDeletedEvent>(deleted => donations.ForgetAsync(deleted.User.Username));
            context.Filters.Add<List<string>>(FilterKeys.SitemapUrls, list =>
            {
                var open = donations.Goals.Where(goal => goal.IsOpen).ToList();
                if (open.Count > 0)
                    list.Add(DonationService.Url);
                list.AddRange(open.Select(DonationService.UrlOf));
                return list;
            });
            context.RegisterAdminMenuItem("donationgoals.menu", Icon, "/admin/shop/donations", 21);
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Donations = null;
            return Task.CompletedTask;
        }
    }
}
