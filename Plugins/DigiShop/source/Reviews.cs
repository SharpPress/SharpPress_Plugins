using System.Net.Mail;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed record ReviewSummary(int Count, decimal Average, int[] Stars)
    {
        public static readonly ReviewSummary None = new(0, 0m, new int[5]);
    }

    public sealed record ReviewInput(int Rating, string Title, string Body, string Name, string Email);

    public sealed record ReviewResult(ProductReview? Review, IReadOnlyList<string> Problems);

    public static class Reviews
    {
        public const int PageSize = 10;
        public const int MaxTitle = 150;
        public const int MinBody = 10;
        public const int MaxBody = 5000;
        public const int MaxName = 120;
        public const int MaxEmail = 200;
        public const int MaxRating = 5;

        public static readonly OrderStatus[] BoughtStatuses = { OrderStatus.Paid, OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Completed };

        public static ReviewSummary Summary(IEnumerable<ProductReview> approved)
        {
            var stars = new int[MaxRating];
            var count = 0;
            var total = 0;
            foreach (var review in approved)
            {
                if (review.Rating < 1 || review.Rating > MaxRating)
                    continue;
                stars[review.Rating - 1]++;
                count++;
                total += review.Rating;
            }

            return count == 0 ? ReviewSummary.None : new ReviewSummary(count, Math.Round((decimal)total / count, 1, MidpointRounding.AwayFromZero), stars);
        }

        public static IReadOnlyDictionary<int, ReviewSummary> ByProduct(IEnumerable<ProductReview> approved)
            => approved.GroupBy(review => review.ProductId).ToDictionary(group => group.Key, group => Summary(group));

        public static bool IsHoneypotFilled(string? value) => !string.IsNullOrWhiteSpace(value);

        public static bool ValidEmail(string? email)
            => !string.IsNullOrWhiteSpace(email) && email.Trim().Length <= MaxEmail && MailAddress.TryCreate(email.Trim(), out _);

        public static string Clip(string? value, int max)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        public static IReadOnlyList<string> Validate(ReviewInput input, ShopSettings settings, string signedInUser, bool hasBought)
        {
            var problems = new List<string>();
            if (settings.ReviewsRequireSignIn && signedInUser.Length == 0)
            {
                problems.Add("digishop.reviews.signInToReview");
                return problems;
            }

            if (input.Rating < 1 || input.Rating > MaxRating)
                problems.Add("digishop.reviews.needRating");
            var length = input.Body.Trim().Length;
            if (length < MinBody || length > MaxBody)
                problems.Add("digishop.reviews.bodyLength");
            if (signedInUser.Length == 0)
            {
                if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > MaxName)
                    problems.Add("digishop.reviews.needName");
                if (!ValidEmail(input.Email))
                    problems.Add("digishop.reviews.needEmail");
            }

            if (settings.ReviewsVerifiedOnly && !hasBought)
                problems.Add("digishop.reviews.buyersOnly");
            return problems;
        }
    }

    public sealed class ReviewStore(IPluginDatabase db)
    {
        public async Task<IReadOnlyList<ProductReview>> ApprovedAsync(int productId)
        {
            var rows = await db.WhereAsync<ProductReview>(review => review.ProductId == productId);
            return rows.Where(review => review.Status == ReviewStatus.Approved).OrderByDescending(review => review.CreatedAt).ThenByDescending(review => review.Id).ToList();
        }

        public async Task<IReadOnlyList<ProductReview>> ApprovedAllAsync()
            => (await db.GetAllAsync<ProductReview>()).Where(review => review.Status == ReviewStatus.Approved).ToList();

        public async Task<int> PendingCountAsync()
            => (await db.GetAllAsync<ProductReview>()).Count(review => review.Status == ReviewStatus.Pending);

        public async Task<ReviewResult> AddAsync(int productId, ReviewInput input, ShopSettings settings, string username, DateTime now)
        {
            var clean = input with { Title = Reviews.Clip(input.Title, Reviews.MaxTitle), Body = input.Body.Trim(), Name = Reviews.Clip(input.Name, Reviews.MaxName), Email = Reviews.Clip(input.Email, Reviews.MaxEmail) };
            var hasBought = await BoughtAsync(productId, username, clean.Email);
            var problems = Reviews.Validate(clean, settings, username, hasBought).ToList();
            if (problems.Count > 0)
                return new ReviewResult(null, problems);

            var existing = (await db.WhereAsync<ProductReview>(review => review.ProductId == productId)).Any(review => username.Length > 0
                ? Accounts.Owns(review.Username, username)
                : review.Username.Length == 0 && string.Equals(review.Email, clean.Email, StringComparison.OrdinalIgnoreCase));
            if (existing)
                return new ReviewResult(null, new[] { "digishop.reviews.already" });

            var review = new ProductReview
            {
                ProductId = productId,
                Username = username,
                AuthorName = clean.Name.Length > 0 ? clean.Name : username,
                Email = username.Length > 0 ? string.Empty : clean.Email,
                Rating = clean.Rating,
                Title = clean.Title,
                Body = clean.Body,
                Status = settings.ReviewsNeedApproval ? ReviewStatus.Pending : ReviewStatus.Approved,
                VerifiedBuyer = hasBought,
                CreatedAt = now
            };
            await db.SaveAsync(review);
            return new ReviewResult(review, Array.Empty<string>());
        }

        public async Task<bool> BoughtAsync(int productId, string username, string email)
        {
            var lines = await db.WhereAsync<ShopOrderItem>(item => item.ProductId == productId);
            if (lines.Count == 0)
                return false;

            var orderIds = lines.Select(line => line.OrderId).ToHashSet();
            var orders = await db.GetAllAsync<ShopOrder>();
            return orders.Any(order => orderIds.Contains(order.Id)
                && Reviews.BoughtStatuses.Contains(order.Status)
                && (Accounts.Owns(order.Username, username) || (email.Length > 0 && string.Equals(order.Email, email, StringComparison.OrdinalIgnoreCase))));
        }

        public async Task<bool> SetStatusAsync(int id, ReviewStatus status)
        {
            var review = await db.GetAsync<ProductReview>(id);
            if (review == null)
                return false;

            review.Status = status;
            await db.SaveAsync(review);
            return true;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            if (await db.GetAsync<ProductReview>(id) == null)
                return false;

            await db.DeleteAsync<ProductReview>(id);
            return true;
        }

        public async Task<int> BulkAsync(string action, IEnumerable<int> ids)
        {
            var done = 0;
            foreach (var id in ids.Distinct())
            {
                var changed = action switch
                {
                    "approve" => await SetStatusAsync(id, ReviewStatus.Approved),
                    "reject" => await SetStatusAsync(id, ReviewStatus.Rejected),
                    "delete" => await DeleteAsync(id),
                    _ => false
                };
                if (changed)
                    done++;
            }

            return done;
        }
    }
}
