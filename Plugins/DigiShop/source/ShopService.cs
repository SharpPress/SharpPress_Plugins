using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;
using SharpPress.Services;

namespace DigiShop
{
    public sealed record CheckoutForm(string Name, string Email, string Phone, string Address, string City, string Region, string PostalCode, string Notes, int ShippingMethodId, string GatewayId, IReadOnlyDictionary<string, string>? Extra = null, IReadOnlyDictionary<string, string>? Credits = null);

    public sealed record CartView(IReadOnlyList<PricedLine> Lines, string CouponCode)
    {
        public int Count => Lines.Sum(line => line.Quantity);
        public bool NeedsShipping => Lines.Any(line => line.Product.RequiresShipping);
    }

    public sealed partial class ShopService : IShop
    {
        public const int MaxQuantity = 999;

        private readonly IPluginContext _context;
        private readonly SemaphoreSlim _stockGate = new(1, 1);

        public ShopService(IPluginContext context)
        {
            _context = context;
            Catalog = new CatalogCache(LoadCatalogAsync, () => DateTime.UtcNow);
            CatalogChanged += Catalog.Invalidate;
        }

        public CatalogCache Catalog { get; }

        private async Task<CatalogIndex> LoadCatalogAsync()
        {
            var index = new CatalogIndex(
                await Db.WhereAsync<Product>(product => product.IsActive && product.TrashedAt == null),
                await Db.GetAllAsync<ProductVariant>(),
                await Db.GetAllAsync<ProductImage>(),
                await Db.GetAllAsync<ProductAttribute>(),
                await Db.GetAllAsync<ShopCategory>(),
                DateTime.UtcNow,
                Settings.AllowBackorders,
                Reviews.ByProduct(await new ReviewStore(Db).ApprovedAllAsync()));
            _sitemap = SitemapPathsFor(index);
            return index;
        }

        private volatile IReadOnlyList<string> _sitemap = Array.Empty<string>();

        public IReadOnlyList<string> SitemapPaths => _sitemap;

        public static IReadOnlyList<string> SitemapPathsFor(CatalogIndex index)
            => new[] { "/shop" }
                .Concat(index.Categories.Select(Storefront.CategoryUrl))
                .Concat(index.Products.Select(item => Storefront.ProductUrl(item.Product)))
                .ToList();

        private IPluginDatabase Db => _context.Database;

        public ShopSettings Settings => _context.Settings.Get<ShopSettings>();

        public string AssetsHead => Storefront.AssetsHead + string.Concat(_context.Plugins.GetAll<IShopAssets>().Select(assets => assets.Head).Distinct());

        public ProductInfo InfoOf(CatalogProduct item)
        {
            var now = DateTime.UtcNow;
            var product = item.Product;
            return new ProductInfo(
                product,
                Storefront.ProductUrl(product),
                Storefront.SafeUrl(item.Gallery.FirstOrDefault()),
                FormatMoney(item.LowestPrice(now)),
                FormatMoney(product.Price),
                product.IsOnSale(now),
                item.InStock(Settings.AllowBackorders),
                item.Stock,
                item.Variants,
                item.Attributes.Select(attribute => new ProductSpec(attribute.Name, attribute.Value)).ToList(),
                item.Category?.Name ?? string.Empty,
                item.Rating.Average,
                item.Rating.Count);
        }

        public async Task<IReadOnlyList<ProductInfo>> ProductInfoAsync(IReadOnlyCollection<int> productIds)
        {
            var index = await Catalog.IndexAsync();
            return productIds.Distinct().Select(index.ById).Where(item => item != null).Select(item => InfoOf(item!)).ToList();
        }

        public string CartToken(Microsoft.AspNetCore.Http.HttpContext http) => http.Request.Cookies[Storefront.CartCookie] ?? string.Empty;

