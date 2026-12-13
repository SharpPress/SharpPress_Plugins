using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Replies.Pages
{
    public class AdminRepliesModel : PageModel
    {
        private readonly IUserService _users;

        public AdminRepliesModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => RepliesPlugin.Context!.Translations;
        private IPluginDatabase Db => RepliesPlugin.Context!.Database;

        public IReadOnlyList<(Comment Comment, string PostTitle, string PostSlug)> Items { get; private set; } = Array.Empty<(Comment, string, string)>();
        public string Filter { get; private set; } = "pending";
        public int PendingCount { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        public async Task<IActionResult> OnGetAsync(string? status)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Filter = status is "approved" or "spam" or "all" ? status : "pending";
            var all = await Db.GetAllAsync<Comment>();
            PendingCount = all.Count(comment => comment.Status == CommentStatus.Pending);

            var posts = (await RepliesPlugin.Context!.ServiceProvider.GetRequiredService<IPostService>().GetAllPostsAsync()).ToDictionary(post => post.Id);
            Items = all
                .Where(comment => Filter == "all" || comment.Status.ToString().Equals(Filter, StringComparison.OrdinalIgnoreCase) || (Filter == "approved" && comment.Status == CommentStatus.Approved))
                .OrderByDescending(comment => comment.CreatedAt)
                .Select(comment => (comment, posts.TryGetValue(comment.PostId, out var post) ? post.Title : string.Empty, posts.TryGetValue(comment.PostId, out var found) ? found.Slug : string.Empty))
                .ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostSetAsync(int id, string status, string? filter)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var target = status switch
            {
                "approve" => CommentStatus.Approved,
                "spam" => CommentStatus.Spam,
                _ => CommentStatus.Pending
            };
            var comment = await Db.GetAsync<Comment>(id);
            if (comment != null)
            {
                comment.Status = target;
                await Db.SaveAsync(comment);
                TempData["Flash"] = T["replies.admin.saved"];
            }

            return RedirectToPage(new { status = filter });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id, string? filter)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            foreach (var reply in await Db.WhereAsync<Comment>(comment => comment.ParentId == id))
                await Db.DeleteAsync<Comment>(reply.Id);
            await Db.DeleteAsync<Comment>(id);
            TempData["Flash"] = T["replies.admin.deleted"];
            return RedirectToPage(new { status = filter });
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
