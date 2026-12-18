# SMS.ir Notifications

Texts DigiShop customers when they place an order and when its status changes, and alerts the shop owner about new orders, through [SMS.ir](https://sms.ir).

## Setup

1. Install DigiShop 2.5.6 or newer, then this plugin.
2. In the SMS.ir panel, create an API key and approve the templates below.
3. In **Plugins → SMS.ir Notifications → Settings**, paste the API key and the template IDs.

## Templates

Texts are sent with SMS.ir's template service (`send/verify`), so no sending line is needed.

- **Customer template:** uses `#ORDER#` (order number), `#STATUS#` (the status in the site's language) and `#NAME#` (customer name).
- **Owner template:** uses `#ORDER#`, `#AMOUNT#` (order total) and `#NAME#`.

SMS.ir allows at most 25 characters for each value, so longer names are cut. A template ID of 0 turns that text off.

## When texts are sent

- An order is placed: the customer, and the owner if an owner mobile and template are set.
- An order is paid, fails, or you change its status in the orders page: the customer.

The customer's number comes from the phone field of the order. Iranian mobile numbers are accepted with `0`, `+98` or `0098` in front and with Persian digits. Other numbers are skipped. A text that SMS.ir refuses is written to the site log with SMS.ir's error.

## Testing

Paste a sandbox API key from the SMS.ir panel to test without paying for texts.
