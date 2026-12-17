# Studio

A portfolio theme for SharpPress, for designers, photographers and small agencies. Built as a child of the default theme, so menus, archives, search, SEO data, right-to-left languages and dark mode all come from there.

Requires SharpPress 3.17.12 or newer.

## Home page

Set up in **Appearance > Customize > Home page**:

- **Introduction**: a large heading and text (the site name and description when left empty), an "Available for new projects" badge and a contact button.
- **Selected work**: posts from the categories you tick, shown as a picture grid. With no categories ticked, posts that have a picture are shown.
- **Services**: one per line, shown as a numbered list.
- **Journal**: recent posts that are not projects.
- **Contact section**: a closing call to action. Turn the contact buttons off to hide it.

The layout follows the width of the content area, so it fits with or without the sidebar and on phones.

## Files

- `theme/` holds the source: `theme.json`, `assets/studio.css`, `templates/home.cshtml` and `lang/`.
- `studio.zip` is the package the theme store installs. Rebuild it from the contents of `theme/` (with `theme.json` at the top of the zip) and update `Version`, `MinVersion` and `Sha256` in `themes.json`.
