# Custom Checkout Fields

Choose what DigiShop asks for at checkout, and add your own fields.

## Setup

1. Install DigiShop 2.6.6 or newer, then this plugin.
2. Open **Checkout fields** in the admin menu.

## Standard fields

Email and phone can each be **Required**, **Optional** or **Hidden**. Order notes can be **Optional** or **Hidden**. The name is always asked, and the address only when the cart has something to ship.

When email is hidden, the order has no email, so DigiShop sends no order emails to the customer. Owner emails still go out.

## Your fields

Each field has:

- **Label:** what the customer sees.
- **Key:** a fixed name such as `username` that other plugins use to read the answer. It can't be changed after the field is made.
- **Type:** text, number, email, phone or a list of choices.
- **Required**, **Longest answer**, an optional **Pattern** (a regular expression the whole answer must match) and **Help text**.

A field that is turned off stays in the list but isn't shown at checkout. Up to 20 fields can be added. Answers are saved on the order and shown on the customer's order page and on the order in the admin.

Example for selling game ranks: label `Minecraft username`, key `username`, required, longest answer 16, pattern `[A-Za-z0-9_]{3,16}`.

## Reading answers from another plugin

The answers belong to DigiShop, so any plugin can read them without depending on this one:

```csharp
context.Events.On<DigiShop.OrderPaidEvent>(async paid =>
{
    var shop = context.Plugins.Get<DigiShop.Payments.IShop>();
    var fields = await shop!.OrderFieldsAsync(paid.Number);
    if (fields.TryGetValue("username", out var player))
    {
        // give the rank to player
    }
});
```

`OrderFieldsAsync` returns the answers by key. `OrderStatusChangedEvent` can be used the same way, for example to take a rank back when an order is refunded.

A plugin can also add its own checkout fields by providing `DigiShop.Extensions.ICheckoutFieldSource`.
