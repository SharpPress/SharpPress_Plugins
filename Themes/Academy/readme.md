# Academy

A theme for schools and teachers, for SharpPress. Post categories become courses, and their posts become numbered lessons. Built as a child of the default theme, so menus, search, SEO data, right-to-left languages and dark mode come from there.

Requires SharpPress 3.25.17 or newer. Works well with **Members Only** (lessons for signed-in users or buyers), **DigiShop** (sell courses) and **Replies** (questions under a lesson).

## Making a course

1. Create a post category. Its name and description are the course's name and description.
2. Write the lessons as posts in that category. They are ordered by publish date, oldest first, so change a post's date to move it.
3. Tick the category in **Appearance > Customize > Courses**.

The first lesson picture becomes the course's cover. Categories that are not ticked stay ordinary blog categories.

## For students

- Each lesson shows the whole course beside it, with links to the previous and next lesson.
- "Mark as finished" ticks a lesson off. The course then shows how far they are, and its button continues at the first unfinished lesson.
- Progress is saved in the student's browser, not in their account, so it does not follow them to another device.

## Home page

A headline with highlighted words (put `*stars*` around them), a search box, the courses, the teachers (one per line, `Name | subject | a few words`, with photos for the first four), the newest DigiShop products and the latest posts that are not lessons.

## Files

- `theme/` holds the source.
- `academy.zip` is the package the theme store installs. Rebuild it from the contents of `theme/`, with `theme.json` at the top of the zip.
