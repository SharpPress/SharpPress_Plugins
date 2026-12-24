# Gift Cards

Sell gift cards in DigiShop. Each card is a code with a balance that pays for all or part of an order.

## Setup

1. Install DigiShop 2.9.6 or newer, then this plugin.
2. Make a product, open its **Gift card** tab and tick **This product is a gift card**. Use options for different amounts, for example 100,000 and 200,000.

You can also make a card by hand under **Gift cards**, for example as a present or an apology.

## How it works

- When the order is paid, one code is made for each card bought. The buyer gets the codes by email and on the order page.
- A card is worth what was paid for it. If a coupon took 20% off, the card is worth 20% less.
- At checkout, the code covers as much of the order as it can. The rest is paid with any gateway, and what is left on the card stays for next time.
- If that order fails, is cancelled or is refunded, the balance goes back to the card by itself.
- If the order that bought the card is cancelled or refunded, the card is turned off and its value is removed.

One order can use one gift card, together with other balances such as Wallet or Loyalty Points.
