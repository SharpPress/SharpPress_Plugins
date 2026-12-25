using System.Globalization;
using DigiShop.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace DonationGoals.Pages
{
    public class AdminDonationsModel : PageModel
    {
        public const int MaxRows = 300;

        private readonly IUserService _users;

        public AdminDonationsModel(IUserService users) => _users = users;

        public ITranslator T => DonationGoalsPlugin.Context!.Translations;
        public DonationService Donations => DonationGoalsPlugin.Donations!;
        public DonationGoal? Editing { get; private set; }
        public IReadOnlyList<DonationEntry> Rows { get; private set; } = Array.Empty<DonationEntry>();

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
            => DonationGoalsPlugin.Donations != null && await _users.GetUserAsync(User) is { } user && user.HasRole(UserRole.Admin);

        public string Money(decimal amount) => DonationGoalsPlugin.Context!.Plugins.Get<IShop>()?.FormatMoney(amount) ?? T.Number(amount);

        public static string Typed(decimal amount) => amount > 0 ? amount.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;

        public static string LastDay(DateTime? ends) => ends is { } value ? SiteTime.ToSite(value).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;

        public async Task<IActionResult> OnGetAsync(int? id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (id is { } wanted)
            {
                Editing = wanted == 0 ? new DonationGoal() : Donations.Goals.FirstOrDefault(goal => goal.Id == wanted);
                Rows = wanted == 0 ? Rows : Donations.Entries.Where(entry => entry.GoalId == wanted).Take(MaxRows).ToList();
            }

            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int id, string? title, string? slug, string? summary, string? description, string? imageUrl, string? target, string? min, string? amounts, DateOnly? lastDay, bool open, bool supporters, int order)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            var old = Donations.Goals.FirstOrDefault(goal => goal.Id == id);
            decimal? Amount(string? text) => string.IsNullOrWhiteSpace(text) ? 0m : DonationService.ReadAmount(text);
            Editing = new DonationGoal
            {
                Id = old?.Id ?? 0,
                ProductId = old?.ProductId ?? 0,
                CreatedAt = old?.CreatedAt ?? DateTime.UtcNow,
                Title = (title ?? string.Empty).Trim(),
                Slug = string.IsNullOrWhiteSpace(slug) ? DigiShop.Pages.ShopPageModel.Slugify(title ?? string.Empty) : slug.Trim(),
                Summary = summary ?? string.Empty,
                Description = (description ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim(),
                ImageUrl = imageUrl ?? string.Empty,
                Target = Amount(target) ?? -1m,
                MinAmount = Amount(min) ?? -1m,
                Amounts = amounts ?? string.Empty,
                EndsAt = lastDay is { } day ? SiteTime.FromSite(day.AddDays(1).ToDateTime(TimeOnly.MinValue)) : null,
                IsOpen = open,
                ShowSupporters = supporters,
                SortOrder = order
            };
            if (await Donations.SaveGoalAsync(Editing) is { } problem)
            {
                FlashError = null;
                ModelState.AddModelError(string.Empty, T["donationgoals.problem." + problem]);
                Rows = Donations.Entries.Where(entry => entry.GoalId == id && id > 0).Take(MaxRows).ToList();
                return Page();
            }

            Flash = T["donationgoals.admin.saved"];
            return RedirectToPage(new { id = Editing.Id });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Donations.DeleteGoalAsync(id);
            Flash = T["donationgoals.admin.deleted"];
            return RedirectToPage(new { id = (int?)null });
        }

        public async Task<IActionResult> OnPostAddAsync(int id, string? amount, string? name, string? message)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (DonationService.ReadAmount(amount) is { } value && await Donations.AddByHandAsync(id, value, name ?? string.Empty, message ?? string.Empty))
                Flash = T["donationgoals.admin.added"];
            else
                FlashError = T["donationgoals.problem.amount"];
            return RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostHideAsync(int id, int entry)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Donations.HideNameAsync(entry);
            Flash = T["donationgoals.admin.saved"];
            return RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id, int entry)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (await Donations.RemoveByHandAsync(entry))
                Flash = T["donationgoals.admin.removed"];
            return RedirectToPage(new { id });
        }
    }
}
