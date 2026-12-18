# Zibal Gateway

Takes card payments in DigiShop through [Zibal](https://zibal.ir).

## Setup

1. Install DigiShop, then this plugin.
2. In **Plugins → Zibal Gateway → Settings**, enter the merchant code of your gateway from the Zibal panel.
3. The website registered for the gateway in Zibal must be this site, or Zibal refuses the payment.
4. DigiShop's currency must be Rial or Toman. Toman prices are sent to Zibal as Rial (× 10). Zibal's minimum is 1,000 Rial, so the gateway is hidden for smaller orders.

## Sandbox

Turn on **Sandbox mode** to use Zibal's test merchant (`zibal`) on the normal gateway address. No money moves and no merchant code is needed. The gateway shows as "Zibal (sandbox, no real money)" at checkout. Turn it off before the shop goes live.

## How a payment is checked

The shopper is sent to `https://gateway.zibal.ir/start/{trackId}` and comes back with `trackId`, `success`, `status` and `orderId`. When `success` is `1`, the plugin calls Zibal's verify service. The order is marked paid only when verify answers `100` and the amount and order number it returns match the order. The `refNumber` is saved as the transaction ID. An answer of `201` means the payment was already confirmed earlier, so it is not counted again.
