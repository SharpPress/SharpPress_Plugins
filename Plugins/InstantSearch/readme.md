# Instant Search

Shows results under the search box while a visitor types: posts, pages and, with DigiShop 2.9.6, products.

Install it and it works. There is nothing to set up, and themes don't need any changes.

## What it does

- Adds results to every search box that leads to the site's search page or the shop's search page.
- Themes that only have a search icon get a search window. You can turn this off, and the icon opens the search page again.
- Works with the keyboard and with screen readers, in both writing directions.
- Persian spelling differences don't matter: Arabic and Persian forms of letters, half spaces and digits all match.
- Without JavaScript, the search box works as before.

## Privacy

- For password-protected posts, only the title can be found.
- With Members Only, locked text can't be found either.

## Settings

Choose how many results each group shows, and whether to search posts, pages and products.

## For plugin authors

Answer the `site.search` message to add your own group of results:

```csharp
context.Plugins.Handle("site.search", async payload => new
{
    label = "Recipes",
    order = 40,
    more = "/recipes?q=...",
    items = new[] { new { title = "Apple pie", url = "/recipes/apple-pie", image = "", detail = "40 minutes" } }
});
```

The payload has `query` and `limit`. Return `null` when nothing matches.
