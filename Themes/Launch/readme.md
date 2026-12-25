# Launch

A theme for an app or an online service, for SharpPress. The home page is one long page: a headline with a large screenshot, features, a short tour, price plans, questions and what's new. Built as a child of the default theme, so menus, search, SEO data, right-to-left languages and dark mode come from there.

Requires SharpPress 3.25.17 or newer. Works well with **Support Tickets** (adds a link under the questions) and **Form Builder**.

## Filling the home page

Everything is in **Appearance > Customize**. A part you leave empty is not shown.

- **Features**: one per line, `Title | text`.
- **Tour**: up to three steps, each with a title, a text and a screenshot.
- **Plans**: up to four, one per line. Start a line with `*` to recommend that plan.

  ```
  Start | Free | forever | /register | 10 invoices a month; one user
  *Business | $19 | a month | /register | Unlimited invoices; 5 users
  ```

- **Questions**: one per line, `Question | answer`.
- **What's new**: the latest posts, or only posts from the categories you choose.

The header and the opening share one main button. Leave its address empty to hide it. Link to the prices from a menu with `/#prices`.

## Files

- `theme/` holds the source.
- `launch.zip` is the package the theme store installs. Rebuild it from the contents of `theme/`, with `theme.json` at the top of the zip.
