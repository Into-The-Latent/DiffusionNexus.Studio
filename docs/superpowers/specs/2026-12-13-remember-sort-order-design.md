# DiffusionNexus Studio: the LoRA Viewer remembers its sort order (#30)

Date: 2026-12-13. Status: approved by the owner on 2026-12-13.

## Intent

The LoRA Viewer's sort menu (Name A–Z, Recently added, Recently published) starts at "Name A–Z" on every visit.
Owner, 2026-12-12: the sort order is saved too, like the base-model filter. The viewer opens with the order the
user left it in.

## Approaches

| | Saved when | For | Against |
|---|---|---|---|
| **By itself** (owner's choice, 2026-12-13) | on every change of the menu | nothing to think about; the sidebar and the SFW switch work like this | an order wanted only for a moment is remembered too |
| With "Save filter" | on a click in the Base Model panel | the old app does it like this | the sort menu is outside that panel, so the button needs another name and is easy to miss |

## What it does

- **On a change** the grid is sorted at once, as before, and the order is written to `settings.json`. The write is not
  stopped when the user leaves the page straight away.
- **On open** the saved order is read together with the saved base-model filter, before the first cards show. The
  cards are never seen in one order and then another.
- **The key** is `loraViewerSort`, with the `LoraSort` value's name (`NameAsc`, `RecentlyAdded`, `RecentlyPublished`).
  It is saved on its own, like every other field: no other key changes.
- **A missing or unreadable value** (a newer build's order, a damaged entry) is "Name A–Z", never a settings reset.
- **A save that fails** is silent, like the sidebar's: the order holds for this visit and is not remembered.
- "Save filter" stays as it is. It neither saves the order nor says anything about it.

## Not part of this

- The Grid / Showcase switch and the search text are not saved.
- No new sort orders, no sort direction.
- The order of the search box's result list does not change.
