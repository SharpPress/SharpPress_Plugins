# Arcade

A theme for clans and game servers, for SharpPress: dark by default, with stepped pixel corners, server addresses that copy with one click, news and the latest forum topics. Built as a child of the default theme, so menus, search, SEO data and right-to-left languages come from there.

Requires SharpPress 3.25.17 or newer. Works well with **Forum**, **Donation Goals** and **DigiShop** 2.9.6.

## Home page

- **Opening**: a headline over a wide picture, with links to your Discord, Telegram and so on (one per line, `Name | address`).
- **Servers**: one per line, `Name | address | detail`, for example `Survival | play.example.com | Version 1.21`. The theme shows what you write; it does not check whether a server is online.
- **News**: the latest posts, or only the categories you choose.
- **Forum**: the latest topics that everyone can read.
- **Donation goal**: the first open goal with its progress, and the top supporters.
- **Shop**: featured and new products.

The forum, donation and shop parts appear when their plugin is on, and each has a switch in **Appearance > Customize**. Without a menu of its own the header links to the forum and the shop.

## Look

Choose dark, light, or the visitor's device. Visitors can still change it with the button in the header.

## Files

- `theme/` holds the source.
- `arcade.zip` is the package the theme store installs. Rebuild it from the contents of `theme/`, with `theme.json` at the top of the zip.
