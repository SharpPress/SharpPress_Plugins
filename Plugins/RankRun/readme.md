# RankRun

Sell game ranks, items and perks in DigiShop. When an order is paid, RankRun sends each product's console commands to your game server through the [Pufferland API](https://pufferland.ir/docs).

## Setup

1. Install DigiShop 2.7.6 or newer, Custom Checkout Fields 1.1.0 or newer, then this plugin.
2. In your Pufferland account, create an API key under **API keys**. Give it access to your servers and the console permission (`control.console`).
3. In **Plugins → RankRun → Settings**, paste the key. Leave **API address** as it is.
4. Open **Rank deliveries** and press **Test connection**. Your servers should be listed.

## Selling a rank

Open a product in DigiShop and go to its **RankRun** tab:

- **Game server:** the server the commands run on, picked from your Pufferland servers.
- **Commands when paid:** one console command per line, for example `lp user {player} parent add vip`. A leading `/` is removed, and lines starting with `#` are skipped.
- **Commands on refund or cancel:** run when a paid order is refunded or cancelled.
- **Rank length (days):** 0 means forever. Otherwise **Commands when it ends** run that many days after delivery.

Placeholders: `{player}` is the name typed at checkout, `{order}` the order number, `{product}` the product name and `{quantity}` how many were bought. Commands run once for each unit bought. A product with empty commands is sold normally.

## The player field

RankRun adds a required **Minecraft username** field (key `player`, 3 to 16 letters, digits or `_`) through Custom Checkout Fields. It's asked only when the cart has a product with RankRun commands, and that product list is kept up to date when you save products. You can change its label, help text and pattern in **Checkout fields**.

For safety, RankRun only sends commands for player names made of letters, digits, `_`, `.` and `-` (up to 32 characters), whatever the field allows. Any other name fails the delivery without sending anything, so a buyer can't add extra commands through their name.

## Delivery and retries

Commands are sent as soon as the order is paid. If the server is offline or Pufferland can't be reached, RankRun tries again every minute for 24 hours, carrying on from the first command that wasn't sent. A wrong key, a missing server or a refused command fails right away.

**Rank deliveries** lists waiting, failed and all deliveries, with the commands, progress and Pufferland's last error. **Run again** resends the commands that weren't sent yet, and **Cancel** stops a delivery. The buyer's order page shows whether their purchase was delivered, and until when a timed rank lasts.
