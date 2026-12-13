# DiffusionNexus Studio: one search box for the whole app (#29)

Date: 2026-12-13. Status: approved by the owner on 2026-12-13.

## Intent

The LoRA Viewer's header holds two search boxes side by side, and nothing on screen says which one finds what:

| Box today | Where | What it does |
|---|---|---|
| "Search… Ctrl K" | the shell's header, every page | a button; opens a panel that lists pages and datasets and jumps to the one picked |
| "Search name, trigger word or file" | the LoRA Viewer's part of the header | narrows the cards while typing |

Owner, 2026-12-12: **one search box for the whole app, and nothing more. No page gets a search box of its own.**
It has to do both jobs, or a LoRA could not be found by searching at all. Gallery and the real Datasets come
later and will copy whatever is built here.

The owner tried a clickable mockup on 2026-12-13 and chose the behaviour below.

## What the owner decided (2026-12-13)

- **Typing narrows the page and also opens a result list** under the box. Rejected after trying them: only
  narrowing the page, and only a result list.
- **The list has a headline per kind** instead of the kind written behind every row.
- **The list is complete and the same on every page.** What the page already shows narrowed is listed too.
  He looked for a dataset on the Datasets page and missed it in the list.
- **A dataset shows a preview image in the list** when it has one, as a LoRA does.
- **The search box and the LoRA Viewer read one shared list of cards** ("shared list").

## Goals

1. One box in the header, at the same place on every page, typed into directly.
2. On a page with a list the page narrows while typing, and says so.
3. From every page the list finds pages, datasets and LoRAs.
4. Every number agrees: the list, the page's note and the grid never contradict each other without saying why.
5. The header does not overlap at Studio's smallest window (1,000 px), sidebar open or collapsed.

## Non-goals

- Narrowing the sample Gallery page, or finding pictures. Gallery gets it with its real module.
- Remembering the search text between visits or sessions.
- The sort order (#30), the base-model filter's panel and its own small search field (it searches that panel's
  tick list only), the Image Editor.
- Typo tolerance, several words in any order, searching descriptions or tags. The match rule stays today's.
- Real dataset pictures: datasets are sample data with coloured covers until their module is built.

## Anti-goals (a failure even if it technically works)

- A second search box anywhere, or a page that handles search keys itself.
- An NSFW name or picture in the list in SFW mode.
- The list promises a number the page it opens does not account for.
- Typing that renders all LoRA tiles on every key, or a box that loses text or focus while typing.
- A filtered page that looks like an empty one.
- A start of Studio that waits for the LoRA cards.

## What you see

```
┌────────────────────────────────────────────────────────────────────────────────────┐
│ ≡ DiffusionNexus Studio │ LoRA Viewer [Base Model ▾] [Name A–Z ▾] [Grid|Showcase]  │
│                                             (SFW)  [⌕ cyber                     ✕] │ — ☐ ✕
├─────────────────────────┬─────────────────────────┌────────────────────────────────┐
│ TRAIN                   │ 7 of 1,815 LoRAs match  │ DATASETS 1                     │
│   Datasets              │ "cyber" · Clear search  │ [img] Cyberpunk City           │
│ LIBRARY                 │ ┌──────┐ ┌──────┐       │ ────────────────────────────── │
│ ▌ LoRA Viewer           │ │ card │ │ card │       │ LORAS 7     also on this page  │
│   Gallery               │ └──────┘ └──────┘       │ [img] Cyber Alley              │
│                         │                         │ [img] Cyber Portrait           │
│                         │                         │ [img] Neon Cyber Style         │
│                         │                         │ Show all 7 LoRAs               │
└─────────────────────────┴─────────────────────────└────────────────────────────────┘
```

### The box

- It is a text field, about 360 px wide, that shrinks to 140 px before anything else in the header gives way.
- Its placeholder names what typing narrows: "Search LoRAs…", "Search datasets…", and "Search Studio…" on a page
  without a list. "Ctrl K" is shown at its right end while it is empty, a clear button (✕) while it is not.
