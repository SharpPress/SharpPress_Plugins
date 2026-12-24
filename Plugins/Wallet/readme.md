# Wallet

Gives every DigiShop customer a balance in your shop. They top it up, pay with it, and can get refunds into it.

## Setup

1. Install DigiShop 2.9.6 or newer, then this plugin.
2. To sell top-ups, make a product, open its **Wallet** tab and tick **This product tops up the wallet**. Use options for different amounts.

The amounts then appear as buttons on the customer's **Wallet** tab in **My account**.

## How it works

- A top-up is added when its order is paid, and removed if that order is cancelled or refunded. It adds what was paid for it, after coupons.
- Customers tick **Pay from my wallet** at checkout. The wallet can cover part of the order, and the rest is paid with any gateway.
- If an order fails, is cancelled or is refunded, the wallet money used on it comes back by itself.
- A guest who buys a top-up is asked to sign in and add the order to their account.

**Wallets** in the admin menu shows every balance and its full history, and lets you add or remove money with a note.

## Settings

- **Put refunds into the wallet:** off by default. When on, marking a paid order as refunded puts the part paid by card into the customer's wallet.

A customer who spends a top-up that is refunded later can have a balance below zero. Deleting a user also deletes their wallet, so check the balance first.
