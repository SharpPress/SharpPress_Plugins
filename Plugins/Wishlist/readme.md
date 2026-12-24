# Wishlist

Adds a heart button to DigiShop products so shoppers can save them for later.

## Setup

Install DigiShop 2.9.6 or newer, then this plugin. There is nothing to set up.

## What shoppers get

- A heart button on every product card in the shop and on the product page.
- Their list at `/shop/wishlist`, with prices, stock and an **Add to cart** button. Signed-in customers also find it as a tab in **My account**.
- Visitors don't need an account. When they sign in, the list they made as a visitor joins their account's list.
- **Make a link** creates a private link to the list. It never shows the owner's name, and **Stop sharing** turns it off.

## For the shop owner

The dashboard shows the five products saved by the most people.

## Data

A visitor's list is tied to a random cookie (`digishop_wishlist`) and its items are deleted after 180 days. An account's list is deleted together with the account. Each list holds up to 200 products.

## Themes

The heart is part of the `actions` value of every product in DigiShop's theme data. A theme that draws its own product cards can print `actions` to show it.
