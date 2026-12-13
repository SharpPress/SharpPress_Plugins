using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace TranslationMap.Pages
{
    public class AdminTranslationsModel : PageModel
    {
        private readonly IUserService _users;

        public AdminTranslationsModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => TranslationPlugin.Context!.Translations;
        private IPluginDatabase Db => TranslationPlugin.Context!.Database;

        public IReadOnlyList<Post> Posts { get; private set; } = Array.Empty<Post>();
        public IReadOnlyDictionary<int, TranslationLink> Links { get; private set; } = new Dictionary<int, TranslationLink>();

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int postId, string language, int originalId)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await LoadAsync();
            var problem = TranslationRules.Validate(postId, language?.Trim() ?? string.Empty, originalId, Links);
            if (problem != null)
            {
                FlashError = T[problem];
                return RedirectToPage();
            }

            var link = Links.TryGetValue(postId, out var existing) ? existing : new TranslationLink { PostId = postId };
            link.Language = language?.Trim() ?? string.Empty;
            link.OriginalPostId = originalId;
            await Db.SaveAsync(link);
            Flash = T["translations.admin.saved"];
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Posts = (await TranslationPlugin.Context!.ServiceProvider.GetRequiredService<IPostService>().GetAllPostsAsync())
                .Where(post => post.Status == PostStatus.Published)
                .OrderBy(post => post.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            Links = (await Db.GetAllAsync<TranslationLink>()).ToDictionary(link => link.PostId);
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
