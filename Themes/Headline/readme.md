# Headline

A news and magazine theme for SharpPress: serif headlines, thin rules and one accent color. Built as a child of the default theme, so menus, archives, search, SEO data, right-to-left languages and dark mode all come from there.

Requires SharpPress 3.17.12 or newer.

## Home page

- **Lead block**: the newest story large, the next two beside it, and a Latest list of headlines. Turn it off in **Appearance > Customize > Home page**, and choose how many headlines the Latest list shows.
- **Category columns**: tick up to four categories; each column shows its newest story with a picture and three more headlines.
- **More stories**: the remaining posts as a list with a small picture, with page numbers.

The layout follows the width of the content area, so it fits with or without the sidebar and on phones.

## Files

- `theme/` holds the source: `theme.json`, `assets/headline.css`, `templates/home.cshtml` and `lang/`.
- `headline.zip` is the package the theme store installs. Rebuild it from the contents of `theme/` (with `theme.json` at the top of the zip) and update `Version`, `MinVersion` and `Sha256` in `themes.json`.
