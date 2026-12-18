using System.Globalization;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;

namespace RankRun
{
    public sealed class RankEditor : IProductEditorSection
    {
        public static readonly TimeSpan ServerCache = TimeSpan.FromMinutes(5);

        private readonly RankService _service;
        private readonly ITranslator _t;
        private readonly Func<DateTime> _clock;
        private IReadOnlyList<GameServer>? _servers;
        private DateTime _loadedAt;

        public RankEditor(RankService service, ITranslator translations, Func<DateTime> clock)
        {
            _service = service;
            _t = translations;
            _clock = clock;
        }

        public string Key => "rankrun";
        public string Title => _t["rankrun.editor.title"];

        public async Task<(IReadOnlyList<GameServer> Servers, string? Problem)> ServersAsync()
        {
            if (_servers != null && _clock() - _loadedAt < ServerCache)
                return (_servers, null);
            try
            {
                _servers = await _service.Servers.ServersAsync(CancellationToken.None);
                _loadedAt = _clock();
                return (_servers, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
            {
                return (Array.Empty<GameServer>(), ex.Message);
            }
        }

        public void Forget() => _servers = null;

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public async Task<string> HtmlAsync(Product product)
        {
            var rank = product.Id > 0 ? await _service.ProductAsync(product.Id) : null;
            var (servers, problem) = await ServersAsync();
            var html = new StringBuilder();
            html.Append($"<p class=\"field-help\">{E(_t["rankrun.editor.help"])}</p>");

            html.Append("<div class=\"field\">");
            html.Append($"<label for=\"rr-server\">{E(_t["rankrun.editor.server"])}</label>");
            if (servers.Count > 0)
            {
                html.Append("<select id=\"rr-server\" name=\"rankrunServer\"><option value=\"\"></option>");
                var known = false;
                foreach (var server in servers)
                {
                    var selected = rank?.Server == server.Identifier;
                    known |= selected;
                    html.Append($"<option value=\"{E(server.Identifier)}\"{(selected ? " selected" : "")}>{E(server.Name)} ({E(server.Identifier)})</option>");
                }
                if (!known && rank is { Server.Length: > 0 })
                    html.Append($"<option value=\"{E(rank.Server)}\" selected>{E(rank.ServerName.Length > 0 ? rank.ServerName : rank.Server)} ({E(rank.Server)})</option>");
                html.Append("</select>");
            }
            else
            {
                html.Append($"<input id=\"rr-server\" name=\"rankrunServer\" value=\"{E(rank?.Server)}\" maxlength=\"64\" dir=\"ltr\" placeholder=\"1a85a183\" />");
                html.Append($"<p class=\"field-help\">{E(problem == null ? _t["rankrun.editor.noServers"] : _t.Get("rankrun.editor.serversFailed", new { error = problem }))}</p>");
            }
            html.Append("</div>");

            void Area(string name, string label, string help, string? value)
            {
                html.Append($"<div class=\"field\"><label for=\"rr-{name}\">{E(_t[label])}</label>");
                html.Append($"<textarea id=\"rr-{name}\" name=\"rankrun{name}\" rows=\"4\" dir=\"ltr\" spellcheck=\"false\" aria-describedby=\"rr-{name}-help\">{E(value)}</textarea>");
                html.Append($"<p class=\"field-help\" id=\"rr-{name}-help\">{E(_t[help])}</p></div>");
            }

            Area("Commands", "rankrun.editor.commands", "rankrun.editor.commandsHelp", rank?.Commands);
            Area("Undo", "rankrun.editor.undo", "rankrun.editor.undoHelp", rank?.UndoCommands);
            html.Append($"<div class=\"field\"><label for=\"rr-days\">{E(_t["rankrun.editor.days"])}</label>");
            html.Append($"<input id=\"rr-days\" name=\"rankrunDays\" type=\"number\" min=\"0\" max=\"3650\" value=\"{(rank?.Days ?? 0).ToString(CultureInfo.InvariantCulture)}\" dir=\"ltr\" aria-describedby=\"rr-days-help\" />");
            html.Append($"<p class=\"field-help\" id=\"rr-days-help\">{E(_t["rankrun.editor.daysHelp"])}</p></div>");
            Area("Expire", "rankrun.editor.expire", "rankrun.editor.expireHelp", rank?.ExpireCommands);
            return html.ToString();
        }

        public async Task<string?> SaveAsync(Product product, IFormCollection form)
        {
            if (!form.ContainsKey("rankrunCommands"))
                return null;

            var server = form["rankrunServer"].ToString().Trim();
            var (servers, _) = await ServersAsync();
            var name = servers.FirstOrDefault(item => item.Identifier == server)?.Name ?? string.Empty;
            var days = int.TryParse(form["rankrunDays"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            return await _service.SaveProductAsync(product.Id, server, name, form["rankrunCommands"].ToString(), form["rankrunUndo"].ToString(), days, form["rankrunExpire"].ToString());
        }
    }
}
