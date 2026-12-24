# Members Only

Locks posts, pages, or parts of them for signed-in users, chosen roles, or buyers of a DigiShop product.

## Lock a whole post

Open the post in the editor and use the fields at the bottom:

- **Only signed-in users can read this**
- **Only these roles can read this:** `User`, `Moderator`, `Support` or `Admin`.
- **Only buyers of these products can read this:** the product's address or ID. Needs DigiShop 2.9.6.

When both roles and products are set, either one opens the post. Admins and the post's author can always read it.

## Lock a part

Put the part between `[members]` and `[/members]`:

```
Everyone sees this.
[members]Only signed-in users see this.[/members]
[members role="Support"]Only the support team sees this.[/members]
[members product="photo-course"]Only buyers of the photo course see this.[/members]
```

If the closing tag or a role name is wrong, the text stays locked.

## What visitors see

The title, the excerpt and the featured image stay public, so don't put anything secret there. In place of the locked text they see a message with a sign-in button, and links to the products that open it.

A purchase counts once the order is paid. The customer has to be signed in when ordering, or add the order to their account afterwards.

## Limits

- Locked text is never sent to the browser, the public posts API or Instant Search. The site's own search page can still list a locked post when a word inside it matches, but it never shows the text.
- Files and pictures have their own addresses. Someone who has the address can open them. Use FileStore to protect files.
- If you turn this plugin off, locked posts become public.
