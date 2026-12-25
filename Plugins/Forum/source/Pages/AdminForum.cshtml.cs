using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace Forum.Pages
{
    public class AdminForumModel : PageModel
    {
        private readonly IUserService _users;

        public AdminForumModel(IUserService users) => _users = users;

        public ITranslator T => ForumPlugin.Context!.Translations;
        public ForumService Forum => ForumPlugin.Service!;
        public IReadOnlyList<ForumBoard> Boards { get; private set; } = Array.Empty<ForumBoard>();
        public ForumBoard Editing { get; private set; } = new();
        public int OpenWork { get; private set; }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<User?> AdminAsync()
            => ForumPlugin.Service != null && await _users.GetUserAsync(User) is { } user && user.HasRole(UserRole.Admin) ? user : null;

        private async Task LoadAsync(User admin)
        {
            Boards = await Forum.BoardsAsync(admin);
            OpenWork = await Forum.OpenWorkAsync();
        }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            await LoadAsync(admin);
            Editing = Boards.FirstOrDefault(board => board.Id == id) ?? new ForumBoard { SortOrder = Boards.Count > 0 ? Boards.Max(board => board.SortOrder) + 1 : 1 };
            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int id, string? name, string? slug, string? description, string? section, BoardAccess reading, bool staffTopics, int order)
        {
            if (await AdminAsync() is not { } admin)
                return RedirectToPage("/Login");
            await LoadAsync(admin);
            var old = Boards.FirstOrDefault(board => board.Id == id);
            Editing = new ForumBoard
            {
                Id = old?.Id ?? 0,
                Topics = old?.Topics ?? 0,
                Posts = old?.Posts ?? 0,
                LastTopicId = old?.LastTopicId ?? 0,
                Name = name ?? string.Empty,
                Slug = slug ?? string.Empty,
                Description = description is { Length: > 300 } ? description[..300] : description ?? string.Empty,
                Section = section is { Length: > 120 } ? section[..120] : section ?? string.Empty,
                Reading = Enum.IsDefined(reading) ? reading : BoardAccess.Staff,
                StaffTopics = staffTopics,
                SortOrder = order
            };
            if (await Forum.SaveBoardAsync(Editing) is { } problem)
            {
                ModelState.AddModelError(string.Empty, T["forum.admin.problem." + problem]);
                return Page();
            }

            Flash = T["forum.admin.saved"];
            return RedirectToPage(new { id = (int?)null });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (await AdminAsync() == null)
                return RedirectToPage("/Login");
            if (await Forum.DeleteBoardAsync(id))
                Flash = T["forum.admin.deleted"];
            else
                FlashError = T["forum.admin.notEmpty"];
            return RedirectToPage(new { id = (int?)null });
        }
    }
}
