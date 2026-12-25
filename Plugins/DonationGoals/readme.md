# Donation Goals

Collect money towards a goal, show how close you are, and thank the people who helped. Needs DigiShop 2.9.6.

## Setting up

1. Open **Donations** in the admin menu and create a goal: a title, an address, a goal amount, and up to 8 suggested amounts.
2. Share its page, `/donate/<address>`. All open goals are listed at `/donate`.

Leave the goal amount empty to collect without a progress bar. A goal can have a smallest donation and a last day.

## Donating

Donors pick an amount or type their own, then pay on DigiShop's checkout with any payment method you have turned on. They can write a name and a message for the supporters list. Without a name they are shown as anonymous.

A donation counts once its order is paid. If the order is later cancelled or refunded, it is taken off the total. Coupons, taxes and loyalty points don't apply to donations.

## Showing goals elsewhere

Put these in any post or page:

- `[donation-goal goal="new-server"]` shows one goal with its bar and a button.
- `[top-supporters goal="new-server" limit="10"]` lists the people who gave the most. Leave `goal` out to count every goal.

Themes can read the open goals and the top 5 supporters as `donationgoals` (`url`, `goals`, `supporters`).

## Managing donations

Open a goal to see its donations, hide a name and message, or add a donation that reached you another way, such as cash.

Each goal keeps a product in DigiShop that is switched off, so it isn't listed in the shop. Leave that product in place. Deleting a user removes their name and messages from the lists.
