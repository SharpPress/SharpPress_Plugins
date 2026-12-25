using System.Globalization;
using System.Net;
using System.Text;
using DigiShop.Payments;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace DonationGoals
{
    public sealed class DonationPages
    {
        private const string Style = """
            <style>
            .dg-page{box-sizing:border-box;width:min(100%,46rem);margin:0 auto;padding:24px 16px 48px;display:grid;gap:24px}
            .dg-page,.dg-box{--dg-accent:var(--accent,var(--site-accent,#2f5f98));--dg-line:var(--border,color-mix(in srgb,currentColor 18%,transparent))}
            .dg-page :is(h1,h2,h3,p,ol,ul,fieldset),.dg-box :is(h3,p,ol){margin:0}
            .dg-page img,.dg-box img{display:block;width:100%;height:auto;max-height:24rem;object-fit:cover;border-radius:var(--radius,10px)}
            .dg-box{box-sizing:border-box;display:grid;gap:14px;padding:18px;border:1px solid var(--dg-line);border-radius:var(--radius,10px);background:var(--surface,transparent);min-width:0;margin:0 0 1.5rem}
            .dg-page .dg-box{margin:0}
            .dg-list{display:grid;gap:20px;grid-template-columns:repeat(auto-fit,minmax(min(100%,18rem),1fr))}
            .dg-progress{display:grid;gap:8px}
            .dg-track{height:12px;border-radius:999px;background:color-mix(in srgb,currentColor 14%,transparent);overflow:hidden}
            .dg-fill{height:100%;min-width:4px;border-radius:999px;background:var(--dg-accent)}
            .dg-row{display:flex;flex-wrap:wrap;gap:4px 16px;align-items:baseline;justify-content:space-between}
            .dg-raised{font-size:1.35rem;font-weight:700}
            .dg-muted{font-size:.92rem;opacity:.8}
            .dg-text{white-space:pre-line;overflow-wrap:anywhere;line-height:1.8}
            .dg-form{display:grid;gap:16px}
            .dg-page fieldset{border:0;padding:0;min-width:0;display:grid;gap:10px}
            .dg-page legend,.dg-form label.dg-label{font-weight:600;padding:0}
            .dg-choices{display:flex;flex-wrap:wrap;gap:10px}
            .dg-choice{position:relative;display:inline-flex}
            .dg-choice input{position:absolute;inset:0;width:100%;height:100%;margin:0;opacity:0;cursor:pointer}
            .dg-choice span{min-height:44px;box-sizing:border-box;display:inline-flex;align-items:center;padding:8px 18px;border:1px solid var(--dg-line);border-radius:var(--radius-small,8px)}
            .dg-choice input:checked+span{border-color:var(--dg-accent);box-shadow:inset 0 0 0 1px var(--dg-accent);font-weight:600}
            .dg-choice input:focus-visible+span{outline:2px solid var(--dg-accent);outline-offset:2px}
            .dg-field{display:grid;gap:6px;max-width:20rem}
            .dg-field input{width:100%;box-sizing:border-box;min-height:44px;padding:10px 12px;font:inherit;color:inherit;background:var(--surface,transparent);border:1px solid var(--dg-line);border-radius:var(--radius-small,8px)}
            .dg-page a.dg-button,.dg-box a.dg-button,.dg-page button{display:inline-block;justify-self:start;min-height:44px;box-sizing:border-box;padding:10px 22px;color:var(--on-accent,#fff);background:var(--dg-accent);border:1px solid var(--dg-accent);border-radius:var(--radius-small,8px);font:inherit;font-weight:600;text-decoration:none;cursor:pointer}
            .dg-people{padding:0;list-style:none;display:grid;gap:0}
            .dg-people li{display:flex;gap:12px;align-items:baseline;padding:10px 0;border-block-start:1px solid var(--dg-line)}
            .dg-people li:first-child{border-block-start:0}
            .dg-people .dg-place{min-width:1.6em;font-weight:700;color:var(--dg-accent)}
            .dg-people .dg-who{flex:1;min-width:0;overflow-wrap:anywhere}
            .dg-notice{padding:12px 16px;border:1px solid var(--dg-line);border-inline-start:4px solid var(--dg-accent);border-radius:var(--radius-small,8px)}
            .dg-error{border-inline-start-color:#c62f2f}
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly DonationService _donations;

        public DonationPages(IPluginContext context, DonationService donations)
        {
            _context = context;
            _donations = donations;
        }

        private ITranslator T => _context.Translations;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        private string Money(decimal amount) => _context.Plugins.Get<IShop>()?.FormatMoney(amount) ?? T.Number(amount);

        public void Map()
        {
            _context.MapGet(DonationService.Url, ListAsync);
            _context.MapGet(DonationService.Url + "/{slug}", (HttpContext http, string slug) => GoalAsync(http, slug, null));
            _context.MapPost(DonationService.Url + "/{slug}", GiveAsync);
            _context.Pages.Share("donationgoals", http => Task.FromResult<object?>(Shared(http.Request.PathBase.Value ?? string.Empty)));
            var accessor = _context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            _context.Filters.AddShortcode("donation-goal", shortcode =>
                _donations.Find(shortcode.Attributes.GetValueOrDefault("goal") ?? string.Empty) is { } goal ? Style + Card(goal, accessor.HttpContext?.Request.PathBase.Value ?? string.Empty) : string.Empty);
            _context.Filters.AddShortcode("top-supporters", shortcode =>
            {
                var slug = shortcode.Attributes.GetValueOrDefault("goal") ?? string.Empty;
                var goal = slug.Length > 0 ? _donations.Find(slug) : null;
                if (slug.Length > 0 && goal == null)
                    return string.Empty;
                var limit = int.TryParse(shortcode.Attributes.GetValueOrDefault("limit"), NumberStyles.None, CultureInfo.InvariantCulture, out var wanted) ? wanted : 10;
                return Style + $"<section class=\"dg-box\"><h3>{E(T["donationgoals.public.top"])}</h3>{Supporters(goal?.Id ?? 0, limit)}</section>";
            });
        }

        private IReadOnlyDictionary<string, object?> Shared(string root) => new Dictionary<string, object?>
        {
            ["url"] = root + DonationService.Url,
            ["goals"] = _donations.Goals.Where(_donations.Accepts).Select(goal =>
            {
                var progress = _donations.Progress(goal);
                return (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["title"] = goal.Title,
                    ["summary"] = goal.Summary,
                    ["url"] = root + DonationService.UrlOf(goal),
                    ["image"] = SafeImage(goal.ImageUrl) ? goal.ImageUrl : string.Empty,
                    ["raised"] = Money(progress.Raised),
                    ["target"] = goal.Target > 0 ? Money(goal.Target) : string.Empty,
                    ["percent"] = goal.Target > 0 ? Math.Clamp(progress.Percent, 0, 100) : 0,
                    ["percentText"] = T.Get("donationgoals.public.percent", new { percent = T.Number(progress.Percent) }),
                    ["giveText"] = T["donationgoals.public.give"]
                };
            }).ToList(),
            ["supporters"] = _donations.Top(0, 5).Select(supporter => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["name"] = supporter.Name, ["amount"] = Money(supporter.Amount) }).ToList()
        };

        private string Bar(DonationGoal goal)
        {
            var progress = _donations.Progress(goal);
            var count = E(T.Plural("donationgoals.public.count", progress.Count, new { count = T.Number(progress.Count) }));
            if (goal.Target <= 0)
                return $"<div class=\"dg-progress\"><p class=\"dg-row\"><span class=\"dg-raised\">{E(Money(progress.Raised))}</span><span class=\"dg-muted\">{count}</span></p></div>";
            var width = Math.Clamp(progress.Percent, 0, 100);
            var percent = T.Get("donationgoals.public.percent", new { percent = T.Number(progress.Percent) });
            return $"<div class=\"dg-progress\"><p class=\"dg-row\"><span class=\"dg-raised\">{E(Money(progress.Raised))}</span><span class=\"dg-muted\">{E(T.Get("donationgoals.public.of", new { target = Money(goal.Target) }))}</span></p>"
                + $"<div class=\"dg-track\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"{width}\" aria-valuetext=\"{E(percent)}\" aria-label=\"{E(goal.Title)}\"><div class=\"dg-fill\" style=\"width:{width}%\"></div></div>"
                + $"<p class=\"dg-row dg-muted\"><span>{E(percent)}</span><span>{count}</span></p></div>";
        }

        private string EndText(DonationGoal goal)
            => !_donations.Accepts(goal) ? $"<p class=\"dg-muted\">{E(T["donationgoals.public.closed"])}</p>"
                : goal.EndsAt is { } ends ? $"<p class=\"dg-muted\">{E(T.Get("donationgoals.public.ends", new { date = T.Date(ends.AddSeconds(-1), "D") }))}</p>" : string.Empty;

        private string Card(DonationGoal goal, string root, string heading = "h3")
        {
            var url = E(root + DonationService.UrlOf(goal));
            return $"<section class=\"dg-box\">{Image(goal)}<{heading}><a href=\"{url}\"><bdi>{E(goal.Title)}</bdi></a></{heading}>{(goal.Summary.Length > 0 ? $"<p dir=\"auto\">{E(goal.Summary)}</p>" : "")}{Bar(goal)}{EndText(goal)}"
                + (_donations.Accepts(goal) ? $"<a class=\"dg-button\" href=\"{url}\">{E(T["donationgoals.public.give"])}</a>" : "") + "</section>";
        }

        private static bool SafeImage(string url) => (url.StartsWith('/') && !url.StartsWith("//")) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        private static string Image(DonationGoal goal) => SafeImage(goal.ImageUrl) ? $"<img src=\"{E(goal.ImageUrl)}\" alt=\"\" loading=\"lazy\" />" : string.Empty;

        private string Supporters(int goalId, int limit)
        {
            var top = _donations.Top(goalId, limit);
            if (top.Count == 0)
                return $"<p class=\"dg-muted\">{E(T["donationgoals.public.nobody"])}</p>";
            var html = new StringBuilder("<ol class=\"dg-people\">");
            for (var i = 0; i < top.Count; i++)
                html.Append($"<li><span class=\"dg-place\">{E(T.Number(i + 1))}</span><bdi class=\"dg-who\">{E(top[i].Name)}</bdi><span>{E(Money(top[i].Amount))}</span></li>");
            return html.Append("</ol>").ToString();
        }

        private Task WriteAsync(HttpContext http, string title, string body, DonationGoal? goal = null, int status = StatusCodes.Status200OK, string? canonical = null)
            => _context.Pages.WritePageAsync(http, new PluginPage
            {
                Title = title,
                Body = Style + $"<div class=\"dg-page\">{body}</div>",
                StatusCode = status,
                BodyClass = "donation-page",
                CanonicalPath = canonical,
                Description = goal?.Summary is { Length: > 0 } summary ? summary : null,
                Image = goal != null && SafeImage(goal.ImageUrl) ? goal.ImageUrl : null,
                Robots = status == StatusCodes.Status200OK ? null : "noindex,follow"
            });

        private async Task ListAsync(HttpContext http)
        {
            var html = new StringBuilder($"<h1>{E(T["donationgoals.public.title"])}</h1>");
            var goals = _donations.Goals.Where(goal => goal.IsOpen).OrderByDescending(_donations.Accepts).ToList();
            if (goals.Count == 0)
                html.Append($"<p>{E(T["donationgoals.public.none"])}</p>");
            else
                html.Append($"<div class=\"dg-list\">{string.Concat(goals.Select(goal => Card(goal, http.Request.PathBase.Value ?? string.Empty, "h2")))}</div>");
            await WriteAsync(http, T["donationgoals.public.title"], html.ToString(), canonical: DonationService.Url);
        }

        private Task MissingAsync(HttpContext http)
            => WriteAsync(http, T["donationgoals.public.title"], $"<h1>{E(T["donationgoals.public.title"])}</h1><p>{E(T["donationgoals.public.missing"])}</p><p><a href=\"{E(http.Request.PathBase + DonationService.Url)}\">{E(T["donationgoals.public.all"])}</a></p>", status: StatusCodes.Status404NotFound);

        private async Task GoalAsync(HttpContext http, string slug, string? problem)
        {
            if (_donations.Find(slug) is not { } goal)
            {
                await MissingAsync(http);
                return;
            }

            var html = new StringBuilder($"<h1><bdi>{E(goal.Title)}</bdi></h1>{Image(goal)}");
            if (problem != null)
                html.Append($"<p class=\"dg-notice dg-error\" role=\"alert\">{E(problem)}</p>");
            html.Append($"<section class=\"dg-box\">{Bar(goal)}{EndText(goal)}");
            if (_donations.Accepts(goal))
                html.Append(Form(http, goal));
            html.Append("</section>");
            var text = goal.Description.Trim().Length > 0 ? goal.Description.Trim() : goal.Summary;
            if (text.Length > 0)
                html.Append($"<p class=\"dg-text\" dir=\"auto\">{E(text)}</p>");
            if (goal.ShowSupporters)
            {
                html.Append($"<section class=\"dg-box\"><h2>{E(T["donationgoals.public.top"])}</h2>{Supporters(goal.Id, 10)}</section>");
                var recent = _donations.Recent(goal.Id, 10);
                if (recent.Count > 0)
                {
                    html.Append($"<section class=\"dg-box\"><h2>{E(T["donationgoals.public.recent"])}</h2><ol class=\"dg-people\">");
                    foreach (var entry in recent)
                        html.Append($"<li><div class=\"dg-who\"><bdi><strong>{E(entry.Name.Length > 0 ? entry.Name : T["donationgoals.public.anonymous"])}</strong></bdi> <span class=\"dg-muted\">{E(T.Date(entry.CreatedAt, "d"))}</span>{(entry.Message.Length > 0 ? $"<p dir=\"auto\">{E(entry.Message)}</p>" : "")}</div><span>{E(Money(entry.Amount))}</span></li>");
                    html.Append("</ol></section>");
                }
            }

            html.Append($"<p><a href=\"{E(http.Request.PathBase + DonationService.Url)}\">{E(T["donationgoals.public.all"])}</a></p>");
            http.Response.Headers.CacheControl = "private, no-store";
            await WriteAsync(http, goal.Title, html.ToString(), goal, problem == null ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity, DonationService.UrlOf(goal));
        }

        private string Form(HttpContext http, DonationGoal goal)
        {
            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            var choices = goal.Choices();
            var html = new StringBuilder($"<form class=\"dg-form\" method=\"post\" action=\"{E(http.Request.PathBase + DonationService.UrlOf(goal))}\" hx-boost=\"false\"><input type=\"hidden\" name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\" />");
            if (choices.Count > 0)
            {
                html.Append($"<fieldset><legend>{E(T["donationgoals.form.choose"])}</legend><div class=\"dg-choices\">");
                for (var i = 0; i < choices.Count; i++)
                    html.Append($"<label class=\"dg-choice\"><input type=\"radio\" name=\"choice\" value=\"{choices[i].ToString("0.##", CultureInfo.InvariantCulture)}\"{(i == 0 ? " checked" : "")} /><span>{E(Money(choices[i]))}</span></label>");
                html.Append("</div></fieldset>");
            }

            html.Append($"<div class=\"dg-field\"><label class=\"dg-label\" for=\"dg-amount\">{E(T[choices.Count > 0 ? "donationgoals.form.custom" : "donationgoals.form.amount"])}</label><input id=\"dg-amount\" name=\"amount\" type=\"text\" inputmode=\"decimal\" autocomplete=\"off\" dir=\"ltr\" maxlength=\"20\"{(choices.Count == 0 ? " required" : "")} />");
            if (goal.MinAmount > 0)
                html.Append($"<span class=\"dg-muted\">{E(T.Get("donationgoals.form.min", new { amount = Money(goal.MinAmount) }))}</span>");
            html.Append($"</div><button type=\"submit\">{E(T["donationgoals.form.next"])}</button><p class=\"dg-muted\">{E(T["donationgoals.form.help"])}</p></form>");
            return html.ToString();
        }

        private async Task GiveAsync(HttpContext http, string slug)
        {
            try
            {
                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await GoalAsync(http, slug, T["donationgoals.problem.expired"]);
                return;
            }

            if (_donations.Find(slug) is not { } goal)
            {
                await MissingAsync(http);
                return;
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var typed = form["amount"].ToString().Trim();
            var amount = DonationService.ReadAmount(typed.Length > 0 ? typed : form["choice"].ToString());
            if (!_donations.Accepts(goal) || _context.Plugins.Get<IShop>() is not { } shop)
                await GoalAsync(http, slug, T["donationgoals.public.closed"]);
            else if (amount == null)
                await GoalAsync(http, slug, T["donationgoals.problem.amount"]);
            else if (amount < goal.MinAmount)
                await GoalAsync(http, slug, T.Get("donationgoals.form.min", new { amount = Money(goal.MinAmount) }));
            else if (!await shop.AddOpenPriceAsync(http, goal.ProductId, amount.Value))
                await GoalAsync(http, slug, T["donationgoals.problem.amount"]);
            else
                http.Response.Redirect(http.Request.PathBase + "/shop/checkout");
        }
    }
}
