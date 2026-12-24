# Cart Rescue

Sends one reminder email to DigiShop shoppers who left at checkout. The email lists the cart and has a link that brings it back, on any device.

## Setup

1. Install DigiShop 2.9.6 or newer, then this plugin.
2. Make sure the site can send email under **Settings → Email**.
3. Optional: make a coupon in **Shop setup** and enter its code in the plugin's settings.

## Settings

- **Hours before the reminder:** default 4, counted from the last change to the cart.
- **Ask the shopper first:** on by default. Checkout shows a box, and only shoppers who tick it get a reminder. When it is off, everyone who types an email at checkout gets one, and checkout tells them so. Many countries require asking first, so check your local rules before turning it off.
- **Coupon code in the reminder:** applied to the cart when the shopper opens the link.

## How it works

- The shopper's email is saved while they fill in the checkout form. This needs JavaScript.
- An order placed with the same email cancels the reminder, and so does emptying the cart.
- Each cart gets one reminder, and one address gets at most one in 14 days.
- **Cart rescue** in the admin menu shows how many reminders were sent, how many carts were opened again, and the revenue from orders that were placed after opening the link and then paid.

## Privacy

Every reminder has a **Never send me reminders** link. It deletes the saved data and keeps only a one-way hash of the address, so the address is never emailed again. Unsent entries are deleted after 7 days and sent ones after 90 days.
