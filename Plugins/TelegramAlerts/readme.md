# Telegram Alerts

Sends a Telegram message when something needs your attention.

## Alerts

| Alert | Comes from |
|---|---|
| New orders, payments, return requests, card transfer receipts | DigiShop 2.9.6 |
| Contact messages | AskUs 1.0.3 |
| Bookings and cancellations | Bookings 1.0.3 |
| Comments | Replies 1.0.3 |
| Support tickets and replies | Support Tickets |
| New topics, reports, and posts to approve | Forum |
| Filled-in forms | Form Builder |

None of these plugins is required. You get alerts from the ones you use, and can turn each kind off in the settings.

## Setup

1. In Telegram, open **@BotFather**, send `/newbot` and copy the token into the settings.
2. Send a message to your bot, or add it to a group and write there.
3. Open **Telegram Alerts** in the admin menu, press **Find chat ID**, copy the number into the settings and send a test.

## If your server can't reach Telegram

Some networks block Telegram. Enter the https address of your own proxy for `api.telegram.org` under **API address**. The proxy sees the bot token and every message, so only use one you run or trust.

## Good to know

- Alerts are sent in the background, so visitors never wait for Telegram.
- If sending fails, it is tried again for about 7 hours. The Telegram Alerts page lists what was sent and what failed.
- Messages contain what the visitor typed, such as a name, phone number or email. Only add chats whose members may see that.

## For plugin authors

Any plugin can send an alert without depending on this one:

```csharp
await context.Plugins.BroadcastAsync("site.alert", new
{
    kind = "stock",
    title = "Low stock",
    lines = new[] { "Blue shirt", "2 left" },
    url = "https://example.com/admin/shop/products"
});
```
