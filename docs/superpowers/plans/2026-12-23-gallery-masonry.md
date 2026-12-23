# Gallery: masonry layout (#84)

Plan for issue #84 of `Into-The-Latent/DiffusionNexus.Studio`, milestone "Gallery". One issue, one PR, branch
`feature/84-gallery-masonry`. The branch is made from `feature/81-gallery-drag-out` (PR #96, not merged yet), because both
change the shared grid; its pull request is opened only after #81 is merged.

## Goal

A third layout beside Showcase and Grid: columns of one width, each picture in its own proportions, a landscape picture two
columns wide, as on Civitai's picture pages. It is a layout of the shared grid, so selection, keys, windowing, drag out, the
blur and the viewer work as in the other two. Scrolling down from the top shows one unbroken wall of pictures.

## What exists today (read before you start)

- `src/DiffusionNexus.Studio.Electron/Components/Grid/SelectableGrid.razor`, part "windowed (#74)": the items are cut into
  blocks of 120 (`BlockSize`), each group (heading) on its own. A block near the view is drawn (`near`), the others are one
  empty element of about their height (`far`, `FarStyle`, height = count × `_perItem`). `shell.js` (`checkGrid`) finds the
  near blocks and calls `NearAsync(cut, first, last, perItem)`; `Prepare` (the Gallery reads the pictures' sizes there) runs
  before a block is drawn; `AspectRatio` gives width / height of an item.
- `wwwroot/app.css`, "A windowed grid" (about lines 1015-1066): a near block is `display: contents`, so its tiles lie in the
  grid's own layout; `--place`, `--lead-N`, `--break-N` keep a block's first tile where it was when the block before it is
  swapped out. `wwwroot/shell.js`: `noteRows`, `checkGrid`, `notePlace` / `putPlaceBack` / `followEnd`, `scrollToTileAt`,
  `keepScroll`.
- `Components/Grid/GridLayout.cs` (`Grid`, `Showcase`); `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`
  (`GalleryLayout`), read in `JsonStudioSettingsStore` with `ReadEnum(…, unusable: Showcase)`; the two layout buttons in
  `Components/Pages/Gallery/GalleryPage.razor` (about line 199) and `GallerySession.SetLayoutAsync`.
- The milestone design `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`: the "As built" parts of #74 and #76
  say what the windowed grid needed that nobody expected, and how it was checked in a headless browser with about 6,000
  generated pictures. Read them: the same traps are here.
- `CLAUDE.md`: "The shell" (shell.js is the only script file), "Gallery".

## Decisions (all decided; do not reopen)

1. **The layout is worked out in C#, not by the browser.** A new pure class `MasonryLayout` (in `Components/Grid/`, no Blazor,
   no JS) gets the number of columns, the column width, the gap and the proportions of a block's items, and gives each tile
   its column, its width in columns, its top and its height in px. The tiles are placed with `position: absolute` inside
   their block. Reason: a far block must have exactly the box it has when it is drawn, or every tile in view moves when a
   block is swapped; only a layout that is computed knows a block's height without drawing it. And it can be unit-tested
   without a browser. Ruled out: CSS columns (top to bottom, not reading order), a CSS grid with row spans (the browser
   places the tiles, so a block's height is only known once drawn, and a block's first tiles depend on whether the block
   before it is drawn), CSS `grid-lanes` (too new to count on in Electron's Chromium and in the Edge the checks run in).

2. **The geometry.**
   - Columns: `C = max(1, floor((width + gap) / (tile + gap)))`, where `tile` is `TileSize` (the slider; 180 without one)
     and `width` is the grid's inner width as the script reports it. Column width `W = (width − (C − 1) × gap) / C`: the
     columns fill the width, as Grid's do. The gap is the grid's own gap (read what `.sgrid` uses; one constant in C# and
     the same value in the style sheet, with a comment on each that names the other).
   - A picture is **two columns wide** when its proportions (width / height) are 1.25 or more and `C ≥ 2`; then its width is
     `2W + gap`. Otherwise one column.
     **Changed after the first build:** it is two columns wide only where that leaves no hole higher than a quarter of the column width: the
     difference of the two columns' tops on the pair it would take, before it is placed. Else it gets one column by the one-column rule, and no other
     pair is looked for. Reason: a wall with holes reads as broken (about 4 % of it was empty, the biggest hole 1,087 px high).
     **Changed after the second look:** it also gets one column where any column of the wall ends more than a quarter of the column width above the place it
     would get on the pair. Reason: landscape pictures alone fill pairs from the left, and with an odd number of columns nothing ever asked for the last one:
     it stayed empty from top to end. (The other column of the pair is one of the wall's, so this one condition is the first change's too.)
   - Its height is its width divided by its proportions, with the proportions held between 0.4 and 4 (a very high picture is
     at most 2.5 columns high, a panorama not flatter than a quarter of its width; the tile's picture is cropped to the box
     as in Grid). No proportions known: 1 (a square).
   - Placement, item by item in the list's order: a one-column tile goes into the column whose top is lowest (the leftmost
     of equals); a two-column tile onto the pair of neighbouring columns whose higher top is lowest (the leftmost of
     equals), and starts at that higher top. After a tile, its columns' tops are its bottom plus the gap.
   - Positions are rounded to whole px in one place only (when the style is written), never inside the sums.

3. **One wall across blocks.** A block's layout starts from the columns' tops the block before it in the same group left
   behind (its "skyline"), so tiles of block N rise into the notches block N−1 left. In CSS: every masonry block is a real
   box (`position: relative`, not `display: contents`) with an explicit height, and a negative top margin by which it rises
   into the block before it. **A block has the same height and margin whether it is near or far**, so swapping blocks moves
   nothing.
   - Block boxes overlap, so a masonry block takes no mouse (`pointer-events: none`) and its tiles do
     (`pointer-events: auto`).
   - A block's layout is computed when the block is first drawn and then **kept** for as long as the cut, the column count,
     and the column width stay the same (**changed after the first build:** the tile size counts only through the columns, so a step of the slider that
     changes none moves nothing). It is never recomputed because a neighbour became known later:
     tiles in view must not move.
   - The block before it has no kept layout (a jump into the middle of the list, or the first block drawn after the width
     changed): the block starts flat (all columns at 0, no rise). That leaves a seam (a ragged edge, then a straight one)
     at that one place. It is a known limit, written down; scrolling down from the top never shows one.
     **Changed after the first build:** then every block drawn on the way up from a jump would have had a seam. Such a block is laid out *backward* when
     the block after it in its group has a kept layout: the same placement upside down, from its last picture to its first, on the upper edge of that
     block, which stays as it is. Only without either neighbour does a block start flat. So a wall grows in both directions from where the user
     landed. A seam is left under a group's first block (next point), and where two walls that grew from two places meet.
     **Changed after review round 1:** a kept wall that is not drawn gives way to the wall coming down. When a block is laid out forward and the kept block after
     it does not go on from it, that block and those of the same older wall after it are forgotten, unless one of them is on the page. (After another layout or sort
     the grid laid out what it had drawn, in the middle of the list, before the page went to its top.) From below nothing gives way.
     A masonry list that starts anew (another identity for `keepScroll`: layout, sort, filter, search) forgets every kept wall and is drawn from its first
     blocks: with small tiles the old place was still drawn when the page was at its top, and never gave way.
   - The first block of a group always starts flat, also when the block after it is known.
   - A far block without a kept layout is as high as `count × perItem`, where `perItem` is the mean height per item of the
     blocks that have a layout (the script's `perItem` is not used in masonry; before any layout exists, the tile size).
     When its layout is made, its box gets its true height; what that does to the place in view is the same as in the
     other layouts today (see how #74 keeps the place, and check it in the headless run).

4. **The width comes from the script.** `NearAsync` gets a fifth argument, the grid's inner width in px (optional in C#,
   so old calls still bind; the script always sends it). In masonry nothing is drawn until a width is known (`_waiting`
   stays as it is used today for "not prepared yet"), and a new width that changes `C` or `W` drops all kept layouts and
   draws again. The script's "nothing changed, stay quiet" rule must count the width in for a masonry grid, and its
   near / far look must use a masonry block's own box (it has one) instead of its first and last tile. `noteRows` has
   nothing to note for masonry. `notePlace` / `putPlaceBack` / `followEnd` / `scrollToTileAt` must go on working with tiles
   that are placed absolutely: read them and adapt what assumes a tile's row.

5. **The grid's parameters.** `GridLayout.Masonry`. Only a windowed grid can draw it (it needs the script's width and the
   blocks); a grid that is not windowed draws `Masonry` as `Grid`. The grid's class is `sgrid-masonry`. `Leading` (no
   Gallery uses it) is drawn above the wall at its own size and is no part of it. Without `Masonry` every other layout's
   markup and behaviour is exactly as before; the existing grid tests must pass unchanged.

