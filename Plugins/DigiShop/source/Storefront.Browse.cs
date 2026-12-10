using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed partial class Storefront
    {
        private static CatalogQuery QueryOf(HttpContext http)
            => CatalogQuery.Parse(http.Request.Query.Select(pair => new KeyValuePair<string, string[]>(pair.Key, pair.Value.Where(value => value != null).Select(value => value!).ToArray())));

        private int PerPage => Math.Clamp(_shop.Settings.ProductsPerPage, 4, 96);

        private async Task HomeAsync(HttpContext http)
        {
            var index = await _shop.Catalog.IndexAsync();
            if (http.Request.Query.ContainsKey("category") && index.Category(http.Request.Query["category"]) is { } legacy)
            {
                http.Response.Redirect(CategoryUrl(legacy), permanent: true);
                return;
            }

            if (http.Request.Query.ContainsKey("q"))
            {
                http.Response.Redirect("/shop/search" + http.Request.QueryString, permanent: true);
                return;
            }

            var body = new StringBuilder();
            body.Append(Toolbar(http, string.Empty));
            body.Append(Notice(http));
            body.Append($"<header class=\"shop-head\"><h1>{E(T["digishop.shop.title"])}</h1></header>");

            var roots = index.Categories.Where(category => category.ParentId == 0).ToList();
            if (roots.Count > 0)
            {
                body.Append($"<nav class=\"shop-category-strip\" aria-label=\"{E(T["digishop.shop.categories"])}\"><ul>");
                foreach (var category in roots)
                {
                    var image = SafeUrl(category.ImageUrl);
                    body.Append($"<li><a href=\"{E(CategoryUrl(category))}\"><span class=\"shop-category-icon\">{(image.Length > 0 ? $"<img src=\"{E(image)}\" alt=\"\" width=\"64\" height=\"64\" loading=\"lazy\" />" : E(category.Name.Length > 0 ? category.Name[..1] : "?"))}</span><span dir=\"auto\">{E(category.Name)}</span></a></li>");
                }
                body.Append("</ul></nav>");
            }

            var deals = index.Deals(SectionSize);
            var newest = index.Newest(SectionSize);
            var best = index.BestSellers(SectionSize);
            var featured = index.Featured(SectionSize);
            if (deals.Count > 0)
                body.Append(Section(T["digishop.home.deals"], "/shop/all?sale=1&sort=discount", deals, (index.DealsEnd(SectionSize) is { } dealsEnd ? Iso(dealsEnd) : null), "shop-section-deals"));
            if (featured.Count > 0)
                body.Append(Section(T["digishop.home.featured"], "/shop/all", featured));
            if (newest.Count > 0)
                body.Append(Section(T["digishop.home.newest"], "/shop/all?sort=newest", newest));
            if (best.Count > 0)
                body.Append(Section(T["digishop.home.bestSellers"], "/shop/all?sort=popular", best));
            if (index.Products.Count == 0)
                body.Append($"<p class=\"shop-empty\">{E(T["digishop.shop.empty"])}</p>");
            else
                body.Append($"<p class=\"shop-all-link\"><a class=\"shop-button\" href=\"/shop/all\">{E(T.Get("digishop.home.browseAll", new { count = T.Number(index.Products.Count) }))}</a></p>");

            var data = SectionsMap(index);
            data["categories"] = CategoryRows(index, null);
            data["title"] = T["digishop.shop.title"];
            data["total"] = index.Products.Count;
            await Render(http, new[] { "home", "list" }, T["digishop.shop.title"], body.ToString(), data, canonical: "/shop", crumbs: new[] { new PageLink(T["digishop.shop.title"], "/shop") });
        }

        private Task AllAsync(HttpContext http) => BrowseAsync(http, "all", null, T["digishop.shop.allProducts"], "/shop/all");

        private Task SearchAsync(HttpContext http) => BrowseAsync(http, "search", null, string.Empty, "/shop/search");

        private async Task CategoryAsync(HttpContext http, string slug)
        {
            var index = await _shop.Catalog.IndexAsync();
            var category = index.Category(slug);
            if (category == null)
            {
                await NotFound(http, "digishop.shop.categoryNotFound");
                return;
            }

            await BrowseAsync(http, "category", category, category.Name, CategoryUrl(category));
        }

        private async Task BrowseAsync(HttpContext http, string kind, ShopCategory? category, string title, string path)
        {
            var index = await _shop.Catalog.IndexAsync();
            var query = QueryOf(http);
            var isSearch = kind == "search";
            if (isSearch)
                title = query.Search.Length == 0 ? T["digishop.shop.search"] : T.Get("digishop.shop.resultsFor", new { query = query.Search });

            var result = index.Browse(isSearch ? query : query.With(), category?.Id);
            if (isSearch && query.Search.Length == 0)
                result = result with { Items = Array.Empty<CatalogProduct>() };
            var pages = Math.Max(1, (int)Math.Ceiling(result.Items.Count / (double)PerPage));
            if (query.Page > pages)
            {
                await NotFound(http, "digishop.shop.pageNotFound");
                return;
            }

            var page = query.Page;
            var items = result.Items.Skip((page - 1) * PerPage).Take(PerPage).ToList();
            string PageUrl(int number) => new CatalogQuery
            {
                Min = query.Min, Max = query.Max, OnSale = query.OnSale, InStock = query.InStock, Brands = query.Brands,
                Attributes = query.Attributes, Sort = query.Sort, Search = query.Search, Page = number
            }.Url(path, withPage: true);

            var crumbs = new List<PageLink> { new(T["digishop.shop.title"], "/shop") };
            if (category != null)
                crumbs.AddRange(index.Trail(category).Select(item => new PageLink(item.Name, CategoryUrl(item))));
            else
                crumbs.Add(new PageLink(title, path));

            var body = new StringBuilder();
            body.Append(Toolbar(http, query.Search, isSearch ? "/shop/search" : "/shop/search"));
            body.Append(Crumbs(crumbs));
            body.Append(Notice(http));
            body.Append($"<header class=\"shop-head\"><h1 dir=\"auto\">{E(title)}</h1>");
            if (!string.IsNullOrWhiteSpace(category?.Description))
                body.Append($"<p class=\"shop-head-text\" dir=\"auto\">{E(category.Description)}</p>");
            body.Append($"<p class=\"shop-head-count\" role=\"status\">{E(T.Plural("digishop.shop.count", result.Items.Count, new { count = T.Number(result.Items.Count) }))}</p></header>");

            if (category != null)
            {
                var children = index.Children(category.Id);
                if (children.Count > 0)
                {
                    body.Append($"<nav class=\"shop-chips\" aria-label=\"{E(T["digishop.shop.subcategories"])}\">");
                    foreach (var child in children)
                        body.Append($"<a href=\"{E(CategoryUrl(child))}\" dir=\"auto\">{E(child.Name)} <span>{E(T.Number(index.CountIn(child.Id)))}</span></a>");
                    body.Append("</nav>");
                }
            }

            body.Append("<div class=\"shop-browse\">");
            body.Append(FilterPanel(path, query, result));
            body.Append("<div class=\"shop-results\">");
            body.Append(SortBar(path, query, result));
            body.Append(ActiveFilters(path, query));
            if (items.Count == 0)
            {
                body.Append($"<div class=\"shop-empty\"><p>{E(isSearch && query.Search.Length == 0 ? T["digishop.shop.searchPrompt"] : T["digishop.shop.noMatch"])}</p>");
                if (query.IsFiltered)
                    body.Append($"<p><a class=\"shop-button shop-button-quiet\" href=\"{E(query.Cleared().Url(path))}\">{E(T["digishop.filters.clear"])}</a></p>");
                body.Append("</div>");
            }
            else
            {
                body.Append(Grid(items, 4));
                body.Append(Pager(page, pages, PageUrl));
            }
            body.Append("</div></div>");

            var robots = query.IsFiltered || isSearch || query.Sort != null ? "noindex,follow" : null;
            var canonical = isSearch ? "/shop/search" : page > 1 ? path + "?page=" + page.ToString(CultureInfo.InvariantCulture) : path;
            var data = new Dictionary<string, object?>
            {
                ["kind"] = kind,
                ["title"] = title,
                ["description"] = category?.Description ?? string.Empty,
                ["category"] = category?.Name ?? string.Empty,
                ["categoryUrl"] = category == null ? string.Empty : CategoryUrl(category),
                ["search"] = query.Search,
                ["products"] = ProductRows(items),
                ["total"] = result.Items.Count,
                ["page"] = page,
                ["pages"] = pages,
                ["pager"] = Rows(PageNumbers(page, pages, PageUrl), number => new Dictionary<string, object?> { ["number"] = number.Number, ["url"] = number.Url, ["current"] = number.Current, ["gap"] = number.Gap }),
                ["prevUrl"] = page > 1 ? PageUrl(page - 1) : string.Empty,
                ["nextUrl"] = page < pages ? PageUrl(page + 1) : string.Empty,
                ["categories"] = CategoryRows(index, category?.Id),
                ["subcategories"] = category == null ? new List<IReadOnlyDictionary<string, object?>>() : Rows(index.Children(category.Id), child => CategoryRow(index, child, null, 2)),
                ["facets"] = Rows(result.Facets, facet => new Dictionary<string, object?>
                {
                    ["key"] = facet.Key,
                    ["name"] = facet.Key == "brand" ? T["digishop.filters.brand"] : facet.Name,
                    ["param"] = facet.Key == "brand" ? "brand" : CatalogQuery.AttributePrefix + facet.Key,
                    ["values"] = Rows(facet.Values, value => new Dictionary<string, object?>
                    {
                        ["value"] = value.Value,
                        ["count"] = value.Count,
                        ["selected"] = value.Selected,
                        ["url"] = query.Toggle(facet.Key, value.Value).Url(path)
                    })
                }),
                ["sorts"] = Rows(SortOptions(isSearch), sort => new Dictionary<string, object?>
                {
                    ["name"] = CatalogQuery.NameOf(sort),
                    ["label"] = T["digishop.sort." + CatalogQuery.NameOf(sort)],
                    ["selected"] = sort == result.Sort,
                    ["url"] = query.With(sort: sort).Url(path)
                }),
                ["active"] = Rows(ActiveList(path, query), pair => new Dictionary<string, object?> { ["label"] = pair.Label, ["url"] = pair.Url }),
                ["filtered"] = query.IsFiltered,
                ["clearUrl"] = query.Cleared().Url(path),
                ["path"] = path,
                ["min"] = query.Min?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                ["max"] = query.Max?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                ["onSaleOnly"] = query.OnSale,
                ["inStockOnly"] = query.InStock,
                ["priceFloor"] = result.PriceFloor,
                ["priceCeiling"] = result.PriceCeiling,
                ["keep"] = Rows(query.Pairs(withPage: false, withSort: true), pair => new Dictionary<string, object?> { ["name"] = pair.Key, ["value"] = pair.Value })
            };

            await Render(http, kind == "category" ? new[] { "category", "list" } : kind == "search" ? new[] { "search", "list" } : new[] { "all", "list" },
                title, body.ToString(), data, robots: robots, canonical: canonical, crumbs: crumbs, description: category?.Description);
        }

        private static IReadOnlyList<CatalogSort> SortOptions(bool search)
            => search
                ? new[] { CatalogSort.Relevance, CatalogSort.Newest, CatalogSort.PriceLow, CatalogSort.PriceHigh, CatalogSort.BestSelling, CatalogSort.Discount }
                : new[] { CatalogSort.Newest, CatalogSort.PriceLow, CatalogSort.PriceHigh, CatalogSort.BestSelling, CatalogSort.Discount };

        private string Hidden(string name, string value) => $"<input type=\"hidden\" name=\"{E(name)}\" value=\"{E(value)}\" />";

        private string FilterPanel(string path, CatalogQuery query, BrowseResult result)
        {
            var html = new StringBuilder();
            html.Append($"<aside class=\"shop-filters\" id=\"shop-filters\" aria-labelledby=\"shop-filters-title\" data-filter-panel>");
            html.Append($"<div class=\"shop-filters-head\"><h2 id=\"shop-filters-title\">{E(T["digishop.filters.title"])}</h2><button type=\"button\" class=\"shop-icon-button\" data-filter-close aria-label=\"{E(T["digishop.common.close"])}\" hidden>&times;</button></div>");
            html.Append($"<form method=\"get\" action=\"{E(path)}\">");
            if (query.Search.Length > 0)
                html.Append(Hidden("q", query.Search));
            if (query.Sort != null)
                html.Append(Hidden("sort", CatalogQuery.NameOf(query.Sort.Value)));

            html.Append($"<fieldset class=\"shop-filter\"><legend>{E(T["digishop.filters.price"])}</legend><div class=\"shop-range\">");
            html.Append($"<label><span>{E(T["digishop.filters.min"])}</span><input type=\"number\" name=\"min\" min=\"0\" step=\"any\" inputmode=\"decimal\" value=\"{E(query.Min?.ToString(CultureInfo.InvariantCulture))}\" placeholder=\"{E(result.PriceFloor.ToString("0.##", CultureInfo.InvariantCulture))}\" dir=\"ltr\" /></label>");
            html.Append($"<label><span>{E(T["digishop.filters.max"])}</span><input type=\"number\" name=\"max\" min=\"0\" step=\"any\" inputmode=\"decimal\" value=\"{E(query.Max?.ToString(CultureInfo.InvariantCulture))}\" placeholder=\"{E(result.PriceCeiling.ToString("0.##", CultureInfo.InvariantCulture))}\" dir=\"ltr\" /></label>");
            html.Append("</div></fieldset>");

            html.Append($"<fieldset class=\"shop-filter\"><legend>{E(T["digishop.filters.availability"])}</legend>");
            html.Append($"<label class=\"shop-check\"><input type=\"checkbox\" name=\"stock\" value=\"1\"{(query.InStock ? " checked" : "")} /> {E(T["digishop.filters.inStock"])}</label>");
            html.Append($"<label class=\"shop-check\"><input type=\"checkbox\" name=\"sale\" value=\"1\"{(query.OnSale ? " checked" : "")} /> {E(T["digishop.filters.onSale"])}</label>");
            html.Append("</fieldset>");

            foreach (var facet in result.Facets)
            {
                var param = facet.Key == "brand" ? "brand" : CatalogQuery.AttributePrefix + facet.Key;
                var name = facet.Key == "brand" ? T["digishop.filters.brand"] : facet.Name;
                html.Append($"<fieldset class=\"shop-filter\"><legend dir=\"auto\">{E(name)}</legend>");
                foreach (var value in facet.Values)
                {
                    var disabled = value.Count == 0 && !value.Selected;
                    html.Append($"<label class=\"shop-check{(disabled ? " is-empty" : "")}\"><input type=\"checkbox\" name=\"{E(param)}\" value=\"{E(value.Value)}\"{(value.Selected ? " checked" : "")}{(disabled ? " disabled" : "")} /> <span dir=\"auto\">{E(value.Value)}</span> <span class=\"shop-check-count\">{E(T.Number(value.Count))}</span></label>");
                }
                html.Append("</fieldset>");
            }

            html.Append($"<div class=\"shop-filter-actions\"><button type=\"submit\">{E(T["digishop.filters.apply"])}</button>");
            if (query.IsFiltered)
                html.Append($"<a href=\"{E(query.Cleared().Url(path))}\">{E(T["digishop.filters.clear"])}</a>");
            html.Append("</div></form></aside>");
            return html.ToString();
        }

        private string SortBar(string path, CatalogQuery query, BrowseResult result)
        {
            var html = new StringBuilder("<div class=\"shop-sortbar\">");
            html.Append($"<button type=\"button\" class=\"shop-button shop-button-quiet shop-filter-toggle\" data-filter-open aria-controls=\"shop-filters\" aria-expanded=\"false\" hidden>{E(T["digishop.filters.title"])}{(query.IsFiltered ? $" <span class=\"shop-count\">{E(T.Number(ActiveList(path, query).Count))}</span>" : "")}</button>");
            html.Append($"<form class=\"shop-sort\" method=\"get\" action=\"{E(path)}\">");
            foreach (var pair in query.Pairs(withPage: false, withSort: false))
                html.Append(Hidden(pair.Key, pair.Value));
            html.Append($"<label for=\"shop-sort\">{E(T["digishop.sort.label"])}</label><select id=\"shop-sort\" name=\"sort\" data-autosubmit>");
            foreach (var sort in SortOptions(query.Search.Length > 0))
                html.Append($"<option value=\"{E(CatalogQuery.NameOf(sort))}\"{(sort == result.Sort ? " selected" : "")}>{E(T["digishop.sort." + CatalogQuery.NameOf(sort)])}</option>");
            html.Append($"</select><button type=\"submit\" class=\"shop-button shop-button-quiet\" data-autosubmit-button>{E(T["digishop.sort.apply"])}</button></form>");
            return html.Append("</div>").ToString();
        }

        private List<PageLink> ActiveList(string path, CatalogQuery query)
        {
            var list = new List<PageLink>();
            if (query.Min != null || query.Max != null)
            {
                var label = query.Min != null && query.Max != null ? $"{_shop.FormatMoney(query.Min.Value)} – {_shop.FormatMoney(query.Max.Value)}"
                    : query.Min != null ? T.Get("digishop.filters.atLeast", new { amount = _shop.FormatMoney(query.Min.Value) })
                    : T.Get("digishop.filters.atMost", new { amount = _shop.FormatMoney(query.Max!.Value) });
                list.Add(new PageLink(label, new CatalogQuery { OnSale = query.OnSale, InStock = query.InStock, Brands = query.Brands, Attributes = query.Attributes, Sort = query.Sort, Search = query.Search }.Url(path)));
            }
            if (query.OnSale)
                list.Add(new PageLink(T["digishop.filters.onSale"], new CatalogQuery { Min = query.Min, Max = query.Max, InStock = query.InStock, Brands = query.Brands, Attributes = query.Attributes, Sort = query.Sort, Search = query.Search }.Url(path)));
            if (query.InStock)
                list.Add(new PageLink(T["digishop.filters.inStock"], new CatalogQuery { Min = query.Min, Max = query.Max, OnSale = query.OnSale, Brands = query.Brands, Attributes = query.Attributes, Sort = query.Sort, Search = query.Search }.Url(path)));
            foreach (var brand in query.Brands)
                list.Add(new PageLink(brand, query.Toggle("brand", brand).Url(path)));
            foreach (var (name, values) in query.Attributes)
                foreach (var value in values)
                    list.Add(new PageLink($"{name}: {value}", query.Toggle(name, value).Url(path)));
            return list;
        }

        private string ActiveFilters(string path, CatalogQuery query)
        {
            var active = ActiveList(path, query);
            if (active.Count == 0)
                return string.Empty;

            var html = new StringBuilder($"<ul class=\"shop-active\" aria-label=\"{E(T["digishop.filters.active"])}\">");
            foreach (var item in active)
                html.Append($"<li><a href=\"{E(item.Url)}\"><span dir=\"auto\">{E(item.Label)}</span> <span aria-hidden=\"true\">&times;</span><span class=\"shop-sr\"> {E(T["digishop.filters.remove"])}</span></a></li>");
            html.Append($"<li><a class=\"shop-active-clear\" href=\"{E(query.Cleared().Url(path))}\">{E(T["digishop.filters.clear"])}</a></li>");
            return html.Append("</ul>").ToString();
        }
    }
}
