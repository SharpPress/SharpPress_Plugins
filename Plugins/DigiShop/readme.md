# DigiShop

A complete shop for SharpPress 2.9.3 or newer: products with variants, stock, galleries, brands, specifications and timed sales, nested categories, a shop front with deals and best sellers, filters and sorting, a cart, checkout, orders, coupons, shipping methods, tax rates and payment gateways supplied by other plugins.

## Pages

| Address | Page |
|---|---|
| `/shop` | Shop front: categories, deals, newest, best sellers and featured products |
| `/shop/all`, `/shop/category/{slug}`, `/shop/search?q=` | Product lists with filters, sorting and pages |
| `/shop/product/{slug}` | Product page with gallery, options, specifications and related products |
| `/shop/cart` | Cart and coupon code |
| `/shop/checkout` | Contact, address, shipping and payment |
| `/shop/order/{number}?key=…` | Order status, reachable only with the order's private key |
| `/admin/shop/products`, `/admin/shop/orders`, `/admin/shop/setup` | Admin pages |

The shop settings (currency, low-stock warning, backorders, products per page) are under **Plugins → Shop Settings**, and the currency is asked for in the setup step after installing. The currency can be a code such as `IRT`, `IRR` or `USD`, or the words تومان, ریال, Toman or Rial.

DigiShop sells within one country: checkout asks for an address without a country, every active shipping method is offered, and every tax rate is added to every order. Shipping methods and tax rates are set under **Shop setup**.

## Adding a payment gateway

A gateway is its own plugin. It compiles against DigiShop and declares it as a dependency, so SharpPress starts it after DigiShop and shares DigiShop's types with it.

```xml
<ProjectReference Include="..\DigiShop\source\DigiShop.csproj">
  <Private>false</Private>
  <ExcludeAssets>runtime</ExcludeAssets>
</ProjectReference>
```

```csharp
[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.0.0")]

public class MyGatewayPlugin : IPlugin
{
    public Task OnLoadAsync(IPluginContext context)
    {
        context.Plugins.Provide<IPaymentGateway>(new MyGateway(), "my-gateway");
        return Task.CompletedTask;
    }
}

public class MyGateway : IPaymentGateway
{
    public string Id => "my-gateway";
    public string Name => "My gateway";
    public string Description => "Pay by card.";

    public Task<PaymentStart> StartAsync(PaymentRequest request, CancellationToken token)
        => Task.FromResult(PaymentStart.Redirect("https://pay.example/...?return=" + Uri.EscapeDataString(request.ReturnUrl)));

    public Task<PaymentResult> CompleteAsync(PaymentCallback callback, CancellationToken token)
        => Task.FromResult(PaymentResult.Paid("transaction-id"));
}
```

- `StartAsync` gets the order number, amount, currency, customer, a `ReturnUrl` for the shopper and a `NotifyUrl` for server-to-server calls. Return `PaymentStart.Redirect(url)` to send the shopper to the provider, or `PaymentStart.Done(result)` when no redirect is needed (for example cash on delivery).
- `CompleteAsync` is called when the shopper comes back to `ReturnUrl` or the provider calls `NotifyUrl`. `callback.Values` holds the query and form values, and `callback.Amount` is the order total from the database. Always verify the provider's answer (signature or a call to its API) before returning `PaymentResult.Paid`.
- `IsAvailable(request)` can hide the gateway, for example for an unsupported currency. At checkout only `Amount` and `Currency` are filled in.
- `Offer(terms)` (DigiShop 2.9.6) sets conditions for one order. `terms` has the order total, the amount due, the currency and whether every product is shipped. Return a `PaymentOffer` with a `Fee`, which gets its own line in the total, or `Available: false` with a `Note` that tells the customer why. Without a note, the gateway is hidden.
- `WaitsForShop` marks a gateway that a person confirms later, such as a bank transfer. `PaidOnDelivery` marks one that is paid at the door, and changes how a new order is described to the customer.
- Other plugins can use `context.Plugins.Get<IShop>()` to read orders, mark them paid or change their status, and can listen to `OrderPlacedEvent`, `OrderPaidEvent` and `OrderStatusChangedEvent`.

