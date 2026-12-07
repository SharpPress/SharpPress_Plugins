using HookIt.Events;
using HookIt.Models;
using HookIt.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace HookIt.Pages
{
    public class AdminWebhooksModel : PageModel
    {
        private readonly IUserService _users;

        public AdminWebhooksModel(IUserService users)
        {
            _users = users;
        }

        public List<WebhookConfig> Webhooks { get; private set; } = new();
        public IReadOnlyList<string> EventTypes => HookItPlugin.EventTypes.Select(type => type.Name).ToList();
        public ITranslator T => HookItPlugin.Context!.Translations;

        [BindProperty]
        public WebhookConfig Input { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public int? EditId { get; set; }

        [TempData]
        public string? Message { get; set; }

        [TempData]
        public string? Error { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync() || HookItPlugin.Context == null)
                return RedirectToPage("/Login");

            var db = HookItPlugin.Context.Database;
            Webhooks = await db.GetAllAsync<WebhookConfig>();
            if (EditId is { } id)
            {
                var existing = await db.GetAsync<WebhookConfig>(id);
                if (existing != null)
                    Input = existing;
                else
                    Error = T["hookit.notFound"];
            }

            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync()
        {
            if (!await IsAdminAsync() || HookItPlugin.Context == null)
                return RedirectToPage("/Login");

            if (!WebhookDeliveryService.IsAllowedUrl(Input.Url))
                Error = T["hookit.urlRequired"];
            else if (!EventTypes.Contains(Input.EventTypeName))
                Error = T["hookit.eventRequired"];
            else
            {
                var db = HookItPlugin.Context.Database;
                var target = Input.Id > 0 ? await db.GetAsync<WebhookConfig>(Input.Id) : new WebhookConfig();
                if (target == null)
                    Error = T["hookit.notFound"];
                else
                {
                    target.EventTypeName = Input.EventTypeName;
                    target.Url = Input.Url;
                    target.Secret = string.IsNullOrWhiteSpace(Input.Secret) ? target.Secret : Input.Secret;
                    target.ContentType = Input.ContentType ?? "application/json";
                    target.IsEnabled = Input.IsEnabled;
                    await db.SaveAsync(target);
                    Message = T[Input.Id > 0 ? "hookit.updated" : "hookit.created"];
                }
            }

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync() || HookItPlugin.Context == null)
                return RedirectToPage("/Login");

            await HookItPlugin.Context.Database.DeleteAsync<WebhookConfig>(id);
            Message = T["hookit.deleted"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostToggleAsync(int id)
        {
            if (!await IsAdminAsync() || HookItPlugin.Context == null)
                return RedirectToPage("/Login");

            var db = HookItPlugin.Context.Database;
            if (await db.GetAsync<WebhookConfig>(id) is { } webhook)
            {
                webhook.IsEnabled = !webhook.IsEnabled;
                await db.SaveAsync(webhook);
                Message = T[webhook.IsEnabled ? "hookit.enabledMessage" : "hookit.disabledMessage"];
            }

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostTestAsync(int id)
        {
            if (!await IsAdminAsync() || HookItPlugin.Context == null)
                return RedirectToPage("/Login");

            if (await HookItPlugin.Context.Database.GetAsync<WebhookConfig>(id) is { } webhook && HookItPlugin.Delivery != null)
            {
                await HookItPlugin.Delivery.DeliverAsync(webhook, new TestWebhookEvent());
                Message = T["hookit.testSent"];
            }

            return RedirectToPage();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
