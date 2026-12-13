using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        private static int ReviewPage(HttpContext http)
            => int.TryParse(http.Request.Query["reviews"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var page) && page > 0 ? page : 1;

        private string StarsHtml(decimal value, string label, string extraClass = "")
        {
            var filled = Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, Reviews.MaxRating);
            var glyphs = new string('★', filled) + new string('☆', Reviews.MaxRating - filled);
            return $"<span class=\"shop-stars{(extraClass.Length > 0 ? " " + extraClass : "")}\" role=\"img\" aria-label=\"{E(label)}\">{glyphs}</span>";
        }

        private string RatedLabel(decimal value) => T.Get("digishop.reviews.rated", new { rating = T.Number(value, value % 1 == 0 ? null : "N1") });

        private string RatingHtml(ReviewSummary rating, string extraClass = "")
            => StarsHtml(rating.Average, RatedLabel(rating.Average), extraClass);

        private string ReviewHtml(ProductReview review)
        {
            var body = E(review.Body).Replace("\r\n", "\n").Replace("\n", "<br />");
            var verified = review.VerifiedBuyer ? $"<span class=\"shop-badge\">{E(T["digishop.reviews.verified"])}</span>" : string.Empty;
            var title = review.Title.Length > 0 ? $"<h3 dir=\"auto\">{E(review.Title)}</h3>" : string.Empty;
            return $"<li class=\"shop-review\"><article><header class=\"shop-review-head\">{StarsHtml(review.Rating, RatedLabel(review.Rating))}{title}</header>"
                + $"<p class=\"shop-review-meta\"><span dir=\"auto\">{E(review.AuthorName)}</span> {verified} <time datetime=\"{E(Iso(review.CreatedAt))}\">{E(T.Date(review.CreatedAt, "g"))}</time></p>"
                + $"<p class=\"shop-review-body\" dir=\"auto\">{body}</p></article></li>";
        }

        private string ReviewsHtml(HttpContext http, CatalogProduct item, IReadOnlyList<ProductReview> approved, int page, ReviewInput? values, IReadOnlyList<string>? problems, bool canReview)
        {
            var url = ProductUrl(item.Product);
            var summary = Reviews.Summary(approved);
            var html = new StringBuilder("<section class=\"shop-reviews\" id=\"reviews\" aria-labelledby=\"shop-reviews-title\">");
            html.Append($"<h2 id=\"shop-reviews-title\">{E(T["digishop.reviews.title"])}</h2>");

            if (summary.Count == 0)
                html.Append($"<p class=\"shop-help\">{E(T["digishop.reviews.none"])}</p>");
            else
            {
                html.Append($"<div class=\"shop-rating-summary\">{RatingHtml(summary, "shop-rating-big")}<p>{E(T.Plural("digishop.reviews.summary", summary.Count, new { average = T.Number(summary.Average, "N1"), count = T.Number(summary.Count) }))}</p></div>");
                html.Append($"<table class=\"shop-rating-table\"><caption class=\"shop-sr\">{E(T["digishop.reviews.title"])}</caption><tbody>");
                for (var stars = Reviews.MaxRating; stars >= 1; stars--)
                    html.Append($"<tr><th scope=\"row\">{E(T.Plural("digishop.reviews.stars", stars, new { count = T.Number(stars) }))}</th><td>{E(T.Number(summary.Stars[stars - 1]))}</td></tr>");
                html.Append("</tbody></table>");
            }

            var pages = Math.Max(1, (int)Math.Ceiling(approved.Count / (double)Reviews.PageSize));
            var current = Math.Min(page, pages);
            var shown = approved.Skip((current - 1) * Reviews.PageSize).Take(Reviews.PageSize).ToList();
            if (shown.Count > 0)
            {
                html.Append("<ol class=\"shop-review-list\">");
                foreach (var review in shown)
                    html.Append(ReviewHtml(review));
                html.Append("</ol>");
                html.Append(Pager(current, pages, number => url + "?reviews=" + number + "#reviews"));
            }

            if (!_shop.Settings.ReviewsEnabled)
                return html.Append("</section>").ToString();

            if (problems is { Count: > 0 })
                html.Append($"<div class=\"shop-notice shop-notice-error\" role=\"alert\"><ul>{string.Concat(problems.Select(problem => $"<li>{E(T[problem])}</li>"))}</ul></div>");

            var signedIn = SignedInName(http).Length > 0;
            if (!signedIn && _shop.Settings.ReviewsRequireSignIn)
                html.Append($"<p class=\"shop-notice\">{E(T["digishop.reviews.signInToReview"])} <a href=\"{E(LoginUrl(PathBaseOf(http)))}\">{E(T["digishop.account.signIn"])}</a></p>");
            else if (!canReview)
                html.Append($"<p class=\"shop-notice\">{E(T["digishop.reviews.buyersOnly"])}</p>");
            else
            {
                html.Append($"<form method=\"post\" action=\"{E(Local(http, url + "/review"))}\" class=\"shop-review-form\">{Field(http)}");
                html.Append($"<h3>{E(T["digishop.reviews.write"])}</h3>");
                html.Append($"<fieldset class=\"shop-rating-input\"><legend>{E(T["digishop.reviews.yourRating"])}</legend><div class=\"shop-star-picker\">");
                for (var stars = Reviews.MaxRating; stars >= 1; stars--)
                {
                    var id = "shop-rating-" + stars;
                    var label = T.Plural("digishop.reviews.stars", stars, new { count = T.Number(stars) });
                    html.Append($"<input type=\"radio\" id=\"{id}\" name=\"rating\" value=\"{stars}\" class=\"shop-sr\" required{(values?.Rating == stars ? " checked" : "")} /><label for=\"{id}\" title=\"{E(label)}\"><span aria-hidden=\"true\">★</span><span class=\"shop-sr\">{E(label)}</span></label>");
                }
                html.Append("</div></fieldset>");
                html.Append($"<div class=\"shop-field\"><label for=\"shop-review-title\">{E(T["digishop.reviews.reviewTitle"])}</label><input id=\"shop-review-title\" name=\"title\" maxlength=\"{Reviews.MaxTitle}\" value=\"{E(values?.Title)}\" dir=\"auto\" /></div>");
                html.Append($"<div class=\"shop-field\"><label for=\"shop-review-body\">{E(T["digishop.reviews.body"])}</label><textarea id=\"shop-review-body\" name=\"body\" rows=\"5\" minlength=\"{Reviews.MinBody}\" maxlength=\"{Reviews.MaxBody}\" required dir=\"auto\">{E(values?.Body)}</textarea></div>");
                if (!signedIn)
                {
                    html.Append($"<div class=\"shop-field\"><label for=\"shop-review-name\">{E(T["digishop.reviews.name"])}</label><input id=\"shop-review-name\" name=\"name\" maxlength=\"{Reviews.MaxName}\" value=\"{E(values?.Name)}\" required autocomplete=\"name\" dir=\"auto\" /></div>");
                    html.Append($"<div class=\"shop-field\"><label for=\"shop-review-email\">{E(T["digishop.reviews.email"])}</label><input id=\"shop-review-email\" name=\"email\" type=\"email\" maxlength=\"{Reviews.MaxEmail}\" value=\"{E(values?.Email)}\" required autocomplete=\"email\" dir=\"ltr\" /></div>");
                }
                html.Append("<div class=\"shop-hp\" aria-hidden=\"true\"><input name=\"website\" tabindex=\"-1\" autocomplete=\"off\" /></div>");
                html.Append($"<button type=\"submit\" class=\"shop-button\">{E(T["digishop.reviews.submit"])}</button></form>");
            }

            return html.Append("</section>").ToString();
        }

        private async Task ReviewAsync(HttpContext http, string slug)
        {
            if (!await ValidAsync(http))
                return;

            var index = await _shop.Catalog.IndexAsync();
            var item = index.BySlug(slug);
            if (item == null)
            {
                await NotFound(http, "digishop.product.notFound");
                return;
            }

            var url = ProductUrl(item.Product);
            if (!_shop.Settings.ReviewsEnabled)
            {
                http.Response.Redirect(Local(http, url));
                return;
            }

            var form = await http.Request.ReadFormAsync();
            if (Reviews.IsHoneypotFilled(form["website"].ToString()))
            {
                http.Response.Redirect(Local(http, url + "#reviews"));
                return;
            }

            var input = new ReviewInput(
                int.TryParse(form["rating"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rating) ? rating : 0,
                form["title"].ToString(),
                form["body"].ToString(),
                form["name"].ToString(),
                form["email"].ToString());
            var result = await new ReviewStore(_context.Database).AddAsync(item.Id, input, _shop.Settings, SignedInName(http), Now);
            if (result.Review == null)
            {
                await ProductPageAsync(http, slug, input, result.Problems);
                return;
            }

            var notice = result.Review.Status == ReviewStatus.Approved ? "digishop.reviews.thanks" : "digishop.reviews.thanksPending";
            http.Response.Redirect(Local(http, url + "?notice=" + notice + "#reviews"));
        }
    }
}
