using DigiShop;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Services;

namespace FileStore.Pages
{
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public class AdminFilesModel : PageModel
    {
        public const long MaxRequestBytes = 2100L * 1024 * 1024;

        private readonly IUserService _users;

        public AdminFilesModel(IUserService users) => _users = users;

        public ITranslator T => FileStorePlugin.Context!.Translations;
        public FileShop Files => FileStorePlugin.Files!;
        public IReadOnlyList<Product> Products { get; private set; } = Array.Empty<Product>();
        public ILookup<int, StoreFile> ByProduct { get; private set; } = Array.Empty<StoreFile>().ToLookup(file => file.ProductId);

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        private async Task<bool> IsAdminAsync()
        {
            if (FileStorePlugin.Files == null)
                return false;
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Products = Files.Shop is { } shop ? await shop.ProductsAsync() : Array.Empty<Product>();
            ByProduct = (await Files.AllAsync()).OrderBy(file => file.Id).ToLookup(file => file.ProductId);
            return Page();
        }

        public async Task<IActionResult> OnPostUploadAsync(int productId, IFormFile? upload, bool fileOnly)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (upload == null || upload.Length == 0)
            {
                FlashError = T["filestore.error.empty"];
                return RedirectToPage();
            }

            var problem = await Files.AddAsync(productId, upload.FileName, upload.ContentType, upload.Length, target => upload.CopyToAsync(target, HttpContext.RequestAborted), fileOnly);
            if (problem != null)
                FlashError = T.Get(problem, new { max = Files.Settings.MaxUploadMb });
            else
                Flash = T.Get("filestore.uploaded", new { name = FileShop.SafeName(upload.FileName) });
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Files.DeleteAsync(id);
            Flash = T["filestore.deleted"];
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostShippingAsync(int productId, bool requiresShipping)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (Files.Shop is { } shop && await shop.SetShippingAsync(productId, requiresShipping))
                Flash = T["filestore.saved"];
            return RedirectToPage();
        }
    }
}
