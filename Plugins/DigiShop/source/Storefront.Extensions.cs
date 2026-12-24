using System.Text;
using DigiShop.Extensions;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront : IShopPages
    {
        public static readonly string[] OwnTabs = { "orders", "addresses" };

        private async Task<string> PieceAsync(string what, Func<Task<string>> render)
        {
            try
            {
                return await render();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _context.Logger.LogError($"DigiShop: {what} from another plugin failed: {ex.Message}");
                return string.Empty;
            }
        }

        private async Task<string> ProductSectionsAsync(HttpContext http, CatalogProduct item, ProductPlace place)
        {
            var html = new StringBuilder();
            var info = _shop.InfoOf(item);
            foreach (var section in _context.Plugins.GetAll<IProductSection>().Distinct().Where(section => section.Place == place))
                html.Append(await PieceAsync("a product section", () => section.HtmlAsync(http, info)));
            return html.ToString();
        }

        private string CardSections(CatalogProduct item)
        {
            var sections = _context.Plugins.GetAll<IProductCardSection>().Distinct().ToList();
            if (sections.Count == 0)
                return string.Empty;

            var info = _shop.InfoOf(item);
            var html = new StringBuilder();
            foreach (var section in sections)
            {
                try
                {
                    html.Append(section.Html(info));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _context.Logger.LogError($"DigiShop: a product card section from another plugin failed: {ex.Message}");
                }
            }

            return html.Length == 0 ? string.Empty : $"<div class=\"shop-card-actions\">{html}</div>";
        }

        private async Task<string> CheckoutSectionsAsync(HttpContext http, CartSnapshot cart)
        {
            var html = new StringBuilder();
            foreach (var section in _context.Plugins.GetAll<ICheckoutSection>().Distinct())
                html.Append(await PieceAsync("a checkout section", () => section.HtmlAsync(http, cart)));
            return html.ToString();
        }

        public static IReadOnlyList<IAccountTab> ExtraTabs(IEnumerable<IAccountTab> tabs)
            => tabs.Where(tab => !OwnTabs.Contains(tab.Key) && tab.Url.StartsWith('/') && !tab.Url.StartsWith("//")).GroupBy(tab => tab.Key).Select(group => group.First()).ToList();

        private async Task<string> AccountTabsAsync(HttpContext http, string current)
        {
            string Link(string key, string url, string label)
                => $"<a href=\"{E(Local(http, url))}\"{(current == key ? " aria-current=\"page\"" : "")}>{E(label)}</a>";

            var html = new StringBuilder($"<nav class=\"shop-tabs\" aria-label=\"{E(T["digishop.account.title"])}\">");
            html.Append(Link("orders", "/shop/account", T["digishop.account.orders"]));
            html.Append(Link("addresses", "/shop/account/addresses", T["digishop.account.addresses"]));
            foreach (var tab in ExtraTabs(_context.Plugins.GetAll<IAccountTab>().Concat(await _shop.MessageTabsAsync())))
                html.Append(Link(tab.Key, tab.Url, tab.Label));
            return html.Append("</nav>").ToString();
        }

        public async Task WriteAsync(HttpContext http, string title, string body, string accountTab = "", int status = StatusCodes.Status200OK)
        {
            if (accountTab.Length > 0 && SignedInName(http).Length > 0)
            {
                await RenderAccountAsync(http, Array.Empty<string>(), accountTab, title, body, new Dictionary<string, object?>(), AccountCrumbs(http, new PageLink(title, string.Empty)), status);
                return;
            }

            var crumbs = new[] { new PageLink(T["digishop.shop.title"], "/shop"), new PageLink(title, string.Empty) };
            await Render(http, Array.Empty<string>(), title, Toolbar(http, string.Empty) + Crumbs(crumbs) + body, new Dictionary<string, object?>(), status, robots: "noindex,follow", crumbs: crumbs);
        }

        public string AntiforgeryField(HttpContext http) => Field(http);

        public Task<bool> ValidateAsync(HttpContext http)
        {
            _shop.RememberSite(BaseUrl(http));
            return ValidAsync(http);
        }
    }
}