`Plugins/DigiShopTestGateway` is a complete example.

## Extending checkout and orders

Other plugins can change what checkout asks and add to the order page. The types are in `DigiShop.Extensions`.

- **Checkout fields:** provide an `ICheckoutFieldSource` with `context.Plugins.Provide<ICheckoutFieldSource>(source)`. `Mode("email" | "phone" | "notes")` returns `Required`, `Optional`, `Hidden`, or `null` to keep the default. `Fields` lists extra fields (`CheckoutField`: key, label, type `text`, `number`, `email`, `tel` or `select`, required, longest answer, pattern, help, choices). DigiShop shows them, checks them, and saves the answers on the order. The Custom Checkout Fields plugin is built on this.
- **Reading answers:** `IShop.OrderFieldsAsync(orderNumber)` returns the answers by key, for example to give a game rank to the `username` typed at checkout when `OrderPaidEvent` arrives. `OrderStatusChangedEvent` fires whenever an order's status changes.
- **Order page sections:** provide an `IOrderSection`. Its `HtmlAsync(order, items)` HTML is added under the items on the customer's order page. FileStore uses it for download links. For a form, implement `PageHtmlAsync(http, order, items)` instead, which also gets the request. Set `OnTop` to show the section above the items.
- **Order emails:** provide an `IOrderMailSection`. Its `MailHtmlAsync(order, status)` HTML is added to the emails customers get when an order is placed or changes status. `IShop.MailCustomerAsync` and `MailOwnerAsync` send a separate email in the same look, and respect the shop's email settings.
- **Products:** `IShop.ProductsAsync()` lists products, and `IShop.SetShippingAsync(productId, requiresShipping)` changes whether a product needs shipping.

Themes that replace the checkout page get `extraFields`, `emailMode`, `phoneMode`, `notesMode` and `sections` (HTML from other plugins, to print inside the form) in the page data. Extra inputs are named `f-<key>`. The order page data has `fields`.

## Extending the shop front

These need DigiShop 2.9.6. The types are in `DigiShop.Extensions`, and each one is registered with `context.Plugins.Provide<…>(…)`. One object can implement several of them and only needs to be registered once. If a piece fails, DigiShop logs it and shows the page without it.

- **Product page:** an `IProductSection` returns HTML for one product. `Place` puts it in the buy box (`BuyBox`) or under the description (`Details`).
- **Product cards:** an `IProductCardSection` returns HTML for the foot of every card in the shop. Product lists aren't rendered per visitor, so set anything personal from a script.
- **Checkout:** an `ICheckoutSection` returns HTML for the contact step, inside the checkout form.
- **My account:** an `IAccountTab` adds a tab with a key, a label and an address on this site.
- **Scripts and styles:** an `IShopAssets` returns tags for the head of every shop page.
- **Pages:** `context.Plugins.Get<IShopPages>()` writes a page in the shop's look. Give `accountTab` to show it inside **My account** for signed-in customers. It also makes and checks antiforgery fields.
- **Reading the shop:** `IShop.ProductInfoAsync(ids)` returns products on sale with their price text, stock, options, specifications and rating. `CartToken`, `FindCartAsync` and `OpenCartAsync` read a cart and open it in another browser. `UnpaidOrdersAsync(gatewayId)` lists the orders of one payment method that are still waiting for payment.

- **Open prices:** an `IOpenPrices` lets the customer choose what to pay for a product. `For(productId)` returns the smallest and largest amount and the address to link to. Add it to the cart with `IShop.AddOpenPriceAsync(http, productId, amount)`. Coupons and taxes don't apply to these lines, and the product can stay switched off so it isn't listed in the shop.
- **Admin order page:** an `IAdminOrderSection` returns HTML for an order's **Details** tab.

Wishlist, Product Compare, Back In Stock and Cart Rescue are built on these.

## Paying from a balance

A plugin can let customers pay part or all of an order from a balance it keeps. Provide an `ICreditSource`:

