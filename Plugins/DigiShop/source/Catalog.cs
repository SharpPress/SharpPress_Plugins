using System.Globalization;
using System.Text;

namespace DigiShop
{
    public sealed class CatalogProduct
    {
        public CatalogProduct(Product product, IReadOnlyList<ProductVariant> variants, IReadOnlyList<ProductImage> images, IReadOnlyList<ProductAttribute> attributes, ShopCategory? category)
        {
            Product = product;
            Variants = variants;
            Images = images;
            Attributes = attributes;
            Category = category;
        }

        public Product Product { get; }
        public IReadOnlyList<ProductVariant> Variants { get; }
        public IReadOnlyList<ProductImage> Images { get; }
        public IReadOnlyList<ProductAttribute> Attributes { get; }
        public ShopCategory? Category { get; }
        public ReviewSummary Rating { get; internal set; } = ReviewSummary.None;

        public int Id => Product.Id;
        public int Stock => ShopService.StockOf(Product, Variants);

        public bool InStock(bool allowBackorders) => !Product.TrackStock || allowBackorders || Stock > 0;

        public decimal LowestPrice(DateTime now)
            => Variants.Count > 0 && Variants.Any(variant => variant.Price is >= 0)
                ? Variants.Select(variant => Pricing.UnitPrice(Product, variant, now)).Min()
                : Product.PriceAt(now);