        public async Task<CartSnapshot?> FindCartAsync(string token)
        {
            if (string.IsNullOrEmpty(token) || await Db.FindAsync<ShopCart>(cart => cart.Token == token) is not { } found)
                return null;
            return Snapshot(found, await PriceAsync(found));
        }

        public static CartSnapshot Snapshot(ShopCart cart, CartView view)
            => new(cart.Token, cart.UpdatedAt,
                view.Lines.Select(line => new CartItem(line.Product.Id, line.Variant?.Id ?? 0, line.Name, line.Url, Storefront.SafeUrl(line.Product.ImageUrl), line.Quantity, line.Total)).ToList(),
                view.Lines.Sum(line => line.Total));

        public async Task<bool> OpenCartAsync(Microsoft.AspNetCore.Http.HttpContext http, string token, string couponCode = "")
        {
            if (string.IsNullOrEmpty(token) || await Db.FindAsync<ShopCart>(cart => cart.Token == token) is not { } found || LinesOf(found).Count == 0)
                return false;
            if (!string.IsNullOrWhiteSpace(couponCode))
                await ApplyCouponAsync(found, couponCode);
            Storefront.SetCartCookie(http, found.Token);
            return true;
        }

        private OpenPrice? OpenPriceOf(int productId)
            => _context.Plugins.GetAll<IOpenPrices>().Distinct().Select(prices => prices.For(productId)).FirstOrDefault(price => price != null);

        public async Task<bool> AddOpenPriceAsync(Microsoft.AspNetCore.Http.HttpContext http, int productId, decimal amount)
        {
            amount = Money.Round(amount, Currency);
            if (OpenPriceOf(productId)?.Accepts(amount) != true || await Db.GetAsync<Product>(productId) is not { TrashedAt: null })
                return false;

            var token = CartToken(http);
            var cart = await CartAsync(token, true);
            var lines = LinesOf(cart).Where(line => line.ProductId != productId).ToList();
            lines.Add(new CartLine { ProductId = productId, Quantity = 1, Amount = amount });
            await SaveLinesAsync(cart, lines);
            if (cart.Token != token)
                Storefront.SetCartCookie(http, cart.Token);
            return true;
        }

        public string Currency => Money.Normalize(Settings.Currency);

        public string FormatMoney(decimal amount) => Money.Format(amount, Currency, CultureInfo.CurrentUICulture);