- `OfferAsync(username, input, due)` says how much can be used, with a help text or a problem. Return `null` to hide the choice. `input` is the typed code when `NeedsCode` is true, or `1` when the box is ticked.
- `ReserveAsync(orderNumber, username, input, amount)` takes the money and returns the amount taken. Return 0 when it is no longer there, and the order is not placed. It must be safe to call twice for one order.
- `ReleaseAsync(orderNumber)` gives it back. DigiShop calls it when an order fails, is cancelled or is refunded.

`ShopOrder.Total` stays the full price. `ShopOrder.Credit` is the part paid from balances, and gateways are asked for `ShopOrder.Due()`. When balances cover everything, no gateway is used. `Ledger<T>` keeps balances as a list of changes and does the locking. Products that add money to a balance should be listed by an `ICreditProducts`, so they don't earn rewards.

An order that used a balance but stays unpaid is marked as failed after 48 hours (a shop setting), so the balance isn't locked forever. A gateway that waits for the shop, such as a bank transfer, sets `WaitsForShop` to `true` to be left alone.

Themes that replace the checkout page get `credits`, `due` and `coversAll`. Post the inputs under each credit's `name`, and add `applyCredit=1` to recalculate without ordering.

Gift Cards, Loyalty Points and Wallet are built on this.

## Working together without a reference

A plugin that should also work without DigiShop can use messages instead of its types. They need DigiShop 2.9.6 and carry plain objects that are read through JSON.

Ask DigiShop with `context.Plugins.CallAsync<T>(name, payload)`:

| Message | Payload | Answer |
| --- | --- | --- |
| `digishop.bought` | `{ username, products }` | `true` when the customer has paid for one of the products. `products` are slugs or IDs. |
| `digishop.products` | `{ products }` | A list of `{ id, name, url, price }`. |
| `digishop.orders` | `{ username }` | The customer's last 50 orders as `{ number, status, placed, url, adminUrl }`. |

DigiShop sends these to every plugin that handles them with `context.Plugins.Handle(name, …)`:

- **`digishop.accountTabs`:** answer with `{ key, label, url }` to add a tab to **My account**.
- **`site.alert`:** `{ kind, title, lines, url }`, sent for a new order (`order`), a payment (`payment`) and other shop notices (`shop`). It has no answer. Any plugin can send it too.

DigiShop also answers `site.search`. The payload is `{ query, limit }`, and the answer is `{ label, order, more, items }` with items of `{ title, url, image, detail }`, or `null` when nothing matches.

Telegram Alerts, Instant Search, Members Only and Support Tickets are built on these.

## Replacing pages in a theme

Every public page is rendered through the active theme first. If the theme (or its parent) has `templates/shop/<page>.cshtml`, that template is used instead of DigiShop's page. Pages try more than one template, most specific first; if none exists or the template fails, DigiShop's own page is shown, styled with the theme's color and font tokens.

| Address | Templates tried |
|---|---|
| `/shop` | `shop/home`, `shop/list` |
| `/shop/category/{slug}` | `shop/category`, `shop/list` |
| `/shop/search?q=` | `shop/search`, `shop/list` |
| `/shop/all` | `shop/all`, `shop/list` |
| `/shop/product/{slug}` | `shop/product` |
| `/shop/cart` | `shop/cart` |
| `/shop/checkout` | `shop/checkout` |
| `/shop/order/{number}` | `shop/order` |
| unknown product or category | `shop/notfound` |

### Data on every page

`html` (DigiShop's own markup, so a template can wrap it), `notice`, `currency`, `antiforgery` (the hidden field every form must include), `cart` (`count`, `countText`, `subtotal`, `url`, `summaryUrl`, `checkoutUrl`), `breadcrumbs`, `shopUrl`, `searchUrl` and `assetsHead` (the link and script tags for DigiShop's own stylesheet and script, for templates that reuse its markup).

### A product

Product lists (`products`, `related`, and the home sections) hold items with `id`, `name`, `url`, `image`, `brand`, `brandUrl`, `sku`, `summary`, `category`, `categoryUrl`, `price`, `regularPrice`, `onSale`, `discount` (a number), `discountText`, `saleEnds` (ISO time, empty when the sale has no end), `inStock`, `lowStock`, `stock`, `hasVariants`, `featured`, `sold`, `amount` (the plain price, for sorting in scripts), `addUrl` and `actions` (HTML buttons from other plugins, empty when there are none). DigiShop 2.9.6 adds `specs` and `variants` to list items, and `card`: DigiShop's own card as an `<li>`, with the buttons of other plugins in it. Print cards with `@Raw(…)` in a `<ul class="shop-grid">` inside an element with the class `digishop`.