- While it narrows a page, its border is in the accent colour.
- **Leaving a page clears it.** A search belongs to the page it was typed on. Leaving means another path; another
  query string on the same path (`?step=captions`) is not leaving.
- With a docked image viewer open it is dimmed and unusable, and Ctrl K does nothing, as today.

### The list

- It is open while the box has the focus and text. With an empty box there is no list: today's "all pages" list on
  Ctrl K goes, since the sidebar shows the same.
- **Groups in a fixed order: Pages, Datasets, LoRAs.** A headline carries the kind and the number of all its matches.
  A group without matches is left out.
- **At most three results per group.** With more, the first three are followed by "Show all 7 LoRAs", which opens the
  kind's own page narrowed to the same text. Pages have no such page, so all matching pages are listed.
- The group of the page the user is on carries "also on this page" at the right of its headline. Its "Show all"
  just closes the list, because the page already shows them.
- A row is a small picture and the name, with the matching part of the name highlighted.
  - A LoRA shows the picture its card shows in the current mode (in SFW the safe picture or none).
  - A dataset shows the cover the Datasets page shows: the first image of its newest visible version.
  - No picture: a grey picture icon in the same place. Pages have neither.
- LoRAs that match by name come before those that match only by trigger word or file name; each part is A–Z.
- **SFW:** hidden matches never appear and are not in the numbers. Their count is the last line of the list:
  "3 matches hidden by SFW mode". ("Matches", because the LoRA Viewer's own "N hidden by SFW mode" counts all cards.)
- Nothing found: "Nothing found", on every page.
- It scrolls inside itself when it is taller than about 70 % of the window.

**When the LoRAs are not there yet or cannot be read,** the LoRAs group still shows its headline, without a number, and
one line: "Opening your library…", "Loading LoRAs…", or "LoRAs cannot be searched: " and the reason. "Nothing found" is
never shown while LoRAs are still missing. The results appear by themselves once the cards are read.

### Picking a result

- **A page or a dataset** opens it.
- **A LoRA, from another page,** opens the LoRA Viewer with an empty box, the card selected and scrolled into view.
- **A LoRA, on the LoRA Viewer,** closes the list, keeps the search, selects the card and scrolls to it.

### The narrowed page

- The page filters 200 ms after the last key (today's wait). The list answers at once.
- A line above the list says what happened: **"7 of 1,815 LoRAs match "cyber" · Clear search"**. The total is what the
  content mode shows of the library.
- No match: "None of the 1,815 LoRAs matches "xyz" · Clear search" in place of the cards.
- The LoRA Viewer and the sample Datasets page can be narrowed.
- The LoRA Viewer's detail panel stays open when the search hides its card, as today.

### The base-model filter and the search (owner, 2026-12-13)

The LoRA Viewer opens with the saved base-model filter. Both apply together, as today, so the filter can hide LoRAs the
list has just counted. The search finds **all** LoRAs, and the page says what the filter holds back:

- The note becomes: "7 of 1,815 LoRAs match "cyber" · 4 hidden by the base-model filter · **Show them** · Clear search".
  - "Show them" is the filter's existing "Unselect all". The saved filter is not touched and applies on the next visit.
  - When the filter hides every match, the same line stands in place of the cards.
- **A LoRA picked in the list is always shown,** also when the filter hides it: it joins the grid, selected, and the
  note says "Shown although the base-model filter hides it". It stays until the next pick, a changed search or a changed
  tick. It no longer counts as hidden: with 4 hidden and one of them picked, the note says "3 hidden by the base-model
  filter". SFW mode still hides it like any other card. The ticks are never changed by a pick (owner's rule of 2026-12-12: only a click, "Unselect all" or the saved
  filter change them).

### Keys

| Key | What it does |
|---|---|
| Ctrl K | Focuses the box and selects its text, from anywhere |
| ↓ / ↑ | Moves through all rows of the list, "Show all" included; stops at both ends |
| Enter, a row is marked | Opens it |
| Enter, no row marked | Page with a list: closes the list, the page stays narrowed (at once, without the rest of the 200 ms) |
| Esc | List open over a narrowed page: closes the list. Otherwise: clears the box |
| Ctrl+Shift+N | Switches the mode as today, without taking the focus or the text; the list follows |

On a page without a list the first row is marked from the start, so typing and Enter opens it. On a page with a list no
row is marked until ↓ is pressed. New text resets the mark. A click outside, or Tab, closes the list and keeps the text;
focusing the box again opens it.

### The header in a narrow window

Removing the LoRA box alone does not stop the overlap at 1,000 px with the sidebar open (found in the mockup). On the
LoRA Viewer the page title gives way when there is no room: the sidebar already marks the page. Nothing may overlap at
1,000 px, also with the base-model button's count badge.

## Approaches

How the box gets the LoRAs:

1. **One shared list in memory. Chosen by the owner.** Cards are read once; the box and the LoRA Viewer use the same
   list. Costs a change to how the LoRA Viewer loads, which has many states (opening, importing, failing).
2. **The box reads its own list.** Smallest change, but two copies that disagree after an import or a cleanup.
3. **A database query per key.** Ruled out: the card rule (grouping, folders) and the NSFW verdict are C# code, and
   would have to exist a second time in SQL.

How the box reaches the page: a per-window service, not the URL. With `?q=` in the URL, Back would bring an old filter
back, against "leaving a page clears the box", and each key would be a navigation.

## How it is built

### The shared card list

A singleton in `Services/Library/` (Electron project) that holds the last read of `ILoraLibrary.GetCardsAsync`.

- **State:** the cards (null before the first successful read), whether a read runs, the last error, whether the cards
  are out of date; and a `Changed` event, raised on any thread. Same pattern as `ILegacyImportService`.
- **First read on demand:** when the LoRA Viewer opens or the search box gets the focus, never at startup. It waits for
  the library to be `Ready`, and starts by itself then if somebody asked before.
- **Out of date** after: a committed import batch, the end of an import run, a missing-files check (also a cancelled one:
  its finished batches are kept) and a missing-files cleanup.
  - The last two are announced by a new event on `ILoraLibrary`, raised by the library itself after it wrote, so no
    page has to remember it.
  - Once somebody has asked for the cards, being out of date starts a new read at once, also after a failed read: an
    open LoRA Viewer recovers by itself with the next import batch, as today
    (`SavedFilter_AFirstCardLoadThatFails_ThenOneThatWorks_AppliesIt`). Before anybody asked it starts nothing.
- **One read at a time.** Requests during a read cause exactly one more read after it, as `ReloadAsync` does today.
- **A page that opens while the cards are out of date waits** for the new read ("Loading…", as today), so it never shows
  removed LoRAs for a moment. A page that is already open keeps its cards until the new ones are there.
- **A failed read** sets the error, and readers show it instead of the cards; the next opening, focus or out-of-date
  signal tries again.
- A read belongs to the list, not to a page: leaving a page does not cancel it.
- It holds all cards, unfiltered. **The content mode is applied by each reader through `ContentRules`,** never in the
  list: two windows and a mode switch share it.

The LoRA Viewer takes its cards from it instead of calling `GetCardsAsync`. Everything else on the page stays: the import
surface and its states, the saved filter read with the first cards, and the missing-files list, which the page still
reads itself because it can wait 20 s for a switched-off network drive.

### The search index

`SearchIndex` and `ISearchSource` stay the one place that searches, filters by content mode and counts. They change from
one flat list to groups:

- A source stands for **one kind**: its headline ("LoRAs"), the page that shows the kind (none for Pages), its entries
  for a query in order, and a message while it cannot answer.
- An entry has a title, where it leads, its NSFW verdict and an optional picture (a URL, or the sample data's colour;
  `ViewerPicture` already is exactly that).
- The index applies `ContentRules` before counting and before the cap of three, and returns the groups and the number of
  hidden matches. Group order is fixed by the index, not by registration order.
- `PageSearchSource` and `MockDatasetSearchSource` stay; a LoRA source over the shared list is new.
- **The LoRA match rule is `LoraCardFilter`'s,** made usable by both: name, trigger word or file name, case ignored,
  spaces around the text ignored. The same rule gives the same number in the list and on the page.

### The box and the page

- A per-window (scoped) service connects them. It holds the text the page filters by and which page, if any, can be
  narrowed (its kind, and the noun for the placeholder).
  - A page with a list registers while it shows or loads its list, and withdraws when it goes or shows something else
    (the LoRA Viewer's import surface, an unavailable library).
  - "Show all" and a picked LoRA are handed over through it: it keeps the text or the card until the opened page takes
    it, so clearing on leave does not drop it. A hand-over nobody takes is dropped with the next navigation.
- `Components/Layout/` gets the box as its own component; a key re-renders the box only, never `MainLayout` or the page.
  `SearchPalette.razor`, the header's search button and `LoraSearchBox.razor` are deleted with their styles.
- One small shared component draws the "N of M … match" line, so every page words it the same.
- `shell.js` stays the only JavaScript file: Ctrl K ends in focus and select, Ctrl+Shift+N leaves the search box focused
  (today's exception for `.palette-input`), and a small function scrolls a tile into view.
- The box is a combobox with a listbox for screen readers; the marked row is announced.

### Documentation

- `CLAUDE.md`: the shell section (search), the Library data section (the shared list and what makes it out of date), and
  the rule **"one search box; a page with a list registers for narrowing and never draws its own"**.
- The LoRA library design's non-goal "LoRAs in the Ctrl K search" gets a pointer to this document.

## Testing

Existing tests of the palette, the LoRA search box and the LoRA Viewer's loading are moved to the new parts, not dropped:
each behaviour they protect is kept or named above as changed.

- **Shared list:** first read on demand and after a late `Ready`; each reason for being out of date; one read at a time
  with one follow-up; failure and retry; a page opening on out-of-date cards waits.
- **Index:** order, counts, the cap of three and "Show all", names before other matches, SFW before counting, the hidden
  line, messages while loading.
- **Box:** every row of the key table, on both kinds of page; clearing on leave and not on a query-string change; focus
  and text kept while results arrive, and on a mode switch.
- **LoRA Viewer:** the note with and without the base-model filter, no match, hand-over of a text and of a card
  (before and after the cards are read), a picked card the filter hides, SFW switched on with a picked NSFW card.
- **Numbers agree:** for the same cards, mode and text, the list's number equals the number in the page's note.
- **In the real window, BenQ monitor** (the owner's library): typing with about 1,800 cards stays fluent; the list over
  the title bar takes clicks and does not move the window; the header at 1,000 px, sidebar open and collapsed, on the
  LoRA Viewer and on a dataset page; Ctrl K from a page, from a text field and with the viewer open.

Names and pictures from the owner's library never go into this public repository, tests and fixtures included. The
mockup therefore stays out of it.

## Left to the builder

- Names of the new types, how state is split between the box and the service, the exact CSS and the width at which the
  title gives way.
- How the picked card is scrolled to, and how tests replace the 200 ms wait.

## Size

One PR for #29, on `feature/29-one-search-box`.

## As built (2026-12-13)

Where the code differs from the text above, or settles what it left open:

- **Ctrl K focuses the box in `shell.js` itself.** Through C#, the first letter typed right after Ctrl K was lost.
- **The box takes text only once the window is live.** The circuit's first render replaces the prerendered page, and a
  text typed in that first moment was gone. Until then it is disabled.
- A list closed by Esc, Enter or a pick stays closed until new text, ↓ or a click in the box. The focus alone does not
  open it: it also comes back by itself after a look at another program.
- When the answer changes by itself (an import batch, the mode), the mark stays on its row, not on its position.
- A LoRA Viewer that could not read the cards recovers as soon as the search could.
- The note about a picked LoRA names it: `"Neon Alley" is shown although the base-model filter hides it`.
- With SFW hiding every item of a page the note says "There are no LoRAs to search".
- The page's title gives way below 1,090 px with the sidebar open; on a dataset page that is the "Datasets ›" link.
- Measured in the real window with the owner's library (755 cards in SFW mode): the list answers within 10 ms of a key,
  the grid about 230 ms after it, the 200 ms wait included.
