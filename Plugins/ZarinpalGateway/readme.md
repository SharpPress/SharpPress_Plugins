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

The shopper is sent to Zarinpal's StartPay page and comes back with `Authority` and `Status`. When `Status` is `OK`, the plugin calls Zarinpal's verify service with the order total. The order is marked paid only when verify answers `100`, and the `ref_id` is saved as the transaction ID. An answer of `101` means the payment was already confirmed earlier, for example for another order, so it is not counted again.
