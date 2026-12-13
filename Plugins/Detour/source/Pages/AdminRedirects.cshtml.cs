using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace Detour.Pages
{
    public class AdminRedirectsModel : PageModel
    {
        public const string CustomChoice = "custom";

        private readonly IUserService _users;
        private readonly IPostService _posts;

        public AdminRedirectsModel(IUserService users, IPostService posts)
        {
            _users = users;
            _posts = posts;
        }

        public ITranslator T => DetourPlugin.Context!.Translations;

        public IReadOnlyList<Redirect> Redirects { get; private set; } = Array.Empty<Redirect>();

        public IReadOnlyList<PageChoice> Choices { get; private set; } = Array.Empty<PageChoice>();

        public sealed record PageChoice(string Path, string Title);

        [BindProperty]
        public string SourceChoice { get; set; } = string.Empty;

        [BindProperty]
        public string CustomSource { get; set; } = string.Empty;

        [BindProperty]
        public string TargetChoice { get; set; } = string.Empty;

        [BindProperty]
        public string CustomTarget { get; set; } = string.Empty;

        [BindProperty]
        public int StatusCode { get; set; } = 301;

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

        public async Task<IActionResult> OnPostAddAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var source = SourceChoice == CustomChoice ? CustomSource : SourceChoice;
            if (string.IsNullOrWhiteSpace(source))
            {
                FlashError = T["detour.error.chooseFrom"];
                return RedirectToPage();
            }

            var target = TargetChoice == CustomChoice ? CustomTarget : TargetChoice;
            if (string.IsNullOrWhiteSpace(target))
            {
                FlashError = T["detour.error.choose"];
                return RedirectToPage();
            }

            var problem = DetourRules.Validate(source, target, StatusCode);
            if (problem != null)
            {
                FlashError = T[problem];
                return RedirectToPage();
            }

            await DetourPlugin.Store!.SaveAsync(source.Trim(), target.Trim(), StatusCode, automatic: false);
            Flash = T["detour.admin.saved"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (await DetourPlugin.Store!.DeleteAsync(id))
                Flash = T["detour.admin.deleted"];
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Redirects = await DetourPlugin.Store!.AllAsync();

            var pattern = DetourPlugin.Context!.Settings.Get<DetourSettings>().PostPattern;
            Choices = (await _posts.GetPublishedPostsAsync())
                .OrderBy(post => post.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(post => new PageChoice(DetourRules.PostPath(post, pattern), string.IsNullOrWhiteSpace(post.Title) ? post.Slug : post.Title))
                .ToList();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
