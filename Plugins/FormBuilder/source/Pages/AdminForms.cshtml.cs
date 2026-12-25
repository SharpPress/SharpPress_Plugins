using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace FormBuilder.Pages
{
    public class AdminFormsModel : PageModel
    {
        public const int MaxRows = 500;
        public static readonly string[] Tabs = { "entries", "fields", "options" };

        private readonly IUserService _users;

        public AdminFormsModel(IUserService users) => _users = users;

        public ITranslator T => FormBuilderPlugin.Context!.Translations;
        public FormService Forms => FormBuilderPlugin.Service!;
        public BuiltForm? Editing { get; private set; }
        public string Tab { get; private set; } = "entries";
        public string EditKey { get; private set; } = string.Empty;
        public BuiltFormEntry? Entry { get; private set; }
        public IReadOnlyList<BuiltFormEntry> Rows { get; private set; } = Array.Empty<BuiltFormEntry>();
        public ILookup<int, BuiltFormEntry> Unread { get; private set; } = Array.Empty<BuiltFormEntry>().ToLookup(entry => entry.FormId);

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
            => FormBuilderPlugin.Service != null && await _users.GetUserAsync(User) is { } user && user.HasRole(UserRole.Admin);

        public string Preview(BuiltFormEntry entry)
        {
            var text = string.Join(" · ", entry.AnswerList().Where(answer => answer.Value.Length > 0 && answer.Value != "1").Take(3).Select(answer => FormService.Line(answer.Value, 60)));
            return text.Length > 0 ? text : "—";
        }

        public async Task<IActionResult> OnGetAsync(int? id, string? tab, string? field, int entry)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (entry > 0 && await Forms.EntryAsync(entry) is { } found)
            {
                Entry = found;
                Editing = Forms.Forms.FirstOrDefault(form => form.Id == found.FormId);
                if (!found.IsRead)
                    await Forms.MarkAsync(found, true);
                return Page();
            }

            if (id == 0)
            {
                Editing = new BuiltForm();
                Tab = "options";
            }
            else if (id is { } wanted && Forms.Forms.FirstOrDefault(form => form.Id == wanted) is { } form)
            {
                Editing = form;
                Tab = Tabs.Contains(tab) ? tab! : form.FieldList().Count == 0 ? "fields" : "entries";
                EditKey = field ?? string.Empty;
                if (Tab == "entries")
                    Rows = (await Forms.EntriesAsync(form.Id)).Take(MaxRows).ToList();
            }
            else
            {
                Unread = (await Forms.UnreadAsync()).ToLookup(item => item.FormId);
            }

            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync(int id, string? title, string? slug, string? intro, string? buttonText, string? thanksText, string? notifyEmail, bool open, bool signedIn, bool once, int keepDays)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            var old = Forms.Forms.FirstOrDefault(form => form.Id == id);
            Editing = new BuiltForm
            {
                Id = old?.Id ?? 0,
                Fields = old?.Fields ?? "[]",
                CreatedAt = old?.CreatedAt ?? DateTime.UtcNow,
                Title = title ?? string.Empty,
                Slug = slug ?? string.Empty,
                Intro = (intro ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim(),
                ButtonText = buttonText ?? string.Empty,
                ThanksText = (thanksText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim(),
                NotifyEmail = (notifyEmail ?? string.Empty).Trim(),
                IsOpen = open,
                SignedInOnly = signedIn,
                OncePerUser = once,
                KeepDays = keepDays
            };
            if (Editing.NotifyEmail.Length > 300)
                Editing.NotifyEmail = Editing.NotifyEmail[..300];
            if (await Forms.SaveAsync(Editing) is { } problem)
            {
                Tab = "options";
                ModelState.AddModelError(string.Empty, T["formbuilder.admin.problem." + problem]);
                return Page();
            }

            Flash = T["formbuilder.admin.saved"];
            return RedirectToPage(new { id = Editing.Id, tab = old == null ? "fields" : "options" });
        }

        public async Task<IActionResult> OnPostFieldAsync(int id, string? key, string? label, string? type, bool required, string? help, string? options)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            var field = new FormField { Key = key ?? string.Empty, Label = label ?? string.Empty, Type = type ?? "text", Required = required, Help = help ?? string.Empty, Options = (options ?? string.Empty).Split('\n').ToList() };
            if (await Forms.SaveFieldAsync(id, field) is { } problem)
                FlashError = T["formbuilder.admin.problem." + problem];
            else
                Flash = T["formbuilder.admin.saved"];
            return RedirectToPage(new { id, tab = "fields" });
        }

        public async Task<IActionResult> OnPostMoveAsync(int id, string key, int by)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Forms.MoveFieldAsync(id, key, by);
            return RedirectToPage(new { id, tab = "fields" });
        }

        public async Task<IActionResult> OnPostRemoveFieldAsync(int id, string key)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Forms.DeleteFieldAsync(id, key);
            Flash = T["formbuilder.admin.fieldDeleted"];
            return RedirectToPage(new { id, tab = "fields" });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Forms.DeleteFormAsync(id);
            Flash = T["formbuilder.admin.deleted"];
            return RedirectToPage(new { id = (int?)null });
        }

        public async Task<IActionResult> OnPostDeleteEntryAsync(int id, int entry)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            await Forms.DeleteEntryAsync(entry);
            Flash = T["formbuilder.admin.entryDeleted"];
            return RedirectToPage(new { id, tab = "entries" });
        }

        public async Task<IActionResult> OnGetCsvAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");
            if (Forms.Forms.FirstOrDefault(form => form.Id == id) is not { } form)
                return NotFound();
            var csv = FormService.Csv(form, await Forms.EntriesAsync(id), T["formbuilder.admin.date"], T["formbuilder.admin.user"], date => SiteTime.ToSite(date).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            Response.Headers.CacheControl = "private, no-store";
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", "form-" + form.Slug + ".csv");
        }
    }
}
