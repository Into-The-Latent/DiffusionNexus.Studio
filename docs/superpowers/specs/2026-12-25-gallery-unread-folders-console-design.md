# Gallery: unreadable folders as one line, their names in the Console; the footer's counts as badges (#107)

Status: approved by the owner on 2026-12-25, from a mockup (variant A, indicator 2).

## Why

When gallery folders cannot be read, the Gallery writes every path into a yellow note above the toolbar. With the owner's 13
folders that is five lines, and it pushes the toolbar and the pictures down. The owner: "it's cluttering the view", and "any
errors should show up in the console. The console should have an indicator if any errors show up."

Today the Console has the names only inside the details of an Info line ("Looking at the gallery folders: done …"), so the footer
counts nothing for it. The footer does count warnings and errors since #99, but as plain coloured text, which the owner had not
noticed.

## Goals

- The Gallery's note is one line whatever the number of folders, and holds no path.
- The page still says that pictures are missing, and one real button leads to where the folders are listed and can be removed.
- The Console has a warning of its own with the paths, and the footer shows it.
- The footer's counts cannot be overlooked.

## Not goals

- The Gallery's other notes. They stay as they are.
- The app's other "Open Settings" text buttons.
- What the Console shows in SFW mode: details stay hidden on screen there (the owner, 2026-12-23).

## What would make it a failure

- Pictures missing from the Gallery without a word on the page (a drive that dropped out).
- A warning per look: the Gallery looks at its folders every time the window gets the focus, so the Console would fill and the
  footer's count would climb by itself.
- A path in a message: paths are details (the log's rule), or SFW mode shows them.

## Approaches

1. **A: one short line with a button, names in the Console (chosen).** The page keeps the fact, loses the list. The button opens
   Settings at "Gallery folders", which shows the folders in both content modes, marks the dead ones and has "Remove the folders
   that no longer exist".
2. **The same line with a button that opens the Console.** Closest to the owner's first words. Not chosen: in SFW mode the
   Console shows the warning without its details, so the button would lead to a line that does not say which folders.
3. **B: nothing on the page.** The cleanest view. Not chosen: a folder that dropped out would take its pictures away silently,
   with the footer as the only hint.

For the footer: **filled badges (chosen)** against the coloured text of today. The owner asked for an indicator that already
existed, so it is too quiet.

## The design

**The Gallery page** (`GalleryPage.razor`, the fragment `Notes`)

- The note `p.ga-missing` reads "13 of your gallery folders could not be read right now." and nothing more. When it shows is
  unchanged: the list is ready and at least one folder was not reachable.
- Inside it a real button `button.ga-folders`, "Gallery folders…", with the look of the buttons that already stand beside a
  sentence there ("Show them"). It opens `settings#gf-heading`, the heading of the Settings section "Gallery folders".
- The note about folders *inside* a gallery folder (`p.ga-not-read`) is unchanged: it is one line and never held a path.

**The Console** (`GalleryList`)

- After a look that worked, one Warning when what could not be read is different from what was said last:
  "13 gallery folders could not be read." and, when there are any, "2 folders inside the gallery folders could not be read.",
  both sentences in one line. The details are the paths of the gallery folders, one per line.
- "Different" is the set of paths without regard to case or order, and the number of folders inside.
- When nothing is unreadable any more after a warning, one Info: "Every gallery folder can be read now." It says "now", not
  "again": the folder may have come back, or the user removed it from the list, which is where the note's button leads.
- When no folder is set any more, nothing is said and the next unreadable folder is said afresh.
- A look that failed as a whole says nothing about folders and forgets nothing.
- The step's own line ("… done in 2.1 s (…, 13 folders not read)" with "Not read: …" in its details) stays as it is.

**The footer** (`app.css`; the markup of `ConsoleFooterCell.razor` stays, and with it its texts and tests)

- `.footer .con-count` is a filled badge: 16 px high in the 22 px footer, 8 px radius, bold 11 px. Warnings `#ffd68a` with
  `#3a2a00` text, errors `#e5484d` with white text.
- A sign before the text, drawn by CSS so that the button's text stays "1 warning": "⚠" for warnings, "✖" for errors.
- 6 px after "Console", 5 px between the two badges. On hover a little brighter. A click does what it did.

## Left to the builder

The exact CSS, the names of private fields, and how the tests are cut.

## The mockup

`.superpowers/brainstorm/122-1798199279/content/gallery-note.html` (not in git). It was built from the real `app.css`; the
badge values above are the mockup's.
