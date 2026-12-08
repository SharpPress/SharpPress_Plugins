# Forest

A calm and warm "woodland journal" theme for SharpPress: cream paper, pine green headings and buttons, terracotta links, and Fraunces serif headings. Built as a child of the default theme, so menus, archives, search, SEO data, right-to-left languages and dark mode all come from there.

Requires SharpPress 2.8.3 or newer.

## Home page

Three sections, each switched on in **Appearance > Customize > Home page**:

- **Welcome section**: heading, short text, up to two buttons and an optional photo. Empty fields fall back to the site name and description.
- **Category sections**: tick up to three categories; each shows its latest three posts and a "See all" link.
- **Editorial list**: the latest posts as a magazine list with the image beside the text, with page numbers. Turn on "Use the editorial list on category, tag and search pages too" to use it on archives as well.

With all three off, the home page looks like the default theme's.

## Settings

Main color (headings and buttons), accent color (links and labels), background, text, corner roundness, the banner above the header, and every default theme setting (logo, menus, sidebar, posts per page and more). The optional setup after activating asks for the welcome heading, text and categories.

## Files

- `theme/` holds the source: `theme.json`, `assets/forest.css`, `assets/fonts` (Fraunces, SIL Open Font License 1.1, license text included), `templates/home.cshtml`, the `partials/forest-*` pieces, `partials/post-list.cshtml` and `partials/announcement.cshtml`, and `lang/`.
- `forest.zip` is the package the theme store installs. Rebuild it from the contents of `theme/` (with `theme.json` at the top of the zip) and update `Version`, `MinVersion` and `Sha256` in `themes.json`.
