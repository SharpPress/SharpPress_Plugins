using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Replies
{
    public sealed class RepliesEndpoints
    {
        public const string SubmitAddress = "/replies/submit";
        public const string HoneypotField = "website";

        private const string Style = """
            <style>
            .rp-section { margin-block: 32px; max-width: 42rem; }
            .rp-section h2 { margin: 0 0 16px; font-size: 1.25rem; }
            .rp-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 14px; }
            .rp-item { padding: 12px 14px; border: 1px solid color-mix(in srgb, currentColor 16%, transparent); border-radius: 10px; }
            .rp-item .rp-item { margin-top: 12px; margin-inline-start: 18px; }
            .rp-meta { font-size: 0.875rem; opacity: 0.75; margin: 0 0 6px; }
            .rp-body { margin: 0; white-space: pre-wrap; overflow-wrap: anywhere; }
            .rp-reply > summary { cursor: pointer; font-size: 0.9375rem; margin-top: 8px; color: var(--accent, #2f5f98); }
            .rp-form { display: grid; gap: 12px; margin-top: 12px; }
            .rp-form label { display: grid; gap: 6px; font-weight: 600; }
            .rp-form input, .rp-form textarea {
                width: 100%; box-sizing: border-box; padding: 10px 12px; font: inherit; font-weight: 400; color: inherit;
                background: transparent; border: 1px solid color-mix(in srgb, currentColor 30%, transparent); border-radius: 8px;
            }
            .rp-form textarea { min-height: 7rem; resize: vertical; }
            .rp-trap { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; border: 0; overflow: hidden; clip: rect(0 0 0 0); clip-path: inset(50%); white-space: nowrap; }
            .rp-submit { justify-self: start; padding: 10px 20px; font: inherit; font-weight: 600; cursor: pointer; color: #fff; background: var(--accent, #2f5f98); border: 0; border-radius: 8px; }
            .rp-page { box-sizing: border-box; max-width: 36rem; margin: 0 auto; padding: 32px 16px; }
            .rp-page h1 { margin: 0 0 12px; }
            .rp-page p { margin: 0 0 16px; }
            .rp-form input, .rp-form textarea { transition: border-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .rp-form input:focus, .rp-form textarea:focus { border-color: var(--accent, #2f5f98); }
            .rp-submit { transition: transform 80ms cubic-bezier(0.2, 0, 0, 1), box-shadow 200ms cubic-bezier(0.2, 0, 0, 1), background-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .rp-submit:not(:disabled):active { transform: scale(0.97); }
            .rp-item { transition: border-color 150ms cubic-bezier(0.2, 0, 0, 1); }
            .rp-reply > summary { transition: color 150ms cubic-bezier(0.2, 0, 0, 1); }
            @media (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference) { .rp-submit:not(:disabled):hover { transform: translateY(-1px); box-shadow: 0 2px 6px rgb(0 0 0 / 0.12); } .rp-item:hover { border-color: color-mix(in srgb, currentColor 30%, transparent); } }
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly CommentService _comments;
        private readonly RateLimiter _limiter;

        public RepliesEndpoints(IPluginContext context, CommentService comments, RateLimiter limiter)
        {
            _context = context;
            _comments = comments;
            _limiter = limiter;
        }

        public void Map()
        {
            _context.MapPost(SubmitAddress, SubmitAsync);
        }

        public static string Render(ITranslator t, HttpContext? http, int postId, IReadOnlyList<Comment> approved, string? signedInName)
        {
            var thread = CommentRules.BuildThread(approved);
            var token = string.Empty;
            if (http != null)
            {
                var antiforgery = http.RequestServices.GetService<IAntiforgery>();
                if (antiforgery != null)
                    token = antiforgery.GetAndStoreTokens(http).RequestToken ?? string.Empty;
            }

            var list = thread.Count == 0
                ? $"<p class=\"rp-meta\">{WebUtility.HtmlEncode(t["replies.public.none"])}</p>"
                : "<ol class=\"rp-list\">" + string.Concat(thread.Select(item => RenderItem(t, item, postId, token, signedInName))) + "</ol>";

            return Style + $"""
                <section class="rp-section" aria-labelledby="rp-title-{postId}">
                  <h2 id="rp-title-{postId}">{WebUtility.HtmlEncode(t["replies.public.title"])}</h2>
                  {list}
                  <details class="rp-reply" open>
                    <summary>{WebUtility.HtmlEncode(t["replies.public.leave"])}</summary>
                    {RenderForm(t, postId, 0, token, signedInName)}
                  </details>
                </section>
                """;
        }

        private static string RenderItem(ITranslator t, ThreadItem item, int postId, string token, string? signedInName)
        {
            var comment = item.Comment;
            var author = string.IsNullOrEmpty(comment.UserName) ? comment.AuthorName : comment.UserName;
            var reply = item.Depth + 1 < CommentRules.MaxDepth
                ? $"<details class=\"rp-reply\"><summary>{WebUtility.HtmlEncode(t["replies.public.reply"])}</summary>{RenderForm(t, postId, comment.Id, token, signedInName)}</details>"
                : string.Empty;
            return $"<li class=\"rp-item\"><p class=\"rp-meta\"><strong>{WebUtility.HtmlEncode(author)}</strong> · {WebUtility.HtmlEncode(t.Date(comment.CreatedAt, "g"))}</p><p class=\"rp-body\">{WebUtility.HtmlEncode(comment.Body)}</p>{reply}</li>";
        }

        private static string RenderForm(ITranslator t, int postId, int parentId, string token, string? signedInName)
        {
            var nameValue = string.IsNullOrEmpty(signedInName) ? string.Empty : $" value=\"{WebUtility.HtmlEncode(signedInName)}\"";
            return $"""
                <form class="rp-form" method="post" action="{SubmitAddress}">
                  <input type="hidden" name="__RequestVerificationToken" value="{WebUtility.HtmlEncode(token)}" />
                  <input type="hidden" name="postId" value="{postId}" />
                  <input type="hidden" name="parentId" value="{parentId}" />
                  <label><span>{t["replies.form.name"]}</span><input name="name" maxlength="{CommentRules.MaxNameLength}" required autocomplete="name"{nameValue} /></label>
                  <label><span>{t["replies.form.email"]}</span><input name="email" type="email" dir="ltr" maxlength="{CommentRules.MaxEmailLength}" autocomplete="email" /></label>
                  <label><span>{t["replies.form.body"]}</span><textarea name="body" maxlength="{CommentRules.MaxBodyLength}" required></textarea></label>
                  <label class="rp-trap" aria-hidden="true">Website<input name="{HoneypotField}" tabindex="-1" autocomplete="off" /></label>
                  <button class="rp-submit" type="submit">{t["replies.form.send"]}</button>
                </form>
                """;
        }

        private async Task SubmitAsync(HttpContext http)
        {
            var t = RepliesPlugin.Context!.Translations;
            var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                await Page(http, false, t["replies.error.expired"], StatusCodes.Status400BadRequest);
                return;
            }

            var form = await http.Request.ReadFormAsync();
            if (!string.IsNullOrWhiteSpace(form[HoneypotField]))
            {
                await Page(http, true, t["replies.result.pending"], StatusCodes.Status200OK);
                return;
            }

            var settings = _context.Settings.Get<RepliesSettings>();
            var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!_limiter.TryHit(address, settings.MaxPerHour))
            {
                await Page(http, false, t["replies.error.rateLimit"], StatusCodes.Status429TooManyRequests);
                return;
            }

            if (!int.TryParse(form["postId"], out var postId) || await http.RequestServices.GetRequiredService<IPostService>().GetPostByIdAsync(postId) is not { } post || post.Status != PostStatus.Published)
            {
                await Page(http, false, t["replies.error.post"], StatusCodes.Status404NotFound);
                return;
            }

            var parentId = int.TryParse(form["parentId"], out var parsedParent) ? parsedParent : 0;
            if (parentId != 0)
            {
                var parent = await _comments.FindAsync(parentId);
                if (parent == null || parent.PostId != postId || parent.Status != CommentStatus.Approved)
                    parentId = 0;
            }

            var signedIn = await http.RequestServices.GetRequiredService<IUserService>().GetUserAsync(http.User);
            var userName = signedIn?.Username ?? string.Empty;
            var name = string.IsNullOrEmpty(userName) ? form["name"].ToString().Trim() : userName;
            var email = signedIn?.Email ?? form["email"].ToString().Trim();
            var body = form["body"].ToString().Trim();

            var problems = CommentRules.Validate(name, email, body);
            if (problems.Count > 0)
            {
                await Page(http, false, t[problems[0]], StatusCodes.Status400BadRequest);
                return;
            }

            var status = CommentRules.InitialStatus(settings.HoldForApproval);
            await _comments.SubmitAsync(postId, parentId, name, email, userName, body, status, DateTime.UtcNow);
            await AlertAsync(http, post.Title, name, body, status);
            await Page(http, true, t[status == CommentStatus.Pending ? "replies.result.pending" : "replies.result.posted"], StatusCodes.Status200OK);
        }

        private async Task AlertAsync(HttpContext http, string postTitle, string name, string body, CommentStatus status)
        {
            try
            {
                await _context.Plugins.BroadcastAsync("site.alert", new
                {
                    kind = "comment",
                    title = _context.Translations["replies.menu"],
                    lines = new[] { postTitle, name, body },
                    url = _context.Pages.SiteUrl(http).TrimEnd('/') + (status == CommentStatus.Pending ? "/admin/replies?status=pending" : "/admin/replies")
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogWarning($"Replies: an alert was not passed on: {ex.Message}");
            }
        }

        private async Task Page(HttpContext http, bool ok, string text, int status)
        {
            var t = RepliesPlugin.Context!.Translations;
            var title = ok ? t["replies.result.title"] : t["replies.error.title"];
            var body = Style + $"""
                <section class="rp-page">
                  <h1>{WebUtility.HtmlEncode(title)}</h1>
                  <p>{WebUtility.HtmlEncode(text)}</p>
                  <a href="/">{t["replies.result.back"]}</a>
                </section>
                """;
            await _context.Pages.WriteAsync(http, title, body, status);
        }
    }
}
