using SharpPress.Events;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace ImageOptimizer
{
    public class ImageOptimizerPlugin : IPlugin
    {
        public string Name => "ImageOptimizer";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(ImageOptimizerPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "imageoptimizer.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<ImageOptimizerSettings>("imageoptimizer.settings.title");
            context.Events.On<MediaUploadingEvent>(uploading => Optimize(context, uploading));
            context.Filters.Add<string>(FilterKeys.PostContentRender, html =>
            {
                var settings = context.Settings.Get<ImageOptimizerSettings>();
                return settings.Enabled && settings.AddLazyLoading ? ImageOptimizerRules.AddLazyLoading(html) : html;
            }, 60);
            context.Logger.Log("ImageOptimizer: new JPEG and PNG uploads are converted to WebP, and post images load lazily.");
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;

        private static void Optimize(IPluginContext context, MediaUploadingEvent uploading)
        {
            var settings = context.Settings.Get<ImageOptimizerSettings>();
            var extension = Path.GetExtension(uploading.FileName);
            if (!settings.Enabled || !settings.ConvertToWebp || !ImageOptimizerRules.CanConvert(extension))
            {
                return;
            }

            byte[] original;
            using (var buffer = new MemoryStream())
            {
                uploading.Content.CopyTo(buffer);
                original = buffer.ToArray();
            }

            var fileName = uploading.FileName;
            uploading.Content = new MemoryStream(original);
            try
            {
                var webp = ImageOptimizerRules.ToWebp(original, extension, settings.Quality, settings.MaxDimension);
                if (webp is null)
                {
                    return;
                }

                uploading.Content = new MemoryStream(webp);
                uploading.FileName = Path.ChangeExtension(fileName, ".webp");
                uploading.ContentType = "image/webp";
                context.Logger.Log($"ImageOptimizer: {fileName} converted to WebP, {original.Length} to {webp.Length} bytes.");
            }
            catch (Exception error)
            {
                context.Logger.LogWarning($"ImageOptimizer: {fileName} was kept as uploaded. {error.Message}");
            }
        }
    }
}
