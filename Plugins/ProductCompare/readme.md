# Product Compare

Lets shoppers put up to 4 DigiShop products side by side.

## Setup

Install DigiShop 2.9.6 or newer, then this plugin. There is nothing to set up.

## What shoppers get

- A **Compare** button on every product card in the shop and on the product page.
- A floating **Compare** link that shows how many products are chosen.
- `/shop/compare`: a table with price, availability, brand, category, rating, options and every specification you entered in DigiShop. **Show only differences** hides rows that are the same for every product.
- **Link to this comparison** gives an address that shows the same products to anyone.

Specifications with the same name are put in the same row, so use the same names across products, for example always "Battery" and not sometimes "Battery life".

## Data

The chosen products are kept in a cookie on the visitor's device (`digishop_compare`, 30 days). Nothing is stored on the server.

## Themes

The button is part of the `actions` value of every product in DigiShop's theme data.
