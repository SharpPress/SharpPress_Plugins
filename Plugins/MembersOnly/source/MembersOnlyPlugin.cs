using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

[assembly: PluginApiVersion(2)]

namespace MembersOnly
{
    public class MembersOnlySettings
    {
        [Display(Name = "membersonly.settings.message", Description = "membersonly.settings.messageHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(1000)]
        public string Message { get; set; } = string.Empty;

        [Display(Name = "membersonly.settings.register", Description = "membersonly.settings.registerHelp")]
        public bool ShowRegister { get; set; } = true;
    }

    public class MembersOnlyPlugin : IPlugin
    {
        public const string SignedInKey = "membersonly.signedin";
        public const string RolesKey = "membersonly.roles";
        public const string ProductsKey = "membersonly.products";
        private const string Api = "/api/posts/";

        public string Name => "Members Only";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MembersOnlyPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "membersonly.description";

        public Task OnLoadAsync(IPluginContext context)
        {
            context.Settings.Expose<MembersOnlySettings>("membersonly.settings.title");
            context.PostMeta.RegisterField(SignedInKey, "membersonly.field.signedIn", MetaFieldType.Checkbox, "membersonly.field.signedInHelp");
            context.PostMeta.RegisterField(RolesKey, "membersonly.field.roles", MetaFieldType.Text, "membersonly.field.rolesHelp");
            context.PostMeta.RegisterField(ProductsKey, "membersonly.field.products", MetaFieldType.Text, "membersonly.field.productsHelp");

            var accessor = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var guard = new PostGuard(
                () => LocksAsync(context),
                id => PostAsync(context, id),
                context.Translations,
                () => context.Settings.Get<MembersOnlySettings>(),
                (username, products) => context.Plugins.CallAsync<bool>("digishop.bought", new { username, products }),
                async products => await context.Plugins.CallAsync<List<ProductLink>>("digishop.products", new { products }) ?? new List<ProductLink>(),
                message => context.Logger.LogError(message));

            context.Filters.Add<string>(FilterKeys.PostContentRender, html => guard.ContentAsync(accessor.HttpContext, html).GetAwaiter().GetResult(), -10000);
            context.Plugins.Handle("membersonly.lockedPosts", async _ => (await LocksAsync(context)).Keys.ToArray());
            context.UseMiddleware((http, next) => ApiAsync(context, guard, http, next), -50);
            return Task.CompletedTask;
        }

        private static async Task<IReadOnlyDictionary<int, Gate>> LocksAsync(IPluginContext context)
        {
            var meta = context.ServiceProvider.GetRequiredService<IPostMetaService>();
            var signedIn = await meta.GetForKeyAsync(SignedInKey);
            var roles = await meta.GetForKeyAsync(RolesKey);
            var products = await meta.GetForKeyAsync(ProductsKey);
            var gates = new Dictionary<int, Gate>();
            foreach (var post in signedIn.Keys.Concat(roles.Keys).Concat(products.Keys).Distinct())
            {
                if (Gate.FromMeta(signedIn.GetValueOrDefault(post), roles.GetValueOrDefault(post), products.GetValueOrDefault(post)) is { } gate)
                    gates[post] = gate;
            }

            return gates;
        }

        private static async Task<Post?> PostAsync(IPluginContext context, int id)
        {
            using var scope = context.ScopeFactory.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IPostService>().GetPostByIdAsync(id);
        }

        private static async Task ApiAsync(IPluginContext context, PostGuard guard, HttpContext http, Func<Task> next)
        {
            var path = http.Request.Path.Value ?? string.Empty;
            if (!path.StartsWith(Api, StringComparison.OrdinalIgnoreCase) || path.Length <= Api.Length || path.IndexOf('/', Api.Length) >= 0)
            {
                await next();
                return;
            }

            var post = await http.RequestServices.GetRequiredService<IPostService>().GetPostBySlugAsync(path[Api.Length..]);
            if (post == null || post.Status != PostStatus.Published || !string.IsNullOrEmpty(post.Password))
            {
                await next();
                return;
            }

            var content = await guard.PlainAsync(http, post);
            if (content == post.Content)
            {
                await next();
                return;
            }

            await http.Response.WriteAsJsonAsync(new { post.Id, post.Title, post.Slug, Content = content, post.Excerpt, post.AuthorUsername, post.PublishedAt, post.Type });
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
