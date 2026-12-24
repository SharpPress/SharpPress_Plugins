# Card To Card

Adds a card to card transfer to the DigiShop checkout. The customer moves the money to your card and uploads the receipt, and you confirm it.

## Setup

1. Install DigiShop 2.9.6 or newer, then this plugin.
2. Enter your card number and the name on the card. The method appears at checkout once the number is valid.

You can also add your bank, an account number (IBAN), a note, and a time limit for sending the receipt.

## How it works

- After ordering, the customer sees the amount and your card on the order page and in the email. They upload a picture of the receipt there, with the last 4 digits of their card and the tracking number if they like.
- You get an email, and the receipt appears under **Card transfers** in the admin menu.
- **Confirm payment** marks the order as paid. **Reject** sends the customer your reason, and they can upload another receipt, up to 5 per order.
- With a time limit, orders without a receipt are closed and their stock comes back. An order whose receipt is waiting for you is never closed.

A receipt is only a picture and can be faked. Always check your bank account before you confirm.

Receipts are kept in the plugin's private data folder and only admins can open them.
