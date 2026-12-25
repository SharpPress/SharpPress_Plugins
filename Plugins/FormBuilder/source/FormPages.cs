using System.Net;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace FormBuilder
{
    public sealed class FormPages
    {
        public const string Url = "/forms";
        public const string Trap = "fb-website";
        private const long Drained = 100L * 1024 * 1024;

        private const string Style = """
            <style>
            .fb{--fb-accent:var(--accent,var(--site-accent,#2f5f98));--fb-line:var(--border,color-mix(in srgb,currentColor 26%,transparent));display:grid;gap:18px;max-width:40rem;margin:0 0 1.5rem}
            .fb *{box-sizing:border-box}
            .fb :is(p,h2,h3,fieldset){margin:0}
            .fb-page{box-sizing:border-box;width:min(100%,44rem);margin:0 auto;padding:24px 16px 48px;display:grid;gap:18px}
            .fb-page :is(h1,p){margin:0}
            .fb-field{display:grid;gap:6px;min-width:0;border:0;padding:0}
            .fb-field>:is(label,legend){font-weight:600;padding:0}
            .fb-field legend{margin-block-end:6px}
            .fb-need{color:#c62f2f}
            .fb :is(input:not([type=checkbox]):not([type=radio]),select,textarea){width:100%;min-height:44px;padding:10px 12px;font:inherit;color:inherit;background:var(--surface,transparent);border:1px solid var(--fb-line);border-radius:var(--radius-small,8px)}
            .fb textarea{min-height:8rem;resize:vertical}
            .fb :is(input,select,textarea):focus-visible{outline:2px solid var(--fb-accent);outline-offset:1px}
            .fb [aria-invalid=true]{border-color:#c62f2f}
            .fb-options{display:grid;gap:4px}
            .fb-choice{display:flex;gap:10px;align-items:flex-start;min-height:32px;padding:4px 0;cursor:pointer}
            .fb-choice input{flex:none;width:20px;height:20px;margin:2px 0;accent-color:var(--fb-accent)}
            .fb-help{font-size:.9rem;opacity:.8}
            .fb-error{color:#c62f2f;font-size:.92rem;font-weight:600}
            [data-theme=dark] .fb-error,[data-theme=dark] .fb-need{color:#ff8f87}
            .fb-text{white-space:pre-line;overflow-wrap:anywhere}
            .fb-trap{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap}
            .fb button,.fb-page a.fb-button{display:inline-block;justify-self:start;min-height:44px;padding:10px 24px;color:var(--on-accent,#fff);background:var(--fb-accent);border:1px solid var(--fb-accent);border-radius:var(--radius-small,8px);font:inherit;font-weight:600;text-decoration:none;cursor:pointer}
            .fb-notice{padding:12px 16px;border:1px solid var(--fb-line,currentColor);border-inline-start:4px solid var(--accent,var(--site-accent,#2f5f98));border-radius:var(--radius-small,8px)}
            .fb-notice.fb-bad{border-inline-start-color:#c62f2f}
            </style>
            """;

        private readonly IPluginContext _context;
        private readonly FormService _forms;
        private readonly SendLimit _limit;

        public FormPages(IPluginContext context, FormService forms, SendLimit limit)
        {
            _context = context;
            _forms = forms;
            _limit = limit;
        }

        private ITranslator T => _context.Translations;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static string UrlOf(BuiltForm form) => $"{Url}/{Uri.EscapeDataString(form.Slug)}";

        public void Map()
        {
            _context.MapGet(Url + "/{slug}", ShowAsync);
            _context.MapPost(Url + "/{slug}", SendAsync);
            _context.MapGet("/admin/forms/file/{id:int}", FileAsync);
            var accessor = _context.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            _context.Filters.AddShortcode("form", shortcode =>
                _forms.Find(shortcode.Attributes.GetValueOrDefault("name") ?? string.Empty) is { } form && accessor.HttpContext is { } http ? Style + Form(http, form, http.User.Identity?.IsAuthenticated == true) : string.Empty);
        }

        private static async Task<User?> UserAsync(HttpContext http)
            => http.User.Identity?.IsAuthenticated == true ? await http.RequestServices.GetRequiredService<IUserService>().GetUserAsync(http.User) is { } user && user.Roles != UserRole.Banned ? user : null : null;

        private string SignIn(HttpContext http, BuiltForm form)
            => $"<p>{E(T["formbuilder.public.signIn"])}</p><p><a class=\"fb-button\" href=\"{E(http.Request.PathBase)}/login?returnUrl={Uri.EscapeDataString(http.Request.PathBase + UrlOf(form))}\">{E(T["formbuilder.public.signInButton"])}</a></p>";

        private string Form(HttpContext http, BuiltForm form, bool signedIn, IFormCollection? given = null, IReadOnlyDictionary<string, string>? problems = null)
        {
            if (!form.IsOpen)
                return $"<p class=\"fb-notice\">{E(T["formbuilder.problem.closed"])}</p>";
            if ((form.SignedInOnly || form.OncePerUser) && !signedIn)
                return SignIn(http, form);
            var fields = form.FieldList();
            if (fields.Count == 0)
                return string.Empty;

            var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
            var upload = fields.Any(field => field.Type == "file") ? " enctype=\"multipart/form-data\"" : "";
            var html = new StringBuilder($"<form class=\"fb\" method=\"post\" action=\"{E(http.Request.PathBase + UrlOf(form))}\"{upload} hx-boost=\"false\"><input type=\"hidden\" name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\" />");
            foreach (var field in fields)
                html.Append(FieldHtml(form, field, given?[FormService.InputPrefix + field.Key].Where(value => value != null).Select(value => value!).ToList() ?? new List<string>(), problems?.GetValueOrDefault(field.Key)));
            html.Append($"<label class=\"fb-trap\" aria-hidden=\"true\">Website<input name=\"{Trap}\" tabindex=\"-1\" autocomplete=\"off\" /></label><button type=\"submit\">{E(form.ButtonText.Length > 0 ? form.ButtonText : T["formbuilder.public.send"])}</button></form>");
            return html.ToString();
        }

        private string FieldHtml(BuiltForm form, FormField field, IReadOnlyList<string> given, string? problem)
        {
            if (field.Type == "heading")
                return $"<div><h3 dir=\"auto\">{E(field.Label)}</h3>{(field.Help.Length > 0 ? $"<p class=\"fb-help\" dir=\"auto\">{E(field.Help)}</p>" : "")}</div>";

            var id = $"fb-{form.Id}-{field.Key}";
            var name = FormService.InputPrefix + field.Key;
            var value = given.FirstOrDefault() ?? string.Empty;
            var need = field.Required ? $" <span class=\"fb-need\" aria-hidden=\"true\">*</span>" : "";
            var described = string.Join(' ', new[] { field.Help.Length > 0 || field.Type == "file" ? id + "-help" : "", problem != null ? id + "-error" : "" }.Where(part => part.Length > 0));
            var common = (field.Required ? " required" : "") + (described.Length > 0 ? $" aria-describedby=\"{described}\"" : "") + (problem != null ? " aria-invalid=\"true\"" : "");
            var settings = _context.Settings.Get<FormBuilderSettings>();
            var help = field.Help;
            if (field.Type == "file")
                help = string.Join(' ', new[] { help, T.Get("formbuilder.public.fileHelp", new { size = T.Number(settings.MaxFileMb), types = string.Join(", ", settings.Extensions().Select(type => type.TrimStart('.'))) }) }.Where(part => part.Length > 0));
            var after = (help.Length > 0 ? $"<p class=\"fb-help\" id=\"{id}-help\" dir=\"auto\">{E(help)}</p>" : "") + (problem != null ? $"<p class=\"fb-error\" id=\"{id}-error\">{E(T["formbuilder.problem." + problem])}</p>" : "");

            if (field.Type is "radio" or "checkboxes")
            {
                var type = field.Type == "radio" ? "radio" : "checkbox";
                var options = string.Concat(field.Options.Select(option => $"<label class=\"fb-choice\"><input type=\"{type}\" name=\"{name}\" value=\"{E(option)}\"{(given.Contains(option) ? " checked" : "")}{(type == "radio" && field.Required ? " required" : "")} /><span dir=\"auto\">{E(option)}</span></label>"));
                return $"<fieldset class=\"fb-field\"{(described.Length > 0 ? $" aria-describedby=\"{described}\"" : "")}><legend><bdi>{E(field.Label)}</bdi>{need}</legend><div class=\"fb-options\">{options}</div>{after}</fieldset>";
            }

            if (field.Type == "agree")
                return $"<div class=\"fb-field\"><label class=\"fb-choice\" style=\"font-weight:400\"><input id=\"{id}\" type=\"checkbox\" name=\"{name}\" value=\"1\"{(value == "1" ? " checked" : "")}{common} /><span><bdi>{E(field.Label)}</bdi>{need}</span></label>{after}</div>";

            var input = field.Type switch
            {
                "textarea" => $"<textarea id=\"{id}\" name=\"{name}\" maxlength=\"10000\" dir=\"auto\"{common}>{E(value)}</textarea>",
                "select" => $"<select id=\"{id}\" name=\"{name}\"{common}><option value=\"\">{E(T["formbuilder.public.choose"])}</option>{string.Concat(field.Options.Select(option => $"<option{(option == value ? " selected" : "")}>{E(option)}</option>"))}</select>",
                "file" => $"<input id=\"{id}\" name=\"{name}\" type=\"file\" accept=\"{E(string.Join(',', settings.Extensions()))}\"{common} />",
                "email" => $"<input id=\"{id}\" name=\"{name}\" type=\"email\" maxlength=\"200\" autocomplete=\"email\" dir=\"ltr\" value=\"{E(value)}\"{common} />",
                "tel" => $"<input id=\"{id}\" name=\"{name}\" type=\"tel\" maxlength=\"30\" autocomplete=\"tel\" dir=\"ltr\" value=\"{E(value)}\"{common} />",
                "number" => $"<input id=\"{id}\" name=\"{name}\" type=\"text\" inputmode=\"decimal\" maxlength=\"30\" dir=\"ltr\" value=\"{E(value)}\"{common} />",
                "date" => $"<input id=\"{id}\" name=\"{name}\" type=\"date\" value=\"{E(value)}\"{common} />",
                _ => $"<input id=\"{id}\" name=\"{name}\" type=\"text\" maxlength=\"500\" dir=\"auto\" value=\"{E(value)}\"{common} />"
            };
            return $"<div class=\"fb-field\"><label for=\"{id}\"><bdi>{E(field.Label)}</bdi>{need}</label>{input}{after}</div>";
        }

        private Task WriteAsync(HttpContext http, BuiltForm? form, string body, int status = StatusCodes.Status200OK)
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var title = form?.Title ?? T["formbuilder.menu"];
            return _context.Pages.WritePageAsync(http, new PluginPage
            {
                Title = title,
                Body = Style + $"<div class=\"fb-page\"><h1><bdi>{E(title)}</bdi></h1>{body}</div>",
                StatusCode = status,
                BodyClass = "form-page",
                CanonicalPath = form != null ? UrlOf(form) : null,
                Robots = status == StatusCodes.Status200OK && form is { IsOpen: true } && http.Request.QueryString.Value is not { Length: > 0 } ? null : "noindex,follow"
            });
        }

        private static string Text(string text) => text.Trim().Length > 0 ? $"<p class=\"fb-text\" dir=\"auto\">{E(text.Trim())}</p>" : string.Empty;

        private string Bad(string problem) => $"<p class=\"fb-notice fb-bad\" role=\"alert\">{E(T["formbuilder.problem." + problem])}</p>";

        private async Task ShowAsync(HttpContext http, string slug)
        {
            if (_forms.Find(slug) is not { } form)
            {
                await WriteAsync(http, null, $"<p>{E(T["formbuilder.problem.missing"])}</p>", StatusCodes.Status404NotFound);
                return;
            }

            if (http.Request.Query["sent"] == "1")
            {
                await WriteAsync(http, form, $"<div class=\"fb-notice\" role=\"status\">{Text(form.ThanksText.Trim().Length > 0 ? form.ThanksText : T["formbuilder.public.thanks"])}</div>");
                return;
            }

            var user = await UserAsync(http);
            if (form.OncePerUser && user != null && await _forms.HasSentAsync(form.Id, user.Username))
            {
                await WriteAsync(http, form, $"<p class=\"fb-notice\">{E(T["formbuilder.problem.once"])}</p>");
                return;
            }

            await WriteAsync(http, form, Text(form.Intro) + Form(http, form, user != null));
        }

        private async Task SendAsync(HttpContext http, string slug)
        {
            if (_forms.Find(slug) is not { } form)
            {
                await WriteAsync(http, null, $"<p>{E(T["formbuilder.problem.missing"])}</p>", StatusCodes.Status404NotFound);
                return;
            }

            var settings = _context.Settings.Get<FormBuilderSettings>();
            var files = form.FieldList().Count(field => field.Type == "file");
            var most = 2L * 1024 * 1024 + files * (settings.MaxFileMb + 1L) * 1024 * 1024;
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = most + Drained;
            var user = await UserAsync(http);
            IFormCollection given;
            try
            {
                if (http.Request.ContentLength > most)
                {
                    if (http.Request.ContentLength <= most + Drained)
                        await http.Request.Body.CopyToAsync(Stream.Null, http.RequestAborted);
                    throw new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge);
                }

                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                given = await http.Request.ReadFormAsync(http.RequestAborted);
            }
            catch (AntiforgeryValidationException)
            {
                await WriteAsync(http, form, Bad("expired") + Form(http, form, user != null), StatusCodes.Status400BadRequest);
                return;
            }
            catch (Exception ex) when (ex is BadHttpRequestException or InvalidDataException)
            {
                http.Response.Headers.Connection = "close";
                await WriteAsync(http, form, Bad("fileSize") + Form(http, form, user != null), StatusCodes.Status413PayloadTooLarge);
                return;
            }

            if (!string.IsNullOrWhiteSpace(given[Trap]))
            {
                http.Response.Redirect($"{http.Request.PathBase}{UrlOf(form)}?sent=1");
                return;
            }

            SentFile? Upload(string key) => given.Files.GetFile(FormService.InputPrefix + key) is { } file ? new SentFile(file.FileName, file.Length, target => file.CopyToAsync(target, http.RequestAborted)) : null;
            var address = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var result = await _forms.SendAsync(form, user?.Username ?? string.Empty, key => given[FormService.InputPrefix + key].Where(value => value != null).Select(value => value!).ToList(), Upload, () => _limit.TryHit(address, settings.MaxPerHour));
            if (result.Entry is { } entry)
            {
                await NotifyAsync(http, form, entry);
                http.Response.Redirect($"{http.Request.PathBase}{UrlOf(form)}?sent=1");
                return;
            }

            var status = result.Problem == "tooOften" ? StatusCodes.Status429TooManyRequests : StatusCodes.Status422UnprocessableEntity;
            var body = Bad(result.Problem ?? "fix");
            if (result.Problem is not ("once" or "closed"))
                body += Form(http, form, user != null, given, result.Problems);
            await WriteAsync(http, form, body, status);
        }

        public static string Shown(ITranslator t, BuiltForm form, FormAnswer answer)
            => form.FieldList().FirstOrDefault(field => field.Key == answer.Key)?.Type == "agree" ? t[answer.Value == "1" ? "formbuilder.yes" : "formbuilder.no"] : answer.Value;

        private async Task NotifyAsync(HttpContext http, BuiltForm form, BuiltFormEntry entry)
        {
            var link = $"{_context.Pages.SiteUrl(http).TrimEnd('/')}/admin/forms?entry={entry.Id}";
            var answers = entry.AnswerList().Where(answer => answer.Value.Length > 0).ToList();
            try
            {
                await _context.Plugins.BroadcastAsync("site.alert", new
                {
                    kind = "form",
                    title = form.Title,
                    lines = answers.Select(answer => $"{answer.Label}: {Shown(T, form, answer)}").ToArray(),
                    url = link
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogWarning($"Form Builder: an alert was not passed on: {ex.Message}");
            }

            if (_context.ServiceProvider.GetService<IEmailService>() is not { } email)
                return;
            var addresses = FormService.Emails(form.NotifyEmail);
            if (addresses.Count == 0)
                return;
            var subject = T.Get("formbuilder.mail.subject", new { title = form.Title });
            var body = MailBody(T, form, answers, link);
            _ = Task.Run(async () =>
            {
                foreach (var address in addresses)
                {
                    try
                    {
                        await email.SendAsync(address, subject, body, true).WaitAsync(TimeSpan.FromSeconds(20));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        _context.Logger.LogWarning($"Form Builder: an email was not sent: {ex.Message}");
                    }
                }
            });
        }

        public static string MailBody(ITranslator t, BuiltForm form, IEnumerable<FormAnswer> answers, string link)
        {
            var html = new StringBuilder($"<div dir=\"{(t.IsRightToLeft ? "rtl" : "ltr")}\" style=\"font-family:Tahoma,Arial,sans-serif;color:#222222;max-width:600px;margin:0 auto;line-height:1.7;\"><h2 style=\"font-size:18px;\">{E(form.Title)}</h2>");
            foreach (var answer in answers)
                html.Append($"<p><strong>{E(answer.Label)}</strong><br><span dir=\"auto\" style=\"white-space:pre-line;\">{E(Shown(t, form, answer))}</span></p>");
            return html.Append($"<p><a href=\"{E(link)}\">{E(t["formbuilder.mail.open"])}</a></p></div>").ToString();
        }

        private async Task FileAsync(HttpContext http, int id)
        {
            if (await UserAsync(http) is not { } user || !user.HasRole(UserRole.Admin) || await _forms.FileAsync(id) is not { } file)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            http.Response.ContentType = "application/octet-stream";
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(file.Name);
            http.Response.Headers.ContentDisposition = disposition.ToString();
            await http.Response.SendFileAsync(file.Path, http.RequestAborted);
        }
    }
}