6. **The Gallery.** `GalleryLayout.Masonry` in Core (appended last, so stored values keep their meaning; an older Studio
   that reads "Masonry" falls back to Showcase through `ReadEnum`, which is right). A third button "Masonry" beside
   "Showcase" and "Grid", same control, same order: Showcase, Grid, Masonry. The size slider is the least column width.
   Everything a tile shows (name on hover, star, NSFW badge, "Not checked" cover with "Show", the blur, the video mark) must
   look right in a tile of any proportions: check each in the headless screenshots.

7. **Speed.** Laying out one block of 120 is far under a millisecond; no caching beyond decision 3 is wanted. A width
   change draws the near blocks again (a few hundred tiles); that is accepted. The number of drawn tiles stays what it is
   in the other layouts (three screens' reach in the script).

## Out of scope

- Masonry for any page but the Gallery (the other pages' grids are not windowed).
- Closing the seam after a jump (would mean reading every earlier picture's size first).
- Arrow-key navigation between tiles (the grid has none in any layout).

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), the tests named, commit, push.

### Task 1: `MasonryLayout`, pure and tested

Depends on: nothing.

- `Components/Grid/MasonryLayout.cs`: the geometry of decision 2 and the skyline of decision 3 as plain functions and
  records (columns and width from an inner width and a tile size; the layout of one block from proportions and an incoming
  skyline; what it leaves behind: outgoing skyline, height, rise).
- Tests (`tests/DiffusionNexus.Studio.Electron.Tests/Components/Grid/MasonryLayoutTests.cs`): the column count at the
  edges (one px less than fits one more column); the lowest column wins, the leftmost of equals; a two-column tile sits on
  the right pair and starts at the higher top; no two-column tile with one column; proportions held between 0.4 and 4 and
  1 when unknown; **no two tiles overlap and none leaves its block's box** (a property test over a few hundred seeded
  random lists and column counts); **two blocks laid out one after the other give exactly the tiles of one layout of both
  lists together** (same seeds); a flat start has no rise.
- One mutation per rule; table in the report.

### Task 2: the grid draws it

Depends on: 1.

- `GridLayout.Masonry`, the grid's markup and styles for it (decisions 3 and 5), the kept layouts and when they go
  (decision 3), the width (decision 4, C# side), `sgrid-masonry` in `app.css`.
- Tests (bunit, `SelectableGridTests`): nothing is drawn before a width is known; with one, every drawn tile has a place
  and no two overlap; a block's box (height and margin) is the same near and far; a later-known neighbour does not move a
  drawn block; a new width, tile size or list draws anew, and the same ones do not; a jump into the middle starts flat;
  a group's first block starts flat; not windowed draws as Grid; the markup of Grid and Showcase is unchanged (existing
  tests untouched and green). One mutation per rule.

### Task 3: the script

Depends on: 2.

- `shell.js` as decision 4 says. No second script file.
- This is checked in the headless browser (task 5), not by unit tests; list in the report what you changed in each
  function and why.

### Task 4: the Gallery

Depends on: 2.

- `GalleryLayout.Masonry`, the button, `GallerySession.SetLayoutAsync`, the page's mapping to `GridLayout.Masonry`, the
  settings round trip, styles for the tile's parts in any proportions.
- Tests: the settings store reads and writes the third value and an unknown one falls back; the page shows three buttons
  and the chosen one is "on"; the session remembers it; follow the existing tests for the two layouts.

### Task 5: headless check, documents

Depends on: 3, 4.

- Headless check as for #74 and #76 (described in the design's "As built" parts and `CLAUDE.md`): the built exe from a copy
  of the build output, `DIFFUSIONNEXUS_STUDIO_DATA` set for that process only to a scratch folder `…\scratchpad\g84`,
  about 6,000 generated pictures of mixed proportions (portrait, square, landscape, a few panoramas and very high ones) and
  some videos, a few of them rated NSFW and some unchecked. Show, with numbers:
  - no two drawn tiles overlap, none lies outside the wall, the columns fill the width (measured in the page);
  - scrolling from the top to the end in steps: **no tile that stays drawn moves** when blocks are swapped (note each drawn
    tile's place within the scrolled content before and after every step), and there is no seam (the gap under every tile
    that is not the last of its column is the gap);
  - a jump to the end and scrolling back up: where seams are, and that the view does not jump;
  - the window made narrower and wider, and the size slider moved: the wall is laid out anew, the first picture in view
    stays in view;
  - grouped by day: each group its own wall under its heading;
  - how many tiles are drawn at most, and how long a `NearAsync` takes;
  - selection by click, Shift-click and Ctrl+A, a double-click into the viewer and back, the star, "Show" on a blurred
    tile, a switch of the content mode, a switch between the three layouts and back: all as in Grid;
  - a tile can still be dragged (`draggable`), and a block's box takes no click from a tile it overlaps.
  Screenshots into `…\scratchpad\g84\shots`: the wall at the top, in the middle, a seam after a jump, narrow window, large
  and small tile size, grouped, SFW mode with blurred tiles, a selection.
- **No Ctrl+C in the headless run, no drag, nothing that reaches the real clipboard, Recycle Bin or mouse.**
- `CLAUDE.md` ("Gallery", and the shared grid's part) and the "As built" part for #84 in the milestone design: the rules,
  what was checked with which numbers, the known limits, and what was never exercised (Studio's real window).

## Done means

All five tasks committed and pushed, build 0 warnings, all tests green, licence gate green (153 entries, nothing changed).
No pull request: the session that handed this over opens it after #81 is merged.
