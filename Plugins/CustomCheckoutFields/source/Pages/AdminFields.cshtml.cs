using DigiShop.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace CustomCheckoutFields.Pages
{
    public class AdminFieldsModel : PageModel
    {
        private readonly IUserService _users;

        public AdminFieldsModel(IUserService users) => _users = users;

        public ITranslator T => CheckoutFieldsPlugin.Context!.Translations;
        public FieldStore Store => CheckoutFieldsPlugin.Store!;
        public CheckoutFieldRow? Editing { get; private set; }
        public IReadOnlyList<DigiShop.Product> Products { get; private set; } = Array.Empty<DigiShop.Product>();

        public string ProductNames(CheckoutFieldRow row)
        {
            var ids = FieldStore.ParseIds(row.ProductIds);
            return ids.Count == 0 ? string.Empty : string.Join(", ", Products.Where(product => ids.Contains(product.Id)).Select(product => product.Name));
        }

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
        {
            if (CheckoutFieldsPlugin.Store == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public async Task<IActionResult> OnGetAsync(int? edit)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Editing = edit is > 0 ? Store.All.FirstOrDefault(row => row.Id == edit) : null;
            Products = CheckoutFieldsPlugin.Context?.Plugins.Get<DigiShop.Payments.IShop>() is { } shop ? await shop.ProductsAsync() : Array.Empty<DigiShop.Product>();
            return Page();
        }

        public async Task<IActionResult> OnPostBuiltInsAsync(FieldMode email, FieldMode phone, FieldMode notes)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Store.SaveBuiltInsAsync(email, phone, notes);
            Flash = T["ccf.saved"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostFieldAsync(int id, string? key, string? label, string? type, bool required, int maxLength, string? pattern, string? help, string? options, int sortOrder, bool isActive, int[]? productIds)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var row = id > 0 ? Store.All.FirstOrDefault(item => item.Id == id) : new CheckoutFieldRow();
            if (row == null)
                return RedirectToPage();

            var copy = new CheckoutFieldRow
            {
                Id = row.Id,
                Key = id > 0 ? row.Key : key ?? string.Empty,
                Label = label ?? string.Empty,
                Type = type ?? "text",
                Required = required,
                MaxLength = maxLength,
                Pattern = pattern ?? string.Empty,
                Help = help ?? string.Empty,
                Options = (options ?? string.Empty).Replace("\r", string.Empty),
                SortOrder = sortOrder,
                IsActive = id == 0 || isActive,
                ProductIds = FieldStore.JoinIds(productIds ?? Array.Empty<int>())
            };
            if (await Store.SaveAsync(copy) is { } problem)
            {
                FlashError = T[problem];
                return id > 0 ? RedirectToPage(new { edit = id }) : RedirectToPage();
            }

            Flash = T["ccf.saved"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Store.DeleteAsync(id);
            Flash = T["ccf.deleted"];
            return RedirectToPage();
        }
    }
}
