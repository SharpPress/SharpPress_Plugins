# ParsPal Gateway

Takes card payments in DigiShop through [ParsPal](https://parspal.com) (API v1).

## Setup

1. Install DigiShop, then this plugin.
2. In **Plugins → ParsPal Gateway → Settings**, paste the API key of your gateway from the ParsPal panel.
3. The domain registered for the gateway in ParsPal must be this site, or ParsPal refuses the payment.
4. DigiShop's currency must be Rial or Toman. Amounts are sent as Rial with `currency: IRR`, and Toman prices are multiplied by 10. ParsPal's minimum is 100,000 Rial, so the gateway is hidden for smaller orders.
5. ParsPal posts the shopper back to the shop. Make sure the site address doesn't redirect, for example from the address without `www` to the one with it, or the posted payment details are lost.

## Sandbox

Turn on **Sandbox mode** to send payments to `sandbox.api.parspal.com` with ParsPal's public test key. No money moves and no API key is needed. The gateway shows as "ParsPal (sandbox, no real money)" at checkout. Turn it off before the shop goes live.

## How a payment is checked

When a payment starts, the plugin remembers the `payment_id` ParsPal gave for the order. The shopper is sent to the `link` that ParsPal returns, then posted back with `status` and `receipt_number`. When `status` is `100`, the plugin calls ParsPal's verify service with the order total. The order is marked paid only when verify answers `SUCCESSFUL` for the payment started for this order, and the receipt number is saved as the transaction ID. A receipt from a different payment is refused. If verify answers `VERIFIED` (already confirmed), the plugin asks ParsPal's inquiry service about this order's payment and counts it when it is paid.

## Payments that are left pending

If ParsPal can't be reached when the shopper comes back, or the shopper never comes back, the order stays pending. Every 5 minutes the plugin asks ParsPal's inquiry service about orders that have been pending for at least 2 minutes. It verifies the payment and marks the order paid as soon as ParsPal shows it as paid. An order that still isn't paid after 2 hours is marked failed. Each step is written to the site log.
