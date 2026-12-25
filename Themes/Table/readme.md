# Table

A theme for restaurants and cafés, for SharpPress: the menu with prices, photos, opening hours, the address and a button to book a table. Built as a child of the default theme, so menus, search, SEO data, right-to-left languages and dark mode come from there.

Requires SharpPress 3.25.17 or newer. Works well with **Bookings** 1.0.3 (booking button and opening hours) and **DigiShop** 2.9.6 (order online).

## The menu

Write it in **Appearance > Customize > Menu**. A line that starts with `#` opens a section; every other line is a dish. The price and the description are optional.

```
# Starters
Barley soup | $6 | Carrot and fresh cream
Season salad | $5
# Main dishes
Roasted tomato pasta | $13 | Basil, garlic and cheese
```

Leave the menu empty to list your DigiShop products instead, one section per category. Each dish then links to its product page.

## The rest of the home page

- **Opening**: a large photo, a headline and the booking button. With Bookings on, it also says whether you are open right now.
- **Photos**: up to five.
- **About the place**: a headline and a text.
- **Hours and address**: hours come from Bookings, or from your own lines, `Days | hours`. The phone number can be tapped to call.
- **News**: the latest posts.

A part you leave empty is not shown. Without Bookings, fill in the booking address to show the button. Link to the menu from anywhere with `/#menu`.

## Files

- `theme/` holds the source.
- `table.zip` is the package the theme store installs. Rebuild it from the contents of `theme/`, with `theme.json` at the top of the zip.
