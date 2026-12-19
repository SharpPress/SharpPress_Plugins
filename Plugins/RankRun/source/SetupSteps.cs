using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using DigiShop;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace RankRun
{
    public enum KeyCheck
    {
        NoKey,
        Ok,
        Rejected,
        Unreachable
    }

    public static class SetupHtml
    {
        public static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        public static string SaveAction(SetupPageRequest request) => E(request.Http.Request.PathBase + "/admin/setup?handler=Save");

        public static async Task<(KeyCheck Result, IReadOnlyList<GameServer> Servers)> CheckAsync(IGameServers servers, string key)
        {
            if (key.Trim().Length == 0)
                return (KeyCheck.NoKey, Array.Empty<GameServer>());
            try
            {
                return (KeyCheck.Ok, await servers.ServersAsync(CancellationToken.None));
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (KeyCheck.Rejected, Array.Empty<GameServer>());
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                return (KeyCheck.Unreachable, Array.Empty<GameServer>());
            }
        }
    }

    public sealed class ConnectStep : ISetupPage
    {
        private readonly IPluginSettings _settings;
        private readonly RankService _service;
        private readonly IGameServers _servers;
        private readonly ITranslator _t;
        private readonly Action _forget;

        public ConnectStep(IPluginSettings settings, RankService service, ITranslator translations, Action forget)
        {
            _settings = settings;
            _service = service;
            _servers = service.Servers;
            _t = translations;
            _forget = forget;
        }

        public string Key => "connect";
        public string Title => "rankrun.setup.connect.title";

        public async Task<string> HtmlAsync(SetupPageRequest request)
        {
            var settings = _settings.Get<RankRunSettings>();
            var (result, servers) = await SetupHtml.CheckAsync(_servers, settings.ApiKey);
            var chosen = request.Posted("rrServer") ?? settings.DefaultServer;
            var html = new StringBuilder();
            html.Append("<div class=\"rr-setup\">");
            html.Append($"<p>{SetupHtml.E(_t["rankrun.setup.connect.intro"])}</p>");
            html.Append("<div class=\"field\">");
            html.Append($"<label for=\"rr-key\">{SetupHtml.E(_t["rankrun.settings.apiKey"])}</label>");
            html.Append("<div class=\"rr-key-row\">");
            html.Append($"<input id=\"rr-key\" name=\"rrKey\" type=\"password\" autocomplete=\"off\" spellcheck=\"false\" dir=\"ltr\" placeholder=\"ptlc_...\" value=\"{SetupHtml.E(request.Posted("rrKey"))}\" aria-describedby=\"rr-key-help\" />");
            html.Append($"<button type=\"submit\" class=\"btn\" name=\"{ISetupPage.StayField}\" value=\"1\" formaction=\"{SetupHtml.SaveAction(request)}\" formnovalidate>{SetupHtml.E(_t["rankrun.setup.connect.check"])}</button>");
            html.Append("</div>");
            html.Append($"<p class=\"field-help\" id=\"rr-key-help\">{SetupHtml.E(_t["rankrun.setup.connect.keyHelp"])} <a href=\"https://pufferland.ir/docs\" target=\"_blank\" rel=\"noopener\">pufferland.ir/docs</a></p>");
            if (settings.ApiKey.Length > 0)
                html.Append($"<p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.connect.keySaved"])}</p>");
            html.Append("</div>");

            switch (result)
            {
                case KeyCheck.Ok when servers.Count > 0:
                    html.Append($"<fieldset class=\"field rr-servers\"><legend>{SetupHtml.E(_t["rankrun.setup.connect.pick"])}</legend>");
                    var first = servers.All(server => server.Identifier != chosen);
                    foreach (var server in servers)
                    {
                        var on = server.Identifier == chosen || (first && servers.Count == 1);
                        html.Append($"<label class=\"check rr-server\"><input type=\"radio\" name=\"rrServer\" value=\"{SetupHtml.E(server.Identifier)}\"{(on ? " checked" : string.Empty)} /> <span><strong dir=\"auto\">{SetupHtml.E(server.Name)}</strong> <code dir=\"ltr\">{SetupHtml.E(server.Identifier)}</code></span></label>");
                    }
                    html.Append("</fieldset>");
                    break;
                case KeyCheck.Ok:
                    html.Append($"<div class=\"alert alert-warning\" role=\"status\">{SetupHtml.E(_t["rankrun.setup.connect.none"])}</div>");
                    break;
                case KeyCheck.Rejected:
                    html.Append($"<div class=\"alert alert-danger\" role=\"alert\">{SetupHtml.E(_t["rankrun.setup.connect.rejected"])}</div>");
                    break;
                case KeyCheck.Unreachable:
                    html.Append($"<div class=\"alert alert-warning\" role=\"alert\">{SetupHtml.E(_t["rankrun.setup.connect.unreachable"])}</div>");
                    break;
            }

            html.Append($"<p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.connect.skipNote"])}</p>");
            html.Append("</div>");
            html.Append("<style>.rr-setup{display:grid;gap:1rem}.rr-setup>p{margin:0}.rr-key-row{display:flex;gap:.5rem;flex-wrap:wrap}.rr-key-row input{flex:1 1 14rem;min-inline-size:0}.rr-servers{display:grid;gap:.5rem;border:0;padding:0;margin:0}.rr-server{display:flex;gap:.6rem;align-items:center;padding:.75rem;border:1px solid var(--border);border-radius:var(--radius);min-block-size:44px}.rr-server:has(input:checked){border-color:var(--accent)}.rr-server code{opacity:.75}</style>");
            return html.ToString();
        }

        public async Task<IReadOnlyList<string>> SaveAsync(SetupPageRequest request)
        {
            var settings = _settings.Get<RankRunSettings>();
            var key = (request.Posted("rrKey") ?? string.Empty).Trim();
            if (key.Length > 0 && key != settings.ApiKey)
            {
                settings.ApiKey = key;
                _settings.Save(settings);
                _forget();
            }

            if (settings.ApiKey.Length == 0)
                return new[] { _t["rankrun.setup.connect.needKey"] };

            if (request.Posted(ISetupPage.StayField) != null)
                return Array.Empty<string>();

            var (result, servers) = await SetupHtml.CheckAsync(_servers, settings.ApiKey);
            if (result == KeyCheck.Rejected)
                return new[] { _t["rankrun.setup.connect.rejected"] };
            if (result == KeyCheck.Unreachable)
                return new[] { _t["rankrun.setup.connect.unreachable"] };
            if (servers.Count == 0)
                return new[] { _t["rankrun.setup.connect.none"] };

            var picked = request.Posted("rrServer");
            var server = servers.FirstOrDefault(item => item.Identifier == picked) ?? (servers.Count == 1 ? servers[0] : null);
            if (server == null)
                return new[] { _t["rankrun.setup.connect.pickOne"] };

            settings.DefaultServer = server.Identifier;
            settings.DefaultServerName = server.Name;
            _settings.Save(settings);
            await _service.UseServerWhereMissingAsync(server.Identifier, server.Name);
            return Array.Empty<string>();
        }
    }

    public sealed record RankRow(int ProductId, string Name, string Price, string Days, string Commands, string Undo, string Expire, bool Keep);

    public sealed class RanksStep : ISetupPage
    {
        public const string RanksCategory = "ranks";

        private readonly IPluginSettings _settings;
        private readonly RankService _service;
        private readonly Func<IShop?> _shop;
        private readonly ITranslator _t;

        public RanksStep(IPluginSettings settings, RankService service, Func<IShop?> shop, ITranslator translations)
        {
            _settings = settings;
            _service = service;
            _shop = shop;
            _t = translations;
        }

        public string Key => "ranks";
        public string Title => "rankrun.setup.ranks.title";

        private sealed record Draft(Product Product, RankProduct Rank, bool IsRank);

        private async Task<IReadOnlyList<Draft>> DraftsAsync(IShop shop)
        {
            var categories = await shop.CategoriesAsync();
            var ranksId = categories.FirstOrDefault(category => category.Slug == RanksCategory)?.Id ?? -1;
            var products = (await shop.ProductsAsync()).ToDictionary(product => product.Id);
            var list = new List<Draft>();
            foreach (var rank in await _service.ProductsAsync())
            {
                if (products.TryGetValue(rank.ProductId, out var product) && !product.IsActive)
                    list.Add(new Draft(product, rank, product.CategoryId == ranksId));
            }
            return list.OrderBy(draft => draft.Product.Price).ToList();
        }

        public static string CurrencyName(IShop shop)
        {
            var name = new string(shop.FormatMoney(0).Where(character => !char.IsDigit(character) && character is not ('.' or ',' or '٫' or '٬')).ToArray()).Trim();
            return name.Length > 0 ? name : shop.Currency;
        }

        public IReadOnlyList<RankRow> Defaults(string currency)
        {
            var toman = currency.Equals("IRT", StringComparison.OrdinalIgnoreCase) || currency.Equals("IRR", StringComparison.OrdinalIgnoreCase);
            var scale = currency.Equals("IRR", StringComparison.OrdinalIgnoreCase) ? 10 : 1;
            string Price(int dollars, int tomans) => (toman ? tomans * scale : dollars).ToString(CultureInfo.InvariantCulture);
            RankRow Row(string name, string group, string price, string days)
                => new(0, name, price, days, $"lp user {{player}} parent add {group}", string.Empty, string.Empty, true);
            return new[]
            {
                Row(_t["rankrun.setup.ranks.vip"], "vip", Price(5, 50000), "30"),
                Row(_t["rankrun.setup.ranks.mvp"], "mvp", Price(12, 120000), "30"),
                Row(_t["rankrun.setup.ranks.legend"], "legend", Price(25, 250000), "0")
            };
        }

        public static IReadOnlyList<RankRow> Posted(SetupPageRequest request)
        {
            if (request.Form == null)
                return Array.Empty<RankRow>();
            var indexes = request.Form.Keys.Where(key => key.StartsWith("rrName_", StringComparison.Ordinal))
                .Select(key => int.TryParse(key["rrName_".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : -1)
                .Where(index => index >= 0).Distinct().OrderBy(index => index);
            return indexes.Select(index =>
            {
                string Value(string name) => request.Posted($"{name}_{index}") ?? string.Empty;
                return new RankRow(int.TryParse(Value("rrId"), out var id) ? id : 0, Value("rrName").Trim(), Value("rrPrice").Trim(), Value("rrDays").Trim(),
                    Value("rrCommands"), Value("rrUndo"), Value("rrExpire"), request.Posted($"rrKeep_{index}") != null);
            }).ToList();
        }

        public async Task<string> HtmlAsync(SetupPageRequest request)
        {
            var shop = _shop();
            var html = new StringBuilder();
            if (shop == null)
                return $"<div class=\"alert alert-warning\">{SetupHtml.E(_t["rankrun.setup.ranks.noShop"])}</div>";

            var settings = _settings.Get<RankRunSettings>();
            var drafts = await DraftsAsync(shop);
            var rows = request.Form != null
                ? Posted(request)
                : drafts.Where(draft => draft.IsRank).Select(draft => new RankRow(draft.Product.Id, draft.Product.Name, draft.Product.Price.ToString("0.##", CultureInfo.InvariantCulture),
                    draft.Rank.Days.ToString(CultureInfo.InvariantCulture), draft.Rank.Commands, draft.Rank.UndoCommands, draft.Rank.ExpireCommands, true)).ToList();
            if (rows.Count == 0 && request.Form == null && (await _service.ProductsAsync()).Count == 0)
                rows = Defaults(shop.Currency);

            html.Append("<div class=\"rr-setup\">");
            html.Append($"<p>{SetupHtml.E(_t["rankrun.setup.ranks.intro"])}</p>");
            if (settings.DefaultServer.Length == 0)
                html.Append($"<div class=\"alert alert-warning\" role=\"status\">{SetupHtml.E(_t["rankrun.setup.ranks.noServer"])}</div>");
            else
                html.Append($"<p class=\"field-help\">{SetupHtml.E(_t.Get("rankrun.setup.ranks.server", new { name = settings.DefaultServerName.Length > 0 ? settings.DefaultServerName : settings.DefaultServer }))}</p>");

            var money = CurrencyName(shop);
            html.Append($"<div class=\"rr-ranks\" data-rr-ranks data-next=\"{rows.Count}\">");
            for (var index = 0; index < rows.Count; index++)
                html.Append(Row(rows[index], index.ToString(CultureInfo.InvariantCulture), money));
            html.Append("</div>");
            html.Append($"<template data-rr-template>{Row(new RankRow(0, string.Empty, string.Empty, "0", "lp user {player} parent add ", string.Empty, string.Empty, true), "__i__", money)}</template>");
            html.Append($"<p><button type=\"button\" class=\"btn\" data-rr-add>{SetupHtml.E(_t["rankrun.setup.ranks.add"])}</button></p>");

            var kits = drafts.Where(draft => !draft.IsRank).ToList();
            if (kits.Count > 0)
            {
                var ticked = request.Form == null ? kits.Select(kit => kit.Product.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet() : request.Form["rrKit"].Select(value => value ?? string.Empty).ToHashSet();
                html.Append($"<fieldset class=\"field rr-kits\"><legend>{SetupHtml.E(_t["rankrun.setup.ranks.kits"])}</legend>");
                html.Append($"<p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.ranks.kitsHelp"])}</p>");
                foreach (var kit in kits)
                {
                    var id = kit.Product.Id.ToString(CultureInfo.InvariantCulture);
                    html.Append($"<label class=\"check rr-kit\"><input type=\"checkbox\" name=\"rrKit\" value=\"{id}\"{(ticked.Contains(id) ? " checked" : string.Empty)} /> <span dir=\"auto\">{SetupHtml.E(kit.Product.Name)}</span> <span class=\"field-help\">{SetupHtml.E(shop.FormatMoney(kit.Product.Price))}</span></label>");
                }
                html.Append("</fieldset>");
            }

            html.Append($"<p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.ranks.skipNote"])}</p>");
            html.Append("</div>");
            html.Append("<style>.rr-setup{display:grid;gap:1rem}.rr-setup>p{margin:0}.rr-ranks{display:grid;gap:1rem}.rr-rank{display:grid;gap:.75rem;margin:0;padding:1rem;border:1px solid var(--border);border-radius:var(--radius)}.rr-rank-top{display:flex;justify-content:space-between;align-items:center;gap:.5rem;flex-wrap:wrap}.rr-rank-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(9rem,1fr));gap:.75rem}.rr-rank .field{margin:0}.rr-rank textarea{min-block-size:4.5rem}.rr-rank details summary{cursor:pointer;min-block-size:44px;display:flex;align-items:center}.rr-kits{display:grid;gap:.5rem;border:0;padding:0}.rr-kit{display:flex;gap:.6rem;align-items:center;min-block-size:44px}</style>");
            html.Append("<script>(()=>{const box=document.querySelector('[data-rr-ranks]');const tpl=document.querySelector('[data-rr-template]');if(!box||!tpl||box.dataset.ready)return;box.dataset.ready='1';document.querySelector('[data-rr-add]')?.addEventListener('click',()=>{const i=box.dataset.next++;const wrap=document.createElement('div');wrap.innerHTML=tpl.innerHTML.replaceAll('__i__',i);const row=wrap.firstElementChild;box.appendChild(row);row.querySelector('input')?.focus();});box.addEventListener('click',e=>{const b=e.target.closest('[data-rr-remove]');if(!b)return;b.closest('.rr-rank')?.remove();});})();</script>");
            return html.ToString();
        }

        private string Row(RankRow row, string index, string currency)
        {
            string Id(string name) => $"rr-{name}-{index}";
            var html = new StringBuilder();
            html.Append("<fieldset class=\"rr-rank\">");
            html.Append("<div class=\"rr-rank-top\">");
            html.Append($"<label class=\"check\"><input type=\"checkbox\" name=\"rrKeep_{index}\" value=\"1\"{(row.Keep ? " checked" : string.Empty)} /> {SetupHtml.E(_t["rankrun.setup.ranks.keep"])}</label>");
            html.Append($"<button type=\"button\" class=\"btn btn-small\" data-rr-remove>{SetupHtml.E(_t["rankrun.setup.ranks.remove"])}</button>");
            html.Append("</div>");
            html.Append($"<input type=\"hidden\" name=\"rrId_{index}\" value=\"{row.ProductId.ToString(CultureInfo.InvariantCulture)}\" />");
            html.Append("<div class=\"rr-rank-grid\">");
            html.Append($"<div class=\"field\"><label for=\"{Id("name")}\">{SetupHtml.E(_t["rankrun.setup.ranks.name"])}</label><input id=\"{Id("name")}\" name=\"rrName_{index}\" value=\"{SetupHtml.E(row.Name)}\" maxlength=\"200\" dir=\"auto\" /></div>");
            html.Append($"<div class=\"field\"><label for=\"{Id("price")}\">{SetupHtml.E(_t.Get("rankrun.setup.ranks.price", new { currency }))}</label><input id=\"{Id("price")}\" name=\"rrPrice_{index}\" value=\"{SetupHtml.E(row.Price)}\" inputmode=\"decimal\" dir=\"ltr\" /></div>");
            html.Append($"<div class=\"field\"><label for=\"{Id("days")}\">{SetupHtml.E(_t["rankrun.editor.days"])}</label><input id=\"{Id("days")}\" name=\"rrDays_{index}\" value=\"{SetupHtml.E(row.Days)}\" type=\"number\" min=\"0\" max=\"3650\" dir=\"ltr\" /></div>");
            html.Append("</div>");
            html.Append($"<div class=\"field\"><label for=\"{Id("commands")}\">{SetupHtml.E(_t["rankrun.editor.commands"])}</label><textarea id=\"{Id("commands")}\" name=\"rrCommands_{index}\" rows=\"2\" dir=\"ltr\" spellcheck=\"false\">{SetupHtml.E(row.Commands)}</textarea><p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.ranks.commandsHelp"])}</p></div>");
            html.Append($"<details><summary>{SetupHtml.E(_t["rankrun.setup.ranks.advanced"])}</summary>");
            html.Append($"<div class=\"field\"><label for=\"{Id("undo")}\">{SetupHtml.E(_t["rankrun.editor.undo"])}</label><textarea id=\"{Id("undo")}\" name=\"rrUndo_{index}\" rows=\"2\" dir=\"ltr\" spellcheck=\"false\">{SetupHtml.E(row.Undo)}</textarea></div>");
            html.Append($"<div class=\"field\"><label for=\"{Id("expire")}\">{SetupHtml.E(_t["rankrun.editor.expire"])}</label><textarea id=\"{Id("expire")}\" name=\"rrExpire_{index}\" rows=\"2\" dir=\"ltr\" spellcheck=\"false\">{SetupHtml.E(row.Expire)}</textarea></div>");
            html.Append($"<p class=\"field-help\">{SetupHtml.E(_t["rankrun.setup.ranks.advancedHelp"])}</p>");
            html.Append("</details>");
            html.Append("</fieldset>");
            return html.ToString();
        }

        public async Task<IReadOnlyList<string>> SaveAsync(SetupPageRequest request)
        {
            var shop = _shop();
            if (shop == null)
                return new[] { _t["rankrun.setup.ranks.noShop"] };

            var settings = _settings.Get<RankRunSettings>();
            var rows = Posted(request).Where(row => row.Keep).ToList();
            var errors = new List<string>();
            var parsed = new List<(RankRow Row, decimal Price, int Days)>();
            for (var number = 1; number <= rows.Count; number++)
            {
                var row = rows[number - 1];
                var label = row.Name.Length > 0 ? row.Name : number.ToString(CultureInfo.InvariantCulture);
                if (row.Name.Length == 0)
                    errors.Add(_t.Get("rankrun.setup.ranks.needName", new { number }));
                if (!decimal.TryParse(row.Price, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) || price < 0)
                    errors.Add(_t.Get("rankrun.setup.ranks.badPrice", new { name = label }));
                var days = 0;
                if (row.Days.Length > 0 && (!int.TryParse(row.Days, NumberStyles.None, CultureInfo.InvariantCulture, out days) || days > 3650))
                    errors.Add(_t.Get("rankrun.setup.ranks.badDays", new { name = label }));
                if (row.Commands.Trim().Length == 0)
                    errors.Add(_t.Get("rankrun.setup.ranks.needCommands", new { name = label }));
                parsed.Add((row, price, days));
            }

            var kitIds = (request.Form?["rrKit"] ?? default).Select(value => int.TryParse(value, out var id) ? id : 0).Where(id => id > 0).ToHashSet();
            if (rows.Count > 0 || kitIds.Count > 0)
            {
                if (settings.DefaultServer.Length == 0)
                    errors.Add(_t["rankrun.setup.ranks.needServer"]);
            }
            if (errors.Count > 0)
                return errors;

            var categoryId = (await shop.CategoriesAsync()).FirstOrDefault(category => category.Slug == RanksCategory)?.Id ?? 0;
            var products = (await shop.ProductsAsync()).ToDictionary(product => product.Id);
            foreach (var (row, price, days) in parsed)
            {
                var product = row.ProductId > 0 && products.TryGetValue(row.ProductId, out var found) ? found : new Product { CategoryId = categoryId, RequiresShipping = false };
                product.Name = row.Name;
                product.Price = price;
                product.IsActive = true;
                product.RequiresShipping = false;
                var saved = await shop.SaveProductAsync(product);
                if (saved == null)
                {
                    errors.Add(_t.Get("rankrun.setup.ranks.saveFailed", new { name = row.Name }));
                    continue;
                }
                await _service.ImportAsync(saved.Id, settings.DefaultServer, settings.DefaultServerName, row.Commands, row.Undo.Trim(), days, row.Expire.Trim());
            }

            foreach (var id in kitIds)
            {
                if (!products.TryGetValue(id, out var kit) || await _service.ProductAsync(id) == null)
                    continue;
                kit.IsActive = true;
                await shop.SaveProductAsync(kit);
            }

            await _service.UseServerWhereMissingAsync(settings.DefaultServer, settings.DefaultServerName);
            return errors;
        }
    }
}