        public IReadOnlyList<string> Gallery
        {
            get
            {
                var urls = new List<string>();
                if (!string.IsNullOrWhiteSpace(Product.ImageUrl))
                    urls.Add(Product.ImageUrl);
                urls.AddRange(Images.OrderBy(image => image.SortOrder).ThenBy(image => image.Id).Select(image => image.Url).Where(url => !string.IsNullOrWhiteSpace(url)));
                return urls.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
    }

    public enum CatalogSort
    {
        Relevance,
        Newest,
        PriceLow,
        PriceHigh,
        BestSelling,
        Discount
    }

    public sealed class CatalogQuery
    {
        public const int MaxValues = 20;
        public const string AttributePrefix = "a.";

        public decimal? Min { get; init; }
        public decimal? Max { get; init; }
        public bool OnSale { get; init; }
        public bool InStock { get; init; }
        public IReadOnlyList<string> Brands { get; init; } = Array.Empty<string>();
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Attributes { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
        public CatalogSort? Sort { get; init; }
        public int Page { get; init; } = 1;
        public string Search { get; init; } = string.Empty;

        public bool IsFiltered => Min != null || Max != null || OnSale || InStock || Brands.Count > 0 || Attributes.Count > 0;

        public static readonly IReadOnlyDictionary<string, CatalogSort> SortNames = new Dictionary<string, CatalogSort>(StringComparer.OrdinalIgnoreCase)
        {
            ["relevance"] = CatalogSort.Relevance,
            ["newest"] = CatalogSort.Newest,
            ["price"] = CatalogSort.PriceLow,
            ["price-desc"] = CatalogSort.PriceHigh,
            ["popular"] = CatalogSort.BestSelling,
            ["discount"] = CatalogSort.Discount
        };

        public static string NameOf(CatalogSort sort) => SortNames.First(pair => pair.Value == sort).Key;

        public static CatalogQuery Parse(IEnumerable<KeyValuePair<string, string[]>> values)
        {
            var map = values.ToDictionary(pair => pair.Key, pair => pair.Value.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).Take(MaxValues).ToArray(), StringComparer.OrdinalIgnoreCase);
            string? First(string key) => map.TryGetValue(key, out var list) && list.Length > 0 ? list[0] : null;
            decimal? Money(string key) => decimal.TryParse(First(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0 && value < 1_000_000_000m ? value : null;

            var attributes = map
                .Where(pair => pair.Key.StartsWith(AttributePrefix, StringComparison.OrdinalIgnoreCase) && pair.Key.Length > AttributePrefix.Length && pair.Value.Length > 0)
                .Take(MaxValues)
                .ToDictionary(pair => pair.Key[AttributePrefix.Length..], pair => (IReadOnlyList<string>)pair.Value.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);

            var min = Money("min");
            var max = Money("max");
            if (min != null && max != null && min > max)
                (min, max) = (max, min);

            var search = First("q") ?? string.Empty;
            return new CatalogQuery
            {
                Min = min,
                Max = max,
                OnSale = First("sale") is "1" or "true",
                InStock = First("stock") is "1" or "true",
                Brands = map.TryGetValue("brand", out var brands) ? brands.Distinct(StringComparer.OrdinalIgnoreCase).ToList() : Array.Empty<string>(),
                Attributes = attributes,
                Sort = First("sort") is { } sort && SortNames.TryGetValue(sort, out var parsed) ? parsed : null,
                Page = int.TryParse(First("page"), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > 0 ? page : 1,
                Search = search.Length > 100 ? search[..100] : search
            };
        }

        public IEnumerable<KeyValuePair<string, string>> Pairs(bool withPage = false, bool withSort = true)
        {
            if (Search.Length > 0)
                yield return new("q", Search);
            if (Min != null)
                yield return new("min", Min.Value.ToString(CultureInfo.InvariantCulture));
            if (Max != null)
                yield return new("max", Max.Value.ToString(CultureInfo.InvariantCulture));
            if (OnSale)
                yield return new("sale", "1");
            if (InStock)
                yield return new("stock", "1");
            foreach (var brand in Brands)
                yield return new("brand", brand);
            foreach (var (name, list) in Attributes.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                foreach (var value in list)
                    yield return new(AttributePrefix + name, value);
            if (withSort && Sort != null)
                yield return new("sort", NameOf(Sort.Value));
            if (withPage && Page > 1)
                yield return new("page", Page.ToString(CultureInfo.InvariantCulture));
        }

        public string QueryString(bool withPage = false, bool withSort = true)
            => string.Join("&", Pairs(withPage, withSort).Select(pair => Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));

        public string Url(string path, bool withPage = false)
        {
            var query = QueryString(withPage);
            return query.Length == 0 ? path : path + "?" + query;
        }

        public CatalogQuery Toggle(string facet, string value)
        {
            static IReadOnlyList<string> Flip(IReadOnlyList<string> list, string value)
                => list.Contains(value, StringComparer.OrdinalIgnoreCase) ? list.Where(item => !item.Equals(value, StringComparison.OrdinalIgnoreCase)).ToList() : list.Append(value).ToList();

            if (facet == "brand")
                return With(brands: Flip(Brands, value));

            var attributes = Attributes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            var flipped = Flip(attributes.TryGetValue(facet, out var current) ? current : Array.Empty<string>(), value);
            if (flipped.Count == 0)
                attributes.Remove(facet);
            else
                attributes[facet] = flipped;
            return With(attributes: attributes);
        }

        public CatalogQuery With(IReadOnlyList<string>? brands = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? attributes = null, CatalogSort? sort = null, bool clearSort = false, int page = 1)
            => new()
            {
                Min = Min,
                Max = Max,
                OnSale = OnSale,
                InStock = InStock,
                Brands = brands ?? Brands,
                Attributes = attributes ?? Attributes,
                Sort = clearSort ? null : sort ?? Sort,
                Page = page,
                Search = Search
            };

        public CatalogQuery Cleared() => new() { Sort = Sort, Search = Search };
    }

    public sealed record FacetValue(string Value, int Count, bool Selected);

    public sealed record Facet(string Key, string Name, IReadOnlyList<FacetValue> Values);

    public sealed record BrowseResult(IReadOnlyList<CatalogProduct> Items, IReadOnlyList<Facet> Facets, decimal PriceFloor, decimal PriceCeiling, CatalogSort Sort);

    public sealed class CatalogIndex
    {
        private readonly Dictionary<int, ShopCategory> _categories;
        private readonly Dictionary<int, CatalogProduct> _byId;
        private readonly Dictionary<string, CatalogProduct> _bySlug;

        public CatalogIndex(IEnumerable<Product> products, IEnumerable<ProductVariant> variants, IEnumerable<ProductImage> images, IEnumerable<ProductAttribute> attributes, IEnumerable<ShopCategory> categories, DateTime now, bool allowBackorders, IReadOnlyDictionary<int, ReviewSummary>? ratings = null)
        {
            Now = now;
            AllowBackorders = allowBackorders;
            Categories = categories.OrderBy(category => category.SortOrder).ThenBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _categories = Categories.GroupBy(category => category.Id).ToDictionary(group => group.Key, group => group.First());
            var variantsByProduct = variants.ToLookup(variant => variant.ProductId);
            var imagesByProduct = images.ToLookup(image => image.ProductId);
            var attributesByProduct = attributes.ToLookup(attribute => attribute.ProductId);

            Products = products
                .Where(product => product.IsActive && product.TrashedAt == null)
                .OrderByDescending(product => product.CreatedAt)
                .ThenByDescending(product => product.Id)
                .Select(product =>
                {
                    var item = new CatalogProduct(
                        product,
                        variantsByProduct[product.Id].OrderBy(variant => variant.SortOrder).ThenBy(variant => variant.Id).ToList(),
                        imagesByProduct[product.Id].OrderBy(image => image.SortOrder).ThenBy(image => image.Id).ToList(),
                        attributesByProduct[product.Id].OrderBy(attribute => attribute.SortOrder).ThenBy(attribute => attribute.Id).ToList(),
                        _categories.GetValueOrDefault(product.CategoryId));
                    item.Rating = ratings?.GetValueOrDefault(product.Id) ?? ReviewSummary.None;
                    return item;
                })
                .ToList();
            _byId = Products.ToDictionary(item => item.Id);
            _bySlug = Products.GroupBy(item => item.Product.Slug, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        }

        public DateTime Now { get; }
        public bool AllowBackorders { get; }
        public IReadOnlyList<CatalogProduct> Products { get; }
        public IReadOnlyList<ShopCategory> Categories { get; }

        public CatalogProduct? ById(int id) => _byId.GetValueOrDefault(id);

        public CatalogProduct? BySlug(string? slug) => string.IsNullOrEmpty(slug) ? null : _bySlug.GetValueOrDefault(slug);

        public ShopCategory? Category(string? slug) => Categories.FirstOrDefault(category => string.Equals(category.Slug, slug, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<ShopCategory> Children(int parentId) => Categories.Where(category => category.ParentId == parentId && category.Id != parentId).ToList();

        public IReadOnlyList<ShopCategory> Trail(ShopCategory? category)
        {
            var trail = new List<ShopCategory>();
            var seen = new HashSet<int>();
            while (category != null && seen.Add(category.Id))
            {
                trail.Insert(0, category);
                category = category.ParentId > 0 ? _categories.GetValueOrDefault(category.ParentId) : null;
            }

            return trail;
        }

        public HashSet<int> WithDescendants(int categoryId)
        {
            var ids = new HashSet<int> { categoryId };
            var queue = new Queue<int>(new[] { categoryId });
            while (queue.Count > 0)
            {
                foreach (var child in Children(queue.Dequeue()))
                {
                    if (ids.Add(child.Id))
                        queue.Enqueue(child.Id);
                }
            }

            return ids;
        }

        public int CountIn(int categoryId)
        {
            var ids = WithDescendants(categoryId);
            return Products.Count(item => ids.Contains(item.Product.CategoryId));
        }

        public static string Normalize(string text) => text.Normalize(NormalizationForm.FormKC).Replace('ي', 'ی').Replace('ك', 'ک');

        public static int Score(CatalogProduct item, IReadOnlyList<string> words)
        {
            var name = Normalize(item.Product.Name);
            var other = Normalize(string.Join(" ", new[] { item.Product.Summary, item.Product.Sku, item.Product.Brand, item.Category?.Name ?? string.Empty }
                .Concat(item.Attributes.Select(attribute => attribute.Value))));
            var score = 0;
            foreach (var word in words)
            {
                var inName = name.Contains(word, StringComparison.CurrentCultureIgnoreCase);
                var inOther = other.Contains(word, StringComparison.CurrentCultureIgnoreCase);
                if (!inName && !inOther)
                    return 0;
                score += (inName ? 5 : 0) + (inOther ? 1 : 0);
                if (name.StartsWith(word, StringComparison.CurrentCultureIgnoreCase))
                    score += 2;
            }

            return score;
        }

        public static IReadOnlyList<string> Words(string? search)
            => Normalize(search ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8).ToList();

        private bool Matches(CatalogProduct item, CatalogQuery query, string? skipFacet)
        {
            var price = item.LowestPrice(Now);
            if (query.Min != null && price < query.Min)
                return false;
            if (query.Max != null && price > query.Max)
                return false;
            if (query.OnSale && !item.Product.IsOnSale(Now))
                return false;
            if (query.InStock && !item.InStock(AllowBackorders))
                return false;
            if (skipFacet != "brand" && query.Brands.Count > 0 && !query.Brands.Contains(item.Product.Brand, StringComparer.OrdinalIgnoreCase))
                return false;

            foreach (var (name, values) in query.Attributes)
            {
                if (string.Equals(name, skipFacet, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!item.Attributes.Any(attribute => attribute.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && values.Contains(attribute.Value, StringComparer.OrdinalIgnoreCase)))
                    return false;
            }

            return true;
        }

        public BrowseResult Browse(CatalogQuery query, int? categoryId = null)
        {
            var scope = Products.AsEnumerable();
            if (categoryId != null)
            {
                var ids = WithDescendants(categoryId.Value);
                scope = scope.Where(item => ids.Contains(item.Product.CategoryId));
            }

            var words = Words(query.Search);
            var scores = new Dictionary<int, int>();
            if (words.Count > 0)
            {
                foreach (var item in scope)
                    scores[item.Id] = Score(item, words);
                scope = scope.Where(item => scores[item.Id] > 0);
            }

            var baseList = scope.ToList();
            var items = baseList.Where(item => Matches(item, query, null)).ToList();
            var sort = query.Sort ?? (words.Count > 0 ? CatalogSort.Relevance : CatalogSort.Newest);
            items = sort switch
            {
                CatalogSort.Relevance when words.Count > 0 => items.OrderByDescending(item => scores[item.Id]).ThenByDescending(item => item.Product.SoldCount).ToList(),
                CatalogSort.PriceLow => items.OrderBy(item => item.LowestPrice(Now)).ThenBy(item => item.Product.Name).ToList(),
                CatalogSort.PriceHigh => items.OrderByDescending(item => item.LowestPrice(Now)).ThenBy(item => item.Product.Name).ToList(),
                CatalogSort.BestSelling => items.OrderByDescending(item => item.Product.SoldCount).ThenByDescending(item => item.Product.CreatedAt).ToList(),
                CatalogSort.Discount => items.OrderByDescending(item => item.Product.DiscountPercent(Now)).ThenBy(item => item.LowestPrice(Now)).ToList(),
                _ => items
            };

            var facets = new List<Facet>();
            var brandValues = baseList.Where(item => item.Product.Brand.Length > 0).Select(item => item.Product.Brand).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(brand => brand, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (brandValues.Count > 0)
            {
                var pool = baseList.Where(item => Matches(item, query, "brand")).ToList();
                facets.Add(new Facet("brand", string.Empty, brandValues
                    .Select(brand => new FacetValue(brand, pool.Count(item => item.Product.Brand.Equals(brand, StringComparison.OrdinalIgnoreCase)), query.Brands.Contains(brand, StringComparer.OrdinalIgnoreCase)))
                    .ToList()));
            }

            foreach (var group in baseList.SelectMany(item => item.Attributes).GroupBy(attribute => attribute.Name, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Min(attribute => attribute.SortOrder)).ThenBy(group => group.Key))
            {
                var name = group.First().Name;
                var values = group.Select(attribute => attribute.Value).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (values.Count < 2 && !query.Attributes.ContainsKey(name))
                    continue;

                var selected = query.Attributes.TryGetValue(name, out var chosen) ? chosen : Array.Empty<string>();
                var pool = baseList.Where(item => Matches(item, query, name)).ToList();
                facets.Add(new Facet(name, name, values
                    .Select(value => new FacetValue(value, pool.Count(item => item.Attributes.Any(attribute => attribute.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && attribute.Value.Equals(value, StringComparison.OrdinalIgnoreCase))), selected.Contains(value, StringComparer.OrdinalIgnoreCase)))
                    .ToList()));
            }

            var prices = baseList.Select(item => item.LowestPrice(Now)).ToList();
            return new BrowseResult(items, facets, prices.Count == 0 ? 0 : prices.Min(), prices.Count == 0 ? 0 : prices.Max(), sort);
        }

        public IReadOnlyList<CatalogProduct> Related(CatalogProduct product, int count)
        {
            var sameCategory = Products.Where(item => item.Id != product.Id && item.Product.CategoryId == product.Product.CategoryId && product.Product.CategoryId > 0);
            var sameBrand = Products.Where(item => item.Id != product.Id && product.Product.Brand.Length > 0 && item.Product.Brand.Equals(product.Product.Brand, StringComparison.OrdinalIgnoreCase));
            return sameCategory
                .OrderByDescending(item => item.Product.SoldCount)
                .Concat(sameBrand.OrderByDescending(item => item.Product.SoldCount))
                .DistinctBy(item => item.Id)
                .Take(count)
                .ToList();
        }

        public IReadOnlyList<CatalogProduct> Deals(int count)
            => Products.Where(item => item.Product.IsOnSale(Now) && item.InStock(AllowBackorders))
                .OrderBy(item => item.Product.SaleEndsAt ?? DateTime.MaxValue)
                .ThenByDescending(item => item.Product.DiscountPercent(Now))
                .Take(count)
                .ToList();

        public DateTime? DealsEnd(int count) => Deals(count).Select(item => item.Product.SaleEndsAt).Where(end => end != null).Min();

        public IReadOnlyList<CatalogProduct> Newest(int count) => Products.Take(count).ToList();

        public IReadOnlyList<CatalogProduct> BestSellers(int count)
            => Products.Where(item => item.Product.SoldCount > 0).OrderByDescending(item => item.Product.SoldCount).ThenByDescending(item => item.Product.CreatedAt).Take(count).ToList();

        public IReadOnlyList<CatalogProduct> Featured(int count) => Products.Where(item => item.Product.IsFeatured).Take(count).ToList();
    }

    public sealed class CatalogCache
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

        private readonly Func<Task<CatalogIndex>> _load;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private CatalogIndex? _index;
        private DateTime _loadedAt;

        public CatalogCache(Func<Task<CatalogIndex>> load, Func<DateTime> clock)
        {
            _load = load;
            _clock = clock;
        }

        public void Invalidate() => _index = null;

        public async Task<CatalogIndex> IndexAsync()
        {
            var current = _index;
            if (current != null && _clock() - _loadedAt < Lifetime)
                return current;

            await _gate.WaitAsync();
            try
            {
                if (_index != null && _clock() - _loadedAt < Lifetime)
                    return _index;

                _index = await _load();
                _loadedAt = _clock();
                return _index;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
