using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace Maintenance
{
    public class MaintenancePlugin : IPlugin
    {
        public string Name => "Maintenance";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MaintenancePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "maintenance.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<MaintenanceSettings>("maintenance.settings.title");
            context.UseMiddleware((http, next) => HoldAsync(context, http, next), -100);
            context.Logger.Log("Maintenance: visitors see the holding page while maintenance mode is on.");
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;

        private static async Task HoldAsync(IPluginContext context, HttpContext http, Func<Task> next)
        {
            var settings = context.Settings.Get<MaintenanceSettings>();
            var remote = http.Connection.RemoteIpAddress?.ToString();
            if (!MaintenanceRules.ShouldBlock(settings, http.Request.Path.Value ?? "/", http.User.IsInRole("Admin"), remote))
            {
                await next();
                return;
            }

            var translator = context.Translations;
            var text = new MaintenanceText(
                Pick(settings.PageTitle, translator["maintenance.page.title"]),
                Pick(settings.Message, translator["maintenance.page.message"]),
                settings.ExpectedBack.Trim(),
                translator.Culture.TwoLetterISOLanguageName,
                translator.IsRightToLeft);

            http.Response.StatusCode = MaintenanceRules.StatusCode(settings);
            http.Response.ContentType = "text/html; charset=utf-8";
            http.Response.Headers["Cache-Control"] = "no-store";
            http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            if (settings.SendServiceUnavailable)
            {
                http.Response.Headers["Retry-After"] = "3600";
            }

            await http.Response.WriteAsync(MaintenanceRules.Page(text));
        }

        private static string Pick(string configured, string fallback) => string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
    }
}
