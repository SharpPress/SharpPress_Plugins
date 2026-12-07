# DigiShop

A complete shop for SharpPress 2.5.3 or newer: products with variants and stock, categories, a cart, checkout, orders, coupons, shipping methods, tax rates and payment gateways supplied by other plugins.

## Pages

| Address | Page |
|---|---|
| `/shop` | Product list with categories, search and pages |
| `/shop/product/{slug}` | Product page |
| `/shop/cart` | Cart and coupon code |
| `/shop/checkout` | Contact, address, shipping and payment |
| `/shop/order/{number}?key=…` | Order status, reachable only with the order's private key |
| `/admin/shop/products`, `/admin/shop/orders`, `/admin/shop/setup` | Admin pages |

The shop settings (currency, country, low-stock warning, backorders, products per page) are under **Plugins → Shop Settings**, and the currency and country are asked for in the setup step after installing.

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
[assembly: PluginDependency("DigiShop", MinVersion = "1.0.0")]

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
- `IsAvailable(request)` can hide the gateway, for example for an unsupported currency.
- Other plugins can use `context.Plugins.Get<IShop>()` to read orders, mark them paid or change their status, and can listen to `OrderPlacedEvent` and `OrderPaidEvent`.

`Plugins/DigiShopTestGateway` is a complete example.

## Replacing pages in a theme

Every public page is rendered through the active theme first. If the theme (or its parent) has `templates/shop/<page>.cshtml`, that template is used instead of DigiShop's page. If it fails, DigiShop's own page is shown.

| Template | Data |
|---|---|
| `shop/list` | `products` (list), `categories` (list: `name`, `url`, `current`), `category`, `search`, `page`, `pages`, `cartCount` |
| `shop/product` | `id`, `name`, `url`, `image`, `sku`, `summary`, `description` (HTML), `price`, `regularPrice`, `onSale`, `inStock`, `variants` (list: `id`, `name`, `price`, `inStock`), `addUrl` |
| `shop/cart` | `lines` (list: `name`, `url`, `image`, `price`, `quantity`, `quantityField`, `total`), `coupon`, `count`, totals, `updateUrl`, `checkoutUrl` |
| `shop/checkout` | `lines`, `shippingMethods` (list: `id`, `name`, `cost`), `gateways` (list: `id`, `name`, `description`), `country`, `name`, `needsShipping`, totals, `placeUrl`, `countryUrl`, `fields` |
| `shop/order` | `number`, `status`, `statusText`, `failed`, `paymentMessage`, `customer`, `email`, `placed`, `items` (list: `name`, `quantity`, `price`, `total`), totals |
| `shop/notfound` | `title` |

Totals are `subtotal`, `discount`, `hasDiscount`, `shipping`, `tax`, `hasTax`, `total` and `couponProblem`, already formatted in the shop's currency and the visitor's language. Every page also gets `html` (DigiShop's own markup, so a template can wrap it), `notice`, `currency` and `antiforgery` (the hidden field every form must include).

In a template, read values with `Model.Text("name")`, `Model.Flag("onSale")` and `Model.Items("variants")`, and a list item's values with `ThemeView.Text(item, "name")`. Forms post to the given URLs with the same field names DigiShop's own forms use: `productId`, `variantId`, `quantity`, `qty-…` (the line's `quantityField`), `coupon`, and the checkout `fields`. The Forest theme has a complete product page in `templates/shop/product.cshtml`.
