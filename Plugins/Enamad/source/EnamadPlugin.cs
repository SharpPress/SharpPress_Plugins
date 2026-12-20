using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace Enamad
{
    public class EnamadPlugin : IPlugin
    {
        public string Name => "Enamad";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(EnamadPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "enamad.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<EnamadSettings>("enamad.settings.title");
            context.Filters.Add<string>(FilterKeys.PageFooterBadges, badges => EnamadRules.Add(badges, context.Settings.Get<EnamadSettings>(), context.Translations["enamad.label"]), 50);

            var settings = context.Settings.Get<EnamadSettings>();
            if (settings.Enabled && EnamadRules.Parse(settings.Code) is null)
            {
                context.Logger.LogWarning("Enamad: the seal is not shown because the code in the settings has no Enamad seal link. Paste the code from the Enamad panel.");
            }
            else
            {
                context.Logger.Log("Enamad: the Enamad seal is shown in the footer.");
            }

            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
