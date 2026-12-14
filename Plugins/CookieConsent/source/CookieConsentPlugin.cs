using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace CookieConsent
{
    public class CookieConsentPlugin : IPlugin
    {
        public string Name => "CookieConsent";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CookieConsentPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "cookieconsent.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<CookieConsentSettings>("cookieconsent.settings.title");
            context.Filters.Add<string>(FilterKeys.PageFooter, footer => Inject(context, footer), 100);
            context.Logger.Log("CookieConsent: public pages show a consent banner, and opt-in scripts wait for the visitor.");
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;

        private static string Inject(IPluginContext context, string footer)
        {
            var settings = context.Settings.Get<CookieConsentSettings>();
            var translator = context.Translations;
            var text = new CookieConsentText(
                Pick(settings.Message, translator["cookieconsent.message"]),
                translator["cookieconsent.policy"],
                translator["cookieconsent.accept"],
                translator["cookieconsent.decline"],
                translator["cookieconsent.manage"],
                translator["cookieconsent.label"],
                translator.IsRightToLeft);

            return CookieConsentRules.Inject(footer, settings, text);
        }

        private static string Pick(string configured, string fallback) => string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
    }
}
