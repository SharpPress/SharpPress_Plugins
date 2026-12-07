# Forest

A calm green theme built on the SharpPress default theme.

- Child of `default`: only the layout and colors change, everything else comes from the default theme.
- Settings: accent color, background color, an optional banner and its text.
- Text is translatable: add `lang/<language>.json` next to `lang/en.json`.

`theme/` holds the source. `forest.zip` is the package the theme store installs; rebuild it from the contents of `theme/` (with `theme.json` at the top of the zip) and update `Sha256` in `themes.json`.
