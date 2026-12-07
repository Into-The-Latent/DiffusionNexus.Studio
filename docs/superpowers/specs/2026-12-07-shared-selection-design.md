# DiffusionNexus Studio, slice 4: one selection model, one grid, one selection bar

Date: 2026-12-07. Status: draft, for the owner's approval.

## Intent

The old app selects in three different ways. The comparison from 2026-12-07:

| Module | A plain click | Notes |
|---|---|---|
| Generation Gallery | selects | has Ctrl/Shift and the "Add/Send Selected To…" bar |
| LoRA Viewer | opens the detail panel | no multi-select at all |
| Dataset grid | does nothing | only a checkbox or Ctrl/Shift; no "Add/Send Selected To…" |

The selection code exists three times, each copy slightly different.

The owner wants one selection model and **reusable components wherever possible**. Decided with the owner
on 2026-12-07 (drawings `components-v1.html` and `components-v2.html` in the git-ignored
brainstorm folder `E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\2044-1796649258\content\`):

- **Click like Windows Explorer:**
  - a click selects this one tile; Ctrl+click adds or removes; Shift+click selects a range;
  - a checkbox appears on hover;
  - Ctrl+A, Esc and Ctrl+C work the same everywhere;
  - a double-click opens.
- **Four separate layers.** Only the first, and the frame of the fourth, are the same in every module:
  1. **Selection:** the logic. It knows nothing about layout or tiles.
  2. **Layout:** a setting of the grid. Grid (square crops) and Showcase (equal-height rows, true
     proportions) come now; Masonry (Civitai style) is slice 7.
  3. **Tile:** a template the module supplies (image tile, LoRA card, …).
  4. **Tools:**
     - the selection bar: a fixed frame of "N selected", Select all and Clear, plus the module's own
       tools ("Add To…", "Send To…", rating, favourite, …);
     - tools on a single tile, which act on that tile only.
- **The order of slices:**

  | Slice | Content |
  |---|---|
  | 4 (this one) | selection + grid + bar, in two places |
  | 5 | the one image viewer with slots |
  | 6 | the LoRA Viewer |
  | 7 | masonry |

This slice proves the parts are reusable by using them in **two** places:
- the dataset Images step;
- a new mock Gallery that replaces the Gallery placeholder.

## Goals

- **Same behaviour in both places:** one selection, the same clicks, keys, checkbox and outline.
- **One bar:** the selection bar is always visible and always has the same frame, with each place's own
  tools in it.
- **The SFW rule holds:** only visible items can be selected. When items become hidden (the mode
  switches, or a filter changes), they leave the selection.
- **Layout is a setting:** the mock Gallery switches between Grid and Showcase, and the selection
  survives the switch.
- **All selection logic is plain C# with unit tests.** The components get bunit tests.

## Non-goals (this slice)

- **No image viewer.** A double-click raises the module's "open" callback; the mock pages show a note
  "Mockup: this would open the image viewer". The viewer is slice 5.
- **No LoRA Viewer, no masonry** (slices 6 and 7).
- **No virtualisation.** The mock lists hold at most a few hundred tiles, so the grid renders them all.
  Thousands of real pictures need windowing, which comes with masonry and the real Gallery, and the
  grid's interface must not prevent it (see "Decided").
- **No arrow-key navigation, no rubber-band (drag) selection, no drag-out to other apps.** They can come
  later on the same model.
- **No real destinations.** "Add To…" and "Send To…" show what they would do (mock note). The one
  exception is Image Editor, which already has a real hand-off route (`image-editor?from=…`) and
  keeps it.
- **No remembered layout choice.** The Gallery's layout lasts for the session; remembering it comes with
  the real Gallery.

## Anti-goals (a failure even if it technically works)

- **A hidden item in the selection.** Something SFW mode hides, or a filter hides, is never selected,
  counted, sent or rated.
- **"Select all" taking more than the user can see.** The old Gallery's Ctrl+A selected items never
  scrolled to, and "Delete Selected" then deleted them.
  - Here, "visible" means *not hidden by the mode or a filter*.
  - Without virtualisation, every visible item is rendered, so this holds.
  - When virtualisation arrives, the rule stays "not hidden", and the bar says so ("Select all 1,204").
- **A selection that differs between places.** The same click doing different things in the Gallery and
  the dataset grid.
- **A bar that appears only after something is selected,** which hides "Select all" (as in the old app).
- **Selection code inside a module.** A module never handles clicks or keys for selection itself.

## Approaches considered

- **A. A generic `SelectionModel<T>` in Core, one generic `SelectableGrid<TItem>` component, and one
  `SelectionBar` frame (picked).** Modules supply items, a tile template, a layout and their tools.
- **B. Selection code per module** (the old app's way). Ruled out: three copies that drift apart.
- **C. Selection handled in JavaScript.** Fewer round trips, but the logic could not be unit-tested in
  C#, and the SFW rule would live in two languages. Ruled out.

## Decided

### `SelectionModel<T>` (Core, `DiffusionNexus.Studio.Core/Selection/`)

- **Plain C#, no UI.**
  - `T` is compared by reference (or by `IEqualityComparer<T>` if given). The items are the module's own
    objects.
  - It works on the **ordered list of visible items** that the page gives it: `SetItems(IReadOnlyList<T>)`.
  - `SetItems` drops selected items that are no longer in the list (`Retain`), and keeps the anchor only
    if it is still there.
  - This is how the SFW mode and filters reach the selection.
- **Operations** (Explorer semantics):

  | Operation | Effect |
  |---|---|
  | `Click(item)` | select only this; anchor = this |
  | `CtrlClick(item)` | toggle this; anchor = this |
  | `ShiftClick(item)` | without a usable anchor, like `Click`; otherwise **replace** the selection with the range anchor…item in list order; the anchor stays |
  | `CtrlShiftClick(item)` | **add** the range to the selection |
  | `Toggle(item)` | the hover checkbox: like `CtrlClick` |
  | `SelectAll()` | every item in the list |
  | `Clear()` | nothing selected |

- **State:**
  - `IReadOnlyCollection<T> Selected`, plus `SelectedInOrder` in list order (what actions receive);
  - `int Count`;
  - `bool IsSelected(T)`;
  - `T? Anchor`;
  - `event Action? Changed`, raised only when the selection really changed.
- **Shift ranges follow list order,** whatever the layout draws. In Grid and Showcase that is reading
  order. Masonry (slice 7) must place tiles so that this stays true.

### `SelectableGrid<TItem>` (`Components/Grid/`, real and kept)

- **Parameters:**
  - `IReadOnlyList<TItem> Items` (already filtered by the page through `ContentRules`);
  - `SelectionModel<TItem> Selection`;
  - `GridLayout Layout` (`Grid`, `Showcase`);
  - `RenderFragment<TItem> Tile`;
  - `Func<TItem, double> AspectRatio` (width / height, used by Showcase);
  - `EventCallback<TItem> OnOpen` (double-click);
  - `EventCallback OnCopy` (Ctrl+C with a selection);
  - `RenderFragment? Leading` (a tile drawn before the items, e.g. the dataset's "Add images" tile;
    never selectable);
  - `string ItemLabel` (for the accessible name and the bar, e.g. "image").
- **The grid draws around every tile:**
  - the **selection outline** (teal, 2 px);
  - the **hover checkbox** (top-left; always shown while anything is selected, so a second pick needs no
    hover);
  - the tile's own content from `Tile`.
- **Clicks:**
  - a click on the tile body: `Click`, `CtrlClick`, `ShiftClick` or `CtrlShiftClick` by the modifier keys;
  - a click on the checkbox: `Toggle`;
  - a click on a tool *inside* the template never changes the selection; tile tools act on their own
    tile only.
    - Templates wrap their tools in the grid's `TileTool` component, which stops the click from
      reaching the tile (`@onclick:stopPropagation`). This is pure Blazor, and the grid needs no event
      target (my call).
  - a click on empty space between tiles **does nothing** (my call, unlike Explorer). The old Gallery
    behaves the same, and a near-miss in Showcase's gaps must not wipe a careful selection. Esc and
    "Clear" clear it.
- **Keys:**
  - the grid is focusable (`tabindex="0"`) and takes focus on a click;
  - Ctrl+A selects all and Esc clears;
  - Blazor cannot cancel only some keys, so `shell.js` gets one more rule: Ctrl+A whose target is
    inside a grid (`.sgrid`) calls `preventDefault`, so the browser selects no page text (my call).
    - It is a filter only. The selection logic stays in C#, and Tab and scrolling keys are untouched.
    - `shell.js` stays the only JavaScript, and `CLAUDE.md` lists what it does.
  - Ctrl+C raises `OnCopy` when something is selected.
- **Double-click on a tile** raises `OnOpen`. Its first click has already selected the tile, as in
  Explorer.
- **Items are keyed** (`@key`) by the item itself, so a re-filtered list never reuses another item's
  element.
- **The grid calls `Selection.SetItems(Items)`** whenever its `Items` parameter changes, so a page
  only filters its list.
- **Accessible name:** a `Func<TItem, string> Title` parameter.
- **CSS:** in the shell part of `app.css`, under a new class `.sgrid`, because `.grid` is a mockup
  class.
- **Layouts:**
  - **Grid:** a CSS grid of square cells, `object-fit: cover`.
  - **Showcase:** rows of equal height (180 px). Each tile is `180 px × aspect ratio` wide, and the
    picture is never cropped. The right edge is ragged: tiles do not grow to fill a row. This is the
    old app's Showcase (`AspectRatioToWidthConverter`), CSS only (my call).
    - Exactly justified rows would need the row breaks computed from the grid's width; that can come
      with masonry, which needs the same measuring.
  - The layout is a parameter, so switching never rebuilds the selection.
- **Accessibility:** the grid has `role="listbox"` and `aria-multiselectable="true"`; each tile has
  `role="option"`, `aria-selected` and an accessible name (`ItemLabel` + the module's title for it).
- **Ready for virtualisation later:** the grid takes a list and a model, never a DOM, so a windowed
  renderer can replace the plain loop inside the component without changing any module.

### `SelectionBar` (`Components/Grid/`, real and kept)

- **Always visible** above the grid. The fixed frame, always in this order:
  - "N selected", or "Nothing selected" in muted text;
  - "Select all" (shows the visible count, e.g. "Select all 48");
  - "Clear" (disabled when nothing is selected).
- **`ChildContent`** holds the module's tools, after a separator.
- **`DestinationMenu`** (`Components/Grid/`) is the reusable "Add To…" / "Send To…" button with its
  menu.
  - It takes a list of `Destination` (`Id`, `Label`, `MinItems`, `MaxItems?`) and an
    `EventCallback<Destination>`.
  - A destination the selection doesn't fit (e.g. Comparer needs 2 or more) shows disabled, with the
    reason as a tooltip.
  - The menu button is disabled when nothing is selected.
  - **The destination catalogue** is `Destinations` (Services): `AddTo` has Dataset and Training run;
    `SendTo` has Image Editor (exactly 1), Comparer (2 or more), Batch Upscale, Batch Crop and
    Captioning.
  - **Each module passes the subset it offers.**
- **`RatingBar`** (`Components/Grid/`): "Ready", "Trash" and "Clear rating" buttons that raise
  `EventCallback<ImageRating>`. It is reusable in the viewer in slice 5.
- **`FavoriteToggle`** (`Components/Grid/`): a "★ Favorite" button. It shows "★ Unfavorite" when all
  selected items are favourites, and raises a callback.

### The dataset Images step (mock)

- **Grid:**
  - `SelectableGrid` in the Grid layout replaces today's hand-made grid;
  - the "Add images" tile goes in `Leading`;
  - the tile template shows the picture and the blurry / duplicate / below-1024 marks, plus a
    **rating badge** ("ready" green, "trash" red).
- **Rating:** `MockImage` gains `ImageRating Rating` (`None`, `Ready`, `Trash`), in Core as
  `DiffusionNexus.Studio.Core.Selection.ImageRating`, because the viewer and real datasets will share
  it. The seed rates a few images.
- **Bar tools:**
  - `RatingBar` (sets the rating of every selected image);
  - "Send To…" with Image Editor, Comparer, Batch Upscale, Batch Crop and Captioning;
  - 🗑 ("Mockup: this would delete N images").
- **Image Editor keeps its real route:**
  - with exactly one image selected it navigates to `image-editor?from=…` (with `&nsfw=1` from an NSFW
    version, as now);
  - the other destinations show the mock note.
- **Side panel:**
  - "Check" and "Fix all" stay;
  - "Selected image" becomes **"Selection"**: nothing / the one image's name / "N images", plus
    counts of ready and trash among them;
  - the "Edit in Image Editor" button there goes, because Send To covers it.
- **Versions:** switching versions gives the grid other items, so the selection empties (`SetItems`
  drops them).

### The mock Gallery (replaces the placeholder)

- **Data:** `MockGalleryStore` (Mockups) holds about 60 sample generated images. Each has:
  - a file name, a date and a prompt;
  - an aspect ratio (a mix of square, portrait and landscape);
  - a favourite flag and an NSFW flag (a handful are NSFW, so SFW mode visibly hides some, with the
    "N hidden by SFW mode" note).
- **Header:** the crumb "Gallery", plus a **layout switch** "Grid | Showcase" (the same segmented look
  as the dataset steps). Showcase is the default, as in the old app.
- **Tiles:** the picture (a gradient in its aspect ratio), a ★ badge for favourites, and on hover the
  file name.
- **Bar tools:**
  - `FavoriteToggle`;
  - "Add To…" with Dataset and Training run;
  - "Send To…" with Image Editor, Comparer, Batch Upscale, Batch Crop and Captioning;
  - 🗑.
  - All are mock notes, except that Image Editor with one image navigates as above.
- **Double-click:** "Mockup: this would open the image viewer".
- **Ctrl+C:** "Mockup: this would copy N images".

### Tests

- **Core `SelectionModelTests`:**
  - every operation in the table;
  - Shift without an anchor;
  - an anchor that left the list;
  - `SetItems` dropping hidden items and keeping order;
  - `Changed` only on a real change;
  - `SelectedInOrder` follows list order, not click order.
- **bunit `SelectableGridTests`** (with a tiny string-item template):
  - click, Ctrl, Shift, Ctrl+Shift, the checkbox;
  - a tool inside the template does not select;
  - Ctrl+A, Esc and Ctrl+C;
  - double-click opens;
  - `aria-selected`;
  - the `Leading` tile is not selectable;
  - switching the layout keeps the selection.
- **bunit `SelectionBarTests`:**
  - the frame texts;
  - Clear disabled;
  - "Select all 48";
  - the destination menu disabling by count, with its tooltip;
  - RatingBar and FavoriteToggle callbacks.
- **bunit mock pages:**
  - rating three selected dataset images marks their tiles;
  - Send To → Image Editor with one image navigates, with two it is disabled;
  - switching to SFW drops a hidden Gallery image from the selection;
  - Grid ↔ Showcase keeps the selection;
  - a version switch empties the selection.
- **On screen** (BenQ, own window): the Gallery in both layouts with a few selected, the dataset grid
  with ratings, and the Send To menu. Screenshots go to the owner.

### Delivery

- One issue and one PR from `feature/shared-selection` into `main`.
- Up to three review rounds.
- No new packages.
- `CLAUDE.md` gets the rule: **every selectable list uses `SelectableGrid` + `SelectionModel` +
  `SelectionBar`; no module handles selection clicks or keys itself.**

## Left to the builder

- Exact CSS of the checkbox, outline and bar, within the shell's colours.
- The mock Gallery's sample prompts and file names (plain, SFW-worded even for the NSFW-flagged ones).
- How the bar's tools are spaced and in which order after the frame.
