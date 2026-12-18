# Zarinpal Gateway

Takes card payments in DigiShop through [Zarinpal](https://www.zarinpal.com) (REST API v4).

## Setup

1. Install DigiShop, then this plugin.
2. In **Plugins → Zarinpal Gateway → Settings**, paste the merchant ID from your Zarinpal panel.
3. The site address registered for the merchant in Zarinpal must be this site's address, or Zarinpal refuses the payment.
4. DigiShop's currency must be Rial or Toman. Toman prices are sent to Zarinpal as Rial (× 10).

## Sandbox

Turn on **Sandbox mode** to send payments to `sandbox.zarinpal.com`. No money moves and no merchant ID is needed. The gateway shows as "Zarinpal (sandbox, no real money)" at checkout. Turn it off before the shop goes live.

## How a payment is checked

When a payment starts, the plugin remembers the `Authority` Zarinpal gave for the order. The shopper is sent to Zarinpal's StartPay page and comes back with `Authority` and `Status`. A return with a different `Authority` than the one remembered for that order is refused. When `Status` is `OK`, the plugin calls Zarinpal's verify service with the order total. The order is marked paid when verify answers `100`, or `101` (already confirmed) for the payment started for this order, and the `ref_id` is saved as the transaction ID.

## Payments that are left pending

If Zarinpal can't be reached when the shopper comes back, or the shopper never comes back, the order stays pending. Every 5 minutes the plugin checks orders that have been pending for at least 2 minutes by calling verify again. It marks them paid as soon as Zarinpal confirms the payment. An order that still isn't paid after 2 hours is marked failed. Each step is written to the site log.