        public async Task<IReadOnlyList<Product>> ProductsAsync(int? categoryId = null, string? search = null)
        {
            var products = await Db.WhereAsync<Product>(product => product.IsActive && product.TrashedAt == null);
            return products
                .Where(product => categoryId == null || product.CategoryId == categoryId)
                .Where(product => string.IsNullOrWhiteSpace(search) || product.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(product => product.CreatedAt)
                .ToList();
        }

        public Task<Product?> ProductBySlugAsync(string slug) => Db.FindAsync<Product>(product => product.Slug == slug && product.TrashedAt == null);

        public async Task<IReadOnlyList<ProductVariant>> VariantsAsync(int productId)
            => (await Db.WhereAsync<ProductVariant>(variant => variant.ProductId == productId)).OrderBy(variant => variant.SortOrder).ThenBy(variant => variant.Id).ToList();

        public async Task<IReadOnlyList<ProductImage>> ImagesAsync(int productId)
            => (await Db.WhereAsync<ProductImage>(image => image.ProductId == productId)).OrderBy(image => image.SortOrder).ThenBy(image => image.Id).ToList();

        public async Task<IReadOnlyList<ProductAttribute>> AttributesAsync(int productId)
            => (await Db.WhereAsync<ProductAttribute>(attribute => attribute.ProductId == productId)).OrderBy(attribute => attribute.SortOrder).ThenBy(attribute => attribute.Id).ToList();

        public async Task<ILookup<int, ProductVariant>> AllVariantsAsync()
            => (await Db.GetAllAsync<ProductVariant>()).OrderBy(variant => variant.SortOrder).ToLookup(variant => variant.ProductId);

        public static int StockOf(Product product, IEnumerable<ProductVariant> variants)
        {
            var list = variants.ToList();
            return list.Count > 0 ? list.Sum(variant => Math.Max(0, variant.Stock)) : product.Stock;
        }

        public bool IsSoldOut(Product product, IEnumerable<ProductVariant> variants)
            => product.TrackStock && !Settings.AllowBackorders && StockOf(product, variants) <= 0;

        public async Task<IReadOnlyList<ShopCategory>> CategoriesAsync()
            => (await Db.GetAllAsync<ShopCategory>()).OrderBy(category => category.SortOrder).ThenBy(category => category.Name).ToList();

        public async Task<IReadOnlyList<ShippingMethod>> ShippingMethodsAsync()
            => (await Db.WhereAsync<ShippingMethod>(method => method.IsActive)).OrderBy(method => method.SortOrder).ThenBy(method => method.Id).ToList();

        public IReadOnlyList<IPaymentGateway> Gateways(PaymentRequest? request = null)
            => _context.Plugins.GetAll<IPaymentGateway>().Where(gateway => request == null || gateway.IsAvailable(request)).ToList();

        public static string NewToken(int bytes = 24) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

        public async Task<ShopCart> CartAsync(string? token, bool create)
        {
            if (!string.IsNullOrEmpty(token) && await Db.FindAsync<ShopCart>(cart => cart.Token == token) is { } existing)
                return existing;

            var cart = new ShopCart { Token = NewToken() };
            if (create)
                await Db.SaveAsync(cart);
            return cart;
        }

        public static List<CartLine> LinesOf(ShopCart cart)
        {
            try
            {
                return JsonSerializer.Deserialize<List<CartLine>>(cart.Lines) ?? new();
            }
            catch (JsonException)
            {
                return new();
            }
        }

        public async Task<CartView> PriceAsync(ShopCart cart)
        {
            var lines = new List<PricedLine>();
            foreach (var line in LinesOf(cart))
            {
                var product = await Db.GetAsync<Product>(line.ProductId);
                if (product is { TrashedAt: null } && OpenPriceOf(product.Id) is { } open)
                {
                    if (open.Accepts(line.Amount))
                        lines.Add(new PricedLine(product, null, 1, line.Amount) { IsOpenPrice = true, Url = open.Url });
                    continue;
                }

                if (product == null || !product.IsActive || product.TrashedAt != null)
                    continue;

                ProductVariant? variant = null;
                if (line.VariantId > 0)
                {
                    variant = await Db.GetAsync<ProductVariant>(line.VariantId);
                    if (variant == null || variant.ProductId != product.Id)
                        continue;
                }

                lines.Add(new PricedLine(product, variant, line.Quantity, Pricing.UnitPrice(product, variant)));
            }

            return new CartView(lines, cart.CouponCode);
        }

        public async Task<string?> AddAsync(ShopCart cart, int productId, int variantId, int quantity)
        {
            var product = await Db.GetAsync<Product>(productId);
            if (product == null || !product.IsActive || product.TrashedAt != null || OpenPriceOf(productId) != null)
                return "digishop.cart.missing";

            var variants = await VariantsAsync(product.Id);
            if (variants.Count > 0 && variants.All(variant => variant.Id != variantId))
                return "digishop.cart.chooseVariant";
            if (variants.Count == 0)
                variantId = 0;

            var lines = LinesOf(cart);
            var line = lines.FirstOrDefault(item => item.ProductId == productId && item.VariantId == variantId);
            var wanted = Math.Clamp((line?.Quantity ?? 0) + Math.Max(1, quantity), 1, MaxQuantity);
            var available = variantId > 0 ? variants.First(variant => variant.Id == variantId).Stock : product.Stock;
            if (product.TrackStock && !Settings.AllowBackorders && wanted > available)
                return "digishop.cart.noStock";

            if (line == null)
                lines.Add(new CartLine { ProductId = productId, VariantId = variantId, Quantity = wanted });
            else
                line.Quantity = wanted;

            await SaveLinesAsync(cart, lines);
            return null;
        }

        public async Task UpdateAsync(ShopCart cart, IReadOnlyDictionary<string, int> quantities)
        {
            var lines = LinesOf(cart);
            foreach (var line in lines)
            {
                if (quantities.TryGetValue($"{line.ProductId}-{line.VariantId}", out var quantity))
                    line.Quantity = Math.Clamp(quantity, 0, MaxQuantity);
            }

            await SaveLinesAsync(cart, lines.Where(line => line.Quantity > 0).ToList());
        }

        public async Task<string?> ApplyCouponAsync(ShopCart cart, string code)
        {
            code = code.Trim();
            if (code.Length == 0)
            {
                cart.CouponCode = string.Empty;
                await Db.SaveAsync(cart);
                return null;
            }

            var coupon = await FindCouponAsync(code);
            var view = await PriceAsync(cart);
            var problem = Pricing.CouponProblem(coupon, view.Lines.Where(line => !line.IsOpenPrice).Sum(line => line.Total), DateTime.UtcNow);
            if (problem != null)
                return problem;

            cart.CouponCode = coupon!.Code;
            await Db.SaveAsync(cart);
            return null;
        }

        public async Task<Coupon?> FindCouponAsync(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return null;
            var upper = code.Trim().ToUpperInvariant();
            return (await Db.WhereAsync<Coupon>(coupon => coupon.IsActive)).FirstOrDefault(coupon => coupon.Code.Equals(upper, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<Totals> TotalsAsync(CartView view, int shippingMethodId)
        {
            var coupon = await FindCouponAsync(view.CouponCode);
            var method = shippingMethodId > 0 ? (await ShippingMethodsAsync()).FirstOrDefault(item => item.Id == shippingMethodId) : null;
            var totals = Pricing.Calculate(view.Lines, coupon, method, await Db.GetAllAsync<TaxRate>(), DateTime.UtcNow);
            return totals with
            {
                Discount = Money.Round(totals.Discount, Currency),
                Shipping = Money.Round(totals.Shipping, Currency),
                Tax = Money.Round(totals.Tax, Currency),
                Total = Money.Round(totals.Total, Currency)
            };
        }

        private async Task SaveLinesAsync(ShopCart cart, List<CartLine> lines)
        {
            cart.Lines = JsonSerializer.Serialize(lines);
            cart.UpdatedAt = DateTime.UtcNow;
            await Db.SaveAsync(cart);
        }

        public static string? NameProblem(string name)
            => string.IsNullOrWhiteSpace(name) || name.Length > 120 ? "digishop.checkout.nameRequired" : null;

        public static string? AddressProblem(string address, string city)
            => string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(city) ? "digishop.checkout.addressRequired" : null;

        public CheckoutLayout Layout() => CheckoutLayout.From(_context.Plugins.GetAll<ICheckoutFieldSource>());

        public static string? Validate(CheckoutForm form, bool needsShipping, CheckoutLayout? layout = null)
        {
            layout ??= CheckoutLayout.Default;
            if (NameProblem(form.Name) is { } nameProblem)
                return nameProblem;
            var email = layout.Email == FieldMode.Hidden ? string.Empty : form.Email.Trim();
            if ((layout.Email == FieldMode.Required || email.Length > 0) && (email.Length == 0 || !email.Contains('@') || email.Length > 200))
                return "digishop.checkout.emailRequired";
            if (layout.Phone == FieldMode.Required && string.IsNullOrWhiteSpace(form.Phone))
                return "digishop.checkout.phoneRequired";
            if (layout.Problem(form.Extra ?? new Dictionary<string, string>()) is { } fieldProblem)
                return fieldProblem;
            if (needsShipping && AddressProblem(form.Address, form.City) is { } addressProblem)
                return addressProblem;
            if (needsShipping && form.ShippingMethodId <= 0)
                return "digishop.checkout.shippingRequired";
            if (string.IsNullOrWhiteSpace(form.GatewayId))
                return "digishop.checkout.gatewayRequired";
            return null;
        }

        public async Task<(ShopOrder? Order, string? Problem)> PlaceOrderAsync(ShopCart cart, CheckoutForm form, string username)
        {
            await _stockGate.WaitAsync();
            try
            {
                var view = await PriceAsync(cart);
                if (view.Lines.Count == 0)
                    return (null, "digishop.cart.empty");

                var layout = Layout().ForCart(view.Lines.Select(line => line.Product.Id));
                var shippingId = view.NeedsShipping ? form.ShippingMethodId : 0;
                var plan = await PlanCreditsAsync(username, form.Credits, (await TotalsAsync(view, shippingId)).Total);
                if (plan.CoversAll)
                    form = form with { GatewayId = CreditGateway };
                var problem = Validate(form, view.NeedsShipping, layout);
                if (problem != null)
                    return (null, problem);
                if (plan.Problem is { } creditProblem)
                    return (null, CreditProblemPrefix + creditProblem.Id);

                var methods = view.NeedsShipping ? await ShippingMethodsAsync() : Array.Empty<ShippingMethod>();
                var method = methods.FirstOrDefault(item => item.Id == form.ShippingMethodId);
                if (view.NeedsShipping && method == null)
                    return (null, "digishop.checkout.shippingRequired");

                foreach (var line in view.Lines.Where(line => line.Product.TrackStock && !Settings.AllowBackorders))
                {
                    if (line.Quantity > line.Available)
                        return (null, "digishop.cart.noStock");
                }

                var totals = await TotalsAsync(view, method?.Id ?? 0);
                if (!plan.CoversAll)
                {
                    var choice = GatewayChoices(Terms(view, totals.Total, plan.Due, Currency)).FirstOrDefault(choice => choice.Offer.Available && choice.Gateway.Id == form.GatewayId);
                    if (choice == null)
                        return (null, "digishop.checkout.gatewayRequired");
                    totals = totals.WithFee(choice.Offer.Fee);
                }

                var order = new ShopOrder
                {
                    Number = DateTime.UtcNow.ToString("yyMMdd", CultureInfo.InvariantCulture) + "-" + NewToken(3).ToUpperInvariant(),
                    AccessKey = NewToken(),
                    Username = username,
                    CustomerName = form.Name.Trim(),
                    Email = layout.Email == FieldMode.Hidden ? string.Empty : form.Email.Trim(),
                    Phone = layout.Phone == FieldMode.Hidden ? string.Empty : form.Phone.Trim(),
                    Address = form.Address.Trim(),
                    City = form.City.Trim(),
                    Region = form.Region.Trim(),
                    PostalCode = form.PostalCode.Trim(),
                    Notes = layout.Notes == FieldMode.Hidden ? string.Empty : form.Notes.Trim(),
                    Currency = Currency,
                    Subtotal = totals.Subtotal,
                    Discount = totals.Discount,
                    Shipping = totals.Shipping,
                    Tax = totals.Tax,
                    Fee = totals.Fee,
                    Total = totals.Total,
                    Credit = plan.Used,
                    CouponCode = totals.CouponProblem == null ? view.CouponCode : string.Empty,
                    ShippingMethod = method?.Name ?? string.Empty,
                    GatewayId = form.GatewayId,
                    StockReserved = true
                };
                try
                {
                    if (!await ReserveCreditsAsync(order.Number, username, plan))
                        return (null, "digishop.credit.changed");
                    await Db.SaveAsync(order);
                }
                catch
                {
                    await DropCreditsAsync(order.Number);
                    throw;
                }

                foreach (var field in layout.Fields)
                {
                    var value = form.Extra?.GetValueOrDefault(field.Key)?.Trim() ?? string.Empty;
                    if (value.Length > 0)
                        await Db.SaveAsync(new ShopOrderField { OrderId = order.Id, OrderNumber = order.Number, Key = field.Key, Label = field.Label.Length > 120 ? field.Label[..120] : field.Label, Value = value });
                }

                foreach (var line in view.Lines)
                {
                    await Db.SaveAsync(new ShopOrderItem
                    {
                        OrderId = order.Id,
                        ProductId = line.Product.Id,
                        VariantId = line.Variant?.Id ?? 0,
                        Name = line.Name,
                        Sku = line.Sku,
                        UnitPrice = line.UnitPrice,
                        Quantity = line.Quantity,
                        LineTotal = line.Total
                    });
                    await ChangeStockAsync(line.Product.Id, line.Variant?.Id ?? 0, -line.Quantity);
                }

                if (order.CouponCode.Length > 0 && await FindCouponAsync(order.CouponCode) is { } coupon)
                {
                    coupon.Used++;
                    await Db.SaveAsync(coupon);
                }

                await SaveLinesAsync(cart, new List<CartLine>());
                cart.CouponCode = string.Empty;
                await Db.SaveAsync(cart);
                await _context.Events.PublishAsync(new OrderPlacedEvent(order.Number, order.Total, order.Currency));
                return (order, null);
            }
            finally
            {
                _stockGate.Release();
            }
        }

        private async Task ChangeStockAsync(int productId, int variantId, int change)
        {
            var product = await Db.GetAsync<Product>(productId);
            if (product == null || !product.TrackStock)
                return;

            if (variantId > 0 && await Db.GetAsync<ProductVariant>(variantId) is { } variant)
            {
                variant.Stock += change;
                await Db.SaveAsync(variant);
            }
            else
            {
                product.Stock += change;
                await Db.SaveAsync(product);
            }

            NotifyCatalogChanged();
        }

        public Task<ShopOrder?> FindOrderAsync(string number) => Db.FindAsync<ShopOrder>(order => order.Number == number);

        public async Task<IReadOnlyList<ShopOrder>> UnpaidOrdersAsync(string gatewayId)
            => (await Db.WhereAsync<ShopOrder>(order => order.GatewayId == gatewayId && order.Status == OrderStatus.Pending)).ToList();

        public async Task<IReadOnlyList<ShopOrderField>> OrderFieldRowsAsync(string orderNumber)
            => await Db.WhereAsync<ShopOrderField>(field => field.OrderNumber == orderNumber);

        public async Task<IReadOnlyDictionary<string, string>> OrderFieldsAsync(string orderNumber)
            => (await OrderFieldRowsAsync(orderNumber)).GroupBy(field => field.Key).ToDictionary(group => group.Key, group => group.First().Value);

        public async Task<IReadOnlyList<Product>> ProductsAsync()
            => (await Db.GetAllAsync<Product>()).Where(product => product.TrashedAt == null).OrderBy(product => product.Name).ToList();

        public async Task<Product?> SaveProductAsync(Product product)
        {
            product.Name = product.Name.Trim();
            if (product.Name.Length == 0)
                return null;
            if (string.IsNullOrWhiteSpace(product.Slug))
                product.Slug = DigiShop.Pages.ShopPageModel.Slugify(product.Name);
            var slug = product.Slug;
            for (var number = 2; await Db.FindAsync<Product>(other => other.Slug == product.Slug && other.Id != product.Id) != null; number++)
                product.Slug = $"{slug}-{number}";
            await Db.SaveAsync(product);
            NotifyCatalogChanged();
            return product;
        }

        public async Task<bool> SetShippingAsync(int productId, bool requiresShipping)
        {
            if (await Db.GetAsync<Product>(productId) is not { } product)
                return false;
            if (product.RequiresShipping != requiresShipping)
            {
                product.RequiresShipping = requiresShipping;
                await Db.SaveAsync(product);
                NotifyCatalogChanged();
            }
            return true;
        }

        public IReadOnlyList<IOrderSection> OrderSections() => _context.Plugins.GetAll<IOrderSection>().Distinct().ToList();

        public IReadOnlyList<IProductEditorSection> EditorSections()
            => _context.Plugins.GetAll<IProductEditorSection>().Where(section => CheckoutLayout.ValidKey(section.Key)).GroupBy(section => section.Key).Select(group => group.First()).ToList();

        public async Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => await Db.WhereAsync<ShopOrderItem>(item => item.OrderId == orderId);

        public async Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result)
        {
            var order = await FindOrderAsync(orderNumber);
            if (order == null || !order.GatewayId.Equals(gatewayId, StringComparison.OrdinalIgnoreCase))
                return false;

            order.PaymentMessage = result.Message;
            switch (result.Status)
            {
                case PaymentStatus.Paid when order.Status is OrderStatus.Pending or OrderStatus.Failed:
                    if (!await TakeCreditsAsync(order))
                    {
                        order.Status = OrderStatus.Pending;
                        order.TransactionId = result.TransactionId;
                        order.PaymentMessage = _context.Translations["digishop.credit.short"];
                        await Db.SaveAsync(order);
                        return true;
                    }
                    if (!order.StockReserved)
                    {
                        foreach (var item in await OrderItemsAsync(order.Id))
                            await ChangeStockAsync(item.ProductId, item.VariantId, -item.Quantity);
                        order.StockReserved = true;
                    }
                    order.Status = OrderStatus.Paid;
                    order.TransactionId = result.TransactionId;
                    order.PaidAt = DateTime.UtcNow;
                    await CountSalesAsync(order);
                    await Db.SaveAsync(order);
                    await MailStatusAsync(order, OrderStatus.Paid);
                    await AlertAsync("payment", _context.Translations.Get("digishop.mail.subject.Paid", new { number = order.Number }), AdminUrl(order),
                        order.Number, order.CustomerName, Money.Format(order.Total, order.Currency, _context.Translations.Culture));
                    await _context.Events.PublishAsync(new OrderPaidEvent(order.Number, order.Total, order.Currency, gatewayId));
                    await PublishStatusAsync(order);
                    return true;
                case PaymentStatus.Failed or PaymentStatus.Cancelled when order.Status == OrderStatus.Pending:
                    order.Status = OrderStatus.Failed;
                    await ReleaseStockAsync(order);
                    await Db.SaveAsync(order);
                    await ReleaseCreditsAsync(order.Number);
                    await PublishStatusAsync(order);
                    return true;
                default:
                    await Db.SaveAsync(order);
                    return result.Status == PaymentStatus.Pending;
            }
        }

        public async Task<bool> SetStatusAsync(string orderNumber, OrderStatus status)
        {
            var order = await FindOrderAsync(orderNumber);
            if (order == null)
                return false;

            if (!IsClosed(status) && !await TakeCreditsAsync(order))
                return false;

            if (IsClosed(status))
                await ReleaseStockAsync(order);
            else if (!order.StockReserved)
            {
                foreach (var item in await OrderItemsAsync(order.Id))
                    await ChangeStockAsync(item.ProductId, item.VariantId, -item.Quantity);
                order.StockReserved = true;
            }

            if (status is OrderStatus.Paid or OrderStatus.Completed && order.PaidAt == null)
                order.PaidAt = DateTime.UtcNow;
            var changed = order.Status != status;
            order.Status = status;
            await CountSalesAsync(order);
            await Db.SaveAsync(order);
            if (IsClosed(status))
                await ReleaseCreditsAsync(order.Number);
            if (changed)
            {
                await MailStatusAsync(order, status);
                await PublishStatusAsync(order);
            }
            return true;
        }

        private async Task PublishStatusAsync(ShopOrder order)
            => await _context.Events.PublishAsync(new OrderStatusChangedEvent(order.Number, order.Status, order.Total, order.Currency));

        public string SiteUrl { get; private set; } = string.Empty;

        public void RememberSite(string url) => SiteUrl = url.TrimEnd('/');

        private OrderMail Mailer()
            => new(SendHtmlAsync, _context.Translations, Settings, () => _context.Translations["digishop.shop.title"], () => SiteUrl, message => _context.Logger.LogError($"DigiShop: {message}"));

        private async Task SendHtmlAsync(string to, string subject, string body)
        {
            var email = _context.ServiceProvider.GetService<IEmailService>() ?? throw new InvalidOperationException("No email service is available.");
            await email.SendAsync(to, subject, body, true);
        }

        private async Task MailStatusAsync(ShopOrder order, OrderStatus status)
            => await Mailer().CustomerAsync(order, await OrderItemsAsync(order.Id), status, await MailSectionsAsync(order, status), StatusText(order));

        public async Task MailPlacedAsync(ShopOrder order)
        {
            var items = await OrderItemsAsync(order.Id);
            var mail = Mailer();
            await mail.CustomerAsync(order, items, OrderStatus.Pending, await MailSectionsAsync(order, OrderStatus.Pending), StatusText(order));
            await mail.OwnerAsync(order, items);
            await AlertAsync("order", _context.Translations.Get("digishop.mail.ownerIntro", new { number = order.Number }), AdminUrl(order),
                new[] { order.Number, order.CustomerName, order.Phone, Money.Format(order.Total, order.Currency, _context.Translations.Culture) }.Concat(items.Select(item => $"{item.Name} × {item.Quantity}")).ToArray());
        }

        public async Task<string?> SendTestAsync(string to, string shopName)
        {
            try
            {
                await SendHtmlAsync(to, _context.Translations.Get("digishop.mail.test.subject", new { shop = shopName }), _context.Translations["digishop.mail.test.body"]).WaitAsync(OrderMail.SendTimeout);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public event Action? CatalogChanged;

        public void NotifyCatalogChanged() => CatalogChanged?.Invoke();

        private async Task CountSalesAsync(ShopOrder order)
        {
            var sold = Pricing.CountsAsSold(order.Status);
            if (sold == order.SalesCounted)
                return;

            var change = sold ? 1 : -1;
            foreach (var item in await OrderItemsAsync(order.Id))
            {
                if (await Db.GetAsync<Product>(item.ProductId) is { } product)
                {
                    product.SoldCount = Math.Max(0, product.SoldCount + change * item.Quantity);
                    await Db.SaveAsync(product);
                }
            }

            order.SalesCounted = sold;
            NotifyCatalogChanged();
        }

        private async Task ReleaseStockAsync(ShopOrder order)
        {
            if (!order.StockReserved)
                return;

            foreach (var item in await OrderItemsAsync(order.Id))
                await ChangeStockAsync(item.ProductId, item.VariantId, item.Quantity);
            order.StockReserved = false;
        }
    }

    public sealed class OrderPlacedEvent : SharpPress.Events.BaseEvent
    {
        public OrderPlacedEvent(string number, decimal total, string currency)
        {
            Number = number;
            Total = total;
            Currency = currency;
        }

        public string Number { get; }
        public decimal Total { get; }
        public string Currency { get; }
    }

    public sealed class OrderPaidEvent : SharpPress.Events.BaseEvent
    {
        public OrderPaidEvent(string number, decimal total, string currency, string gatewayId)
        {
            Number = number;
            Total = total;
            Currency = currency;
            GatewayId = gatewayId;
        }

        public string Number { get; }
        public decimal Total { get; }
        public string Currency { get; }
        public string GatewayId { get; }
    }

    public sealed class OrderStatusChangedEvent : SharpPress.Events.BaseEvent
    {
        public OrderStatusChangedEvent(string number, OrderStatus status, decimal total, string currency)
        {
            Number = number;
            Status = status;
            Total = total;
            Currency = currency;
        }

        public string Number { get; }
        public OrderStatus Status { get; }
        public decimal Total { get; }
        public string Currency { get; }
    }
}