Every card also holds the first four specifications (`.shop-card-specs`) and a button that adds the product to the cart without leaving the page, or one button per option (`.shop-card-add`). Both are hidden until a theme's CSS sets `display: grid` on them.

The product page adds `buySections` and `detailSections` (HTML from other plugins), `description` (HTML), `gallery` (image addresses, main image first), `images` (list: `url`, `alt`), `specs` (list: `name`, `value`), `variants` (list: `id`, `name`, `price`, `inStock`), `related` and `categoryTrail`.

### Pages

| Template | Data |
|---|---|
| `shop/home` | `deals`, `dealsEnd`, `dealsUrl`, `newest`, `newestUrl`, `bestSellers`, `bestSellersUrl`, `featured`, `allUrl` (product lists and their "see all" addresses), `categories`, `title`, `total` |
| `shop/category`, `shop/search`, `shop/all`, `shop/list` | `kind`, `title`, `description`, `category`, `categoryUrl`, `search`, `products`, `total`, `page`, `pages`, `pager`, `prevUrl`, `nextUrl`, `categories`, `subcategories`, `facets` (list: `key`, `name`, `param`, `values` with `value`, `count`, `selected`, `url`), `sorts` (list: `name`, `label`, `selected`, `url`), `active`, `filtered`, `clearUrl`, `path`, `min`, `max`, `onSaleOnly`, `inStockOnly`, `priceFloor`, `priceCeiling`, `keep` |
| `shop/product` | the product above |
| `shop/cart` | `lines` (list: `key`, `name`, `option`, `fullName`, `url`, `image`, `price`, `quantity`, `quantityField`, `max`, `total`), `coupon`, `count`, totals, `updateUrl`, `checkoutUrl` |
| `shop/checkout` | `lines`, `shippingMethods` (list: `id`, `name`, `cost`, `selected`), `gateways` (list: `id`, `name`, `description`, `fee`, `note`, `selected`), `name`, `values`, `problem`, `errorField`, `needsShipping`, `blocked`, totals, `placeUrl`, `fields` |
| `shop/order` | `number`, `status`, `statusText`, `nextText`, `failed`, `paymentMessage`, `customer`, `email`, `address`, `city`, `placed`, `progress`, `items` (list: `name`, `quantity`, `price`, `total`), `topSections` and `sections` (HTML from other plugins), totals |
| `shop/notfound` | `title`, `products` |

Categories (`categories`, `subcategories`) are a tree of `id`, `name`, `slug`, `url`, `image`, `description`, `count`, `current` and `children`. Totals are `subtotal`, `discount`, `hasDiscount`, `shipping`, `tax`, `hasTax`, `fee`, `hasFee`, `total` and `couponProblem`. Prices and totals are already formatted in the shop's currency and the visitor's language.

In a template, read values with `Model.Text("name")`, `Model.Flag("onSale")` and `Model.Items("variants")`, and a list item's values with `ThemeView.Text(item, "name")`. Forms post to the given URLs with the same field names DigiShop's own forms use: `productId`, `variantId`, `quantity`, `qty-…` (the line's `quantityField`), `coupon`, and the checkout `fields`.

### Shop data on any page

Themes can show shop data outside the shop, such as a cart count in the header or product sections on the site's home page, with `await Model.SharedAsync("key")` (SharpPress 2.9.3):

| Key | Data |
|---|---|
| `digishop.cart` | `count`, `countText`, `subtotal`, `url`, `summaryUrl`, `checkoutUrl` |
| `digishop.head` | the tags for DigiShop's and other shop plugins' styles and scripts, needed to show `card` outside the shop (2.9.6) |
| `digishop.categories` | the category tree |
| `digishop.sections` | the `shop/home` product lists, refreshed every minute |
