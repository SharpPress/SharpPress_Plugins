using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace RankRun.Pages
{
    public class AdminDeliveriesModel : PageModel
    {
        public static readonly string[] Filters = { "pending", "failed", "all" };

        private readonly IUserService _users;

        public AdminDeliveriesModel(IUserService users) => _users = users;

        public ITranslator T => RankRunPlugin.Context!.Translations;
        public string Filter { get; private set; } = "pending";
        public IReadOnlyList<RankDelivery> Deliveries { get; private set; } = Array.Empty<RankDelivery>();
        public IReadOnlyList<GameServer> Servers { get; private set; } = Array.Empty<GameServer>();
        public string? ServersProblem { get; private set; }
        public bool Tested { get; private set; }
        public bool HasKey => RankRunPlugin.Context?.Settings.Get<RankRunSettings>().ApiKey.Trim().Length > 0;

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
        {
            if (RankRunPlugin.Service == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public async Task<IActionResult> OnGetAsync(string? filter, bool test = false)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Filter = Filters.Contains(filter) ? filter! : "pending";
            var all = await new DatabaseRows(RankRunPlugin.Context!.Database).DeliveriesAsync();
            Deliveries = all.Where(item => Filter switch
            {
                "pending" => item.Status == DeliveryStatus.Pending,
                "failed" => item.Status == DeliveryStatus.Failed,
                _ => true
            }).OrderByDescending(item => item.Id).Take(300).ToList();

            if (test && RankRunPlugin.Editor is { } editor)
            {
                editor.Forget();
                (Servers, ServersProblem) = await editor.ServersAsync();
                Tested = true;
            }
            return Page();
        }

        public async Task<IActionResult> OnPostRunAsync(int id, string? filter)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (await RankRunPlugin.Service!.RunAgainAsync(id))
                Flash = T["rankrun.admin.started"];
            else
                FlashError = T["rankrun.admin.cantRun"];
            return RedirectToPage(new { filter });
        }

        public async Task<IActionResult> OnPostCancelAsync(int id, string? filter)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (await RankRunPlugin.Service!.CancelAsync(id))
                Flash = T["rankrun.admin.cancelledOne"];
            return RedirectToPage(new { filter });
        }
    }
}
