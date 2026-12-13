using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace ReadingTime
{
    public class ReadingTimePlugin : IPlugin
    {
        public static IPluginContext? Context { get; private set; }

        public string Name => "ReadingTime";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ReadingTimePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "readingtime.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            context.Settings.Expose<ReadingTimeSettings>("readingtime.settings.title");

            context.Filters.Add<string>(SharpPress.Services.FilterKeys.PostContentRender, html =>
            {
                var settings = context.Settings.Get<ReadingTimeSettings>();
                return ReadingTimeRules.Apply(
                    html,
                    settings,
                    context.Translations["readingtime.minutes"],
                    context.Translations["readingtime.contents"]);
            }, 50);

            context.Logger.Log("ReadingTime: posts show their reading time and contents automatically.");
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }
    }
}
