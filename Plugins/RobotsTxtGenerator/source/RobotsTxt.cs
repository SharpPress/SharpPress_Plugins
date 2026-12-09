using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace RobotsTxt
{
    public class RobotsTxtPlugin : IPlugin
    {
        public string Name => "Robots Txt Generator";
        public string? Description => "robots.description";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(RobotsTxtPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.MapGet("/robots.txt", async (HttpContext http) =>
            {
                http.Response.ContentType = "text/plain";
                await http.Response.WriteAsync($"User-agent: *\nAllow: /\n\nSitemap: {http.Request.Scheme}://{http.Request.Host.Value}/sitemap.xml\n");
            });

            context.Logger.Log("Robots Txt Generator: /robots.txt is ready.");
            return Task.CompletedTask;
        }

        public Task OnUnloadAsync() => Task.CompletedTask;
        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
    }
}
