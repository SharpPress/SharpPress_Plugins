using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using SharpPress.Pages;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public class AdminReviewsModel : ShopPageModel
    {
        public AdminReviewsModel(IUserService users) : base(users)
        {
        }

        public const string Screen = "digishop-reviews";

        public static readonly string[] Actions = { "approve", "reject", "delete" };

        public IReadOnlyList<ProductReview> Items { get; private set; } = Array.Empty<ProductReview>();
        public IReadOnlyDictionary<int, Product> Products { get; private set; } = new Dictionary<int, Product>();
        public ListView List { get; private set; } = null!;

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var all = await Db.GetAllAsync<ProductReview>();
            Products = (await Db.GetAllAsync<Product>()).ToDictionary(product => product.Id);
            var options = HttpContext.RequestServices.GetService<IScreenOptionsStore>()?.Get(User.Identity?.Name, Screen) ?? ScreenOptions.Default;
            var result = ListTable.Apply(all, ListQuery.From(Request.Query), Definition(T, Products), Request.PathBase + "/admin/shop/reviews", options);
            Items = result.Rows;
            List = result.View.With(
                new ListBulkAction[]
                {
                    new("approve", T["digishop.reviews.admin.approve"]),
                    new("reject", T["digishop.reviews.admin.reject"]),
                    new("delete", T["digishop.reviews.admin.delete"], T["digishop.reviews.admin.confirmDelete"])
                },
                T["digishop.reviews.admin.search"],
                T["digishop.reviews.admin.none"]);
            return Page();
        }

        public static ListDefinition<ProductReview> Definition(SharpPress.Localization.ITranslator t, IReadOnlyDictionary<int, Product> products)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<ProductReview>("review", t["digishop.reviews.admin.review"], review => review.Title.ToLowerInvariant(), Primary: true),
                    new ListColumn<ProductReview>("product", t["digishop.reviews.admin.product"], review => products.TryGetValue(review.ProductId, out var product) ? product.Name.ToLowerInvariant() : string.Empty),
                    new ListColumn<ProductReview>("date", t["digishop.reviews.admin.date"], review => review.CreatedAt, DescendingFirst: true)
                },
                Statuses = new[] { new ListStatus<ProductReview>("all", t["digishop.reviews.admin.all"], _ => true) }
                    .Concat(Enum.GetValues<ReviewStatus>().Select(status => new ListStatus<ProductReview>(
                        status.ToString().ToLowerInvariant(),
                        t["digishop.reviews.admin." + status.ToString().ToLowerInvariant()],
                        review => review.Status == status)))
                    .ToList(),
                Search = (review, text) => ListTable.Contains(review.Title, text) || ListTable.Contains(review.Body, text) || ListTable.Contains(review.AuthorName, text) || ListTable.Contains(review.Email, text),
                DefaultOrderBy = "date",
                DefaultOrder = "desc"
            };

        public static string FlashKey(string action) => action switch
        {
            "approve" => "digishop.reviews.admin.bulkApprove",
            "reject" => "digishop.reviews.admin.bulkReject",
            _ => "digishop.reviews.admin.bulkDelete"
        };

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, int[]? ids)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var action = (bulkAction ?? string.Empty).Trim().ToLowerInvariant();
            if (!Actions.Contains(action))
                return RedirectToPage();

            var done = await new ReviewStore(Db).BulkAsync(action, ids ?? Array.Empty<int>());
            if (done > 0)
                Flash = T.Plural(FlashKey(action), done);
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRowAsync(int id, string action)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var normalized = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (!Actions.Contains(normalized))
                return RedirectToPage();

            var done = await new ReviewStore(Db).BulkAsync(normalized, new[] { id });
            if (done > 0)
                Flash = T.Plural(FlashKey(normalized), done);
            return RedirectToPage();
        }
    }
}
