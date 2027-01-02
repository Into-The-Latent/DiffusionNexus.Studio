# DiffusionNexus Studio — Project Context

The Electron.NET + Blazor rebuild of DiffusionNexus. It runs alongside the old Avalonia app
(`Little-God1983/DiffusionNexus`) while features are rebuilt. Design documents:
`docs/superpowers/specs/`, plans: `docs/superpowers/plans/`.

## Build, test, layout

```powershell
dotnet build DiffusionNexus.Studio.slnx
dotnet test  DiffusionNexus.Studio.slnx --no-build
$env:STUDIO_TESTS_CHECK_SETS = 'X:\copies'; dotnet test tests/DiffusionNexus.Studio.Electron.Tests -c Release --filter CheckRealSets  # opt-in: the dataset check's limits (#139), a folder with copies of real datasets
$env:STUDIO_TESTS_TAGGER = 'X:\tagger'; dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter TheRealModel  # opt-in, once: the real tagger (#82), a folder with model.onnx and selected_tags.csv
dotnet test tests/DiffusionNexus.Studio.Electron.Tests -c Release --filter CheckRealCaptions  # opt-in: captions against pictures (#141), with both variables above; the first run takes about 15 minutes
dotnet test tests/DiffusionNexus.Studio.Electron.Tests -c Release --filter CheckRealRatings   # opt-in: the rating (#200), with both variables above and what the line before has kept: a damaged set is never rated higher
foreach ($t in Get-ChildItem Scripts/Tests -Filter *.Tests.ps1) { pwsh -NoProfile -File $t.FullName }   # script tests, exit code = failures
pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check                                                     # licence gate
dotnet run --project src/DiffusionNexus.Studio.Electron                                                 # opens the Electron window itself
```

| Project | Role |
|---|---|
| `src/DiffusionNexus.Studio.Core` | Framework-free: settings, content mode, selection, the library's rules and plain data (`Library/`), everything that reads or writes dataset folders (`Datasets/`), reading the gallery folders, their favorites files, and filtering, sorting and grouping the files (`Gallery/`), the log (`Logging/`) |
| `src/DiffusionNexus.Studio.Data` | Everything EF: Studio's SQLite library, the import from the old app, the library queries |
| `src/DiffusionNexus.Studio.Civitai` | The one door to Civitai's API: client, gateway (pacer, cooldown, cache), DTOs, link parser, `CivitaiNsfw`, the base-model catalog; a port of the old app's. `Training/`: what a training there costs (#182) |
| `src/DiffusionNexus.Studio.Downloads` | The one way in for downloads: the queue, its file, the transport seam, the kind handlers, `Civitai/` (offers, LoRA handler, `Browse/`: the searching of Browse Civitai) |
| `src/DiffusionNexus.Studio.Engine` | Studio's own ComfyUI (#117): the check of the PC, the installation (Installer SDK), the process, the caption runs. No UI |
| `src/DiffusionNexus.Studio.Electron` | Electron.NET + Blazor Server host, updater, the shell, pages |
| `tests/DiffusionNexus.Studio.Core.Tests` | xUnit |
| `tests/DiffusionNexus.Studio.Data.Tests` | xUnit, on temp-file SQLite databases |
| `tests/DiffusionNexus.Studio.Civitai.Tests` | xUnit: the old app's Civitai tests, ported |
| `tests/DiffusionNexus.Studio.Downloads.Tests` | xUnit: the queue on a fake transport and temp folders; the offers on a fake client |
| `tests/DiffusionNexus.Studio.Engine.Tests` | xUnit: the engine on fake programs, a fake ComfyUI and temp folders; nothing is installed or started |
| `tests/DiffusionNexus.Studio.Electron.Tests` | xUnit + bunit: updater, shell, pages, mockups |

- .NET SDK pinned in `global.json` (10.0.405). All projects `net10.0`, Nullable + ImplicitUsings.
- **The Installer SDK comes from GitHub Packages** (`nuget.config`, source `github-littlegod`, #43): a restore needs the
  environment variable `GITHUB_PACKAGES_TOKEN` (a PAT with read:packages on Little-God1983; set as a user variable on the
  owner's PC). In the workflows every step that restores, builds, tests or runs the licence gate maps the repository secret
  `PACKAGES_READ_TOKEN` to it, and build/release check first that the secret is there. Dependabot has no registry entry for
  the feed (the installer repo has none either), so its runs cannot update the SDK package.
- Test packages: xUnit 2.9.3, Moq 4.21.0, bunit 2.15.2, FluentAssertions **7.2.2 (never 8.x: commercial licence)**.
- After every change: build with 0 warnings, then run the tests.
- `dotnet run` starts Electron and opens a window: move it to the BenQ monitor before looking at it.
- **A test run of the app gets its own data folder:** set `DIFFUSIONNEXUS_STUDIO_DATA` to a full path (`StudioPaths`). Never
  run a check on the owner's settings, library or datasets; copy a dataset for it.
- Branches: `main` plus `feature/`, `bugfix/`, `hotfix/`, merged by PR. There is no `develop`.
- CI: `.github/workflows/build.yml` (script tests, licence gate, build, test) on pushes and PRs.

## The shell

Slice 2 (design `docs/superpowers/specs/2026-12-07-app-shell-design.md`).
- **The window's title bar is the app header** (`Services/MainWindowOptions.cs`: hidden title bar +
  title-bar overlay, 38 px). The header drags the window (`-webkit-app-region: drag`); anything
  clickable in it must be `no-drag` (see `.bar` in `wwwroot/app.css`), or the click moves the window.
- **Start-up screen (#28):** something is on screen from the moment Electron is up.
  - `Assets/Branding/splash.html` is named by `ElectronSplashScreen` in the csproj. Electron.NET copies
    **only that one file** next to its host and shows it in a transparent 800 × 600 window until the
    first window is created. So the page carries everything itself: the cat is embedded as data, and it
    has no script, style sheet or link (`StartUpScreenTests`).
  - Electron.NET closes it the moment the main window is **created**, not when it is ready. The main
    window is therefore created visible, in the page's background colour
    (`MainWindowOptions.PageBackground` = `--bg` in `app.css`; keep the two the same). Hidden until
    ready, it left the desktop empty for 0.6 s. The undocked viewer window has no start-up screen
    before it and stays hidden until its page is painted.
  - **The card fades out by itself after 60 s** (`give-up` in the page). Electron.NET's window for it
    cannot be closed, stays above every window and goes away only when the main window is created;
    without the fade, a .NET part that fails before its window would leave the card on screen for good.
  - Not in our hands (Electron.NET's `main.js` builds that window): it can take the keyboard focus for
    the moment it is up, and it is centred on the primary screen.
- **Layout:** `Components/Layout/` holds `MainLayout`, `Sidebar`, `AppSearchBox` and `ShellFooter`.
  - The header's middle part belongs to the page: `<PageHeader Title="…" />`, or a page's own
    `<SectionContent SectionName="@MainLayout.HeaderSection">`.
  - A page that keeps state in its header (the base-model filter) passes **one stable `RenderFragment`**
    (`ChildContent="Header"`, a property that makes the fragment once and keeps it in `_header`, as
    `LoraViewerPage` does). The section outlet keys its content by the fragment instance, and inline
    markup makes a new one on every render, which rebuilds the whole header: the open panel goes, and its
    input loses its focus and text.
  - Header parts with the class `gives-way` disappear below 1,090 px with the sidebar open. The header must
    fit 1,000 px (the smallest window), sidebar open or collapsed.
  - The shell CSS is global in `wwwroot/app.css`, because section content and `NavLink`'s `<a>` never
    carry a scope attribute.
- **Studio's look is the goggles cat, never the installer's artwork**, so the two apps can be told
  apart: the app icon, the setup wizard's pictures (`Assets/Branding/`, how they are made is in the
  Icons comment of the `.csproj`) and `<AppLogo />` beside the app name in every window's header.
  A new window puts `<AppLogo />` in its header too.
- **`Services/NavItems.cs` is the one list of sidebar entries.** The sidebar and the search both read
  it. A planned entry is shown dimmed, is not a link and is not in search. The groups (owner, #44): Train (Datasets,
  Training) · Models (LoRA Viewer, Browse Civitai) · Images (Gallery, Image Comparer) · Create (Recipes, Image Editor, Workflows)
  · the foot (Installer Manager, Updates, Settings).
- **One search box for the whole app** (#29, design `docs/superpowers/specs/2026-12-13-one-search-box-design.md`;
  owner decision): `AppSearchBox` in the header. **A page with a list registers for narrowing and never draws a
  search box of its own.**
  - It does two things at once: the list under it finds pages, datasets and LoRAs from everywhere, and 200 ms after
    the last key the page in front is narrowed, if it has a list.
  - `SearchIndex` asks every registered `ISearchSource` (one per kind), applies the content mode centrally and
    answers in groups. The list is complete on every page, also for what the page shows itself.
  - `PageSearch` (scoped: one per window) links the box and the page. The page calls `Register(kind)` in
    `OnInitialized`, before its first render, filters by `Text`, and shows `SearchNote` while there is a text. Another
    path clears the search; `Open` hands a text ("Show all") or a picked item over to the opened page.
  - **The same match rule in the source and on the page** (`LoraCardFilter.Matches`): the number in the list and the
    one in the page's note must agree. What else hides matches (the base-model filter) is said in the note.
  - **The Gallery** (#76, `SearchKind.Gallery`) narrows by file name on its own page. Other pages' lists get one row, "Search your
    gallery for …" (`GallerySearchSource`, a hand-over like "Search Civitai for …" and just before it), never a row per file: there
    are tens of thousands, their names are machine-made, and only the window's session knows which are NSFW.
  - **The Image Comparer** (#113, `SearchKind.Comparer`) narrows its strip by file name. It has no group in the list: its pairs are only on its page.
  - The input uses `@bind:get` / `@bind:set`, never `value` + `@oninput`: only a bind tells the renderer what the
    browser shows, so a late answer cannot put an older text back. A key renders the box alone. The prerendered box is
    disabled: the circuit's first render replaces it, and what was typed into it would be lost.
- **`wwwroot/shell.js` is the pages' only JavaScript file** (Electron's main process has `ElectronHostHook/`, #81, #191)**:** Ctrl K (into the search box), Ctrl+Shift+N (content mode),
  Ctrl+A inside a `.sgrid` only stops the browser selecting page text (the grid selects in C#), scrolling a row or
  a tile into view, keeping a list's scroll place per window (`keepScroll`: Browse Civitai, Recipes, Gallery), measuring a windowed
  grid (#74), dropped files, holding a caption box where it is (`holdPlace`, #163), the Image Comparer's stage, rows and self-hiding bar (#113), a dialog's
  focus, the window's focus coming back, and the last text box when the window closes. Ctrl K focuses the box in the script itself: through C#, a key typed during the round trip is lost.
  - The one allowed inline handler is the `onerror` class swap on a picture (`LoraTile`, `LoraPictureStrip`,
    `DatasetThumb`, `CivitaiCard`, and the download dialog's `ModelHead`, #63), which shows "No preview" when it fails to load. A Blazor handler would
    cost one event handler per tile and a round trip per failed picture. No other inline script. A video has the Blazor handler
    all the same (#93): it is how the page hears that the preview has to be made.
- **"Datasets" in the sidebar leads back** to the dataset, version and step that were open last in this window, when it is clicked on another page (#164); from inside the module it leads to the list. `Sidebar` keeps the address, nothing is saved. For 400 ms after such a return it still leads there, or a double-click would end at the list.
- **The sidebar's collapsed state** is in the settings file. The store saves one field at a time
  (`SaveChannelAsync`, `SaveSidebarCollapsedAsync`), each writing only its own key under one lock, so
  the channel and the sidebar state never overwrite each other, not even a channel value this build
  cannot read. A file without a channel key is Stable without a reset.
  - The LoRA Viewer's sort order (`loraViewerSort`, #30) saves itself on every change, like the sidebar and the
    content mode; only its base-model filter has a button ("Save filter"). Both owner decisions.
  - The one save that writes several keys is the import's `SaveImportedIfAbsentAsync`: one locked
    write that fills only keys that are absent, so "only where absent" is atomic.
  - Reads take the same lock as the saves, so this process never reads while it moves the new file
    into place (Windows refuses the move then). A save retries a short moment when another process
    holds the file (antivirus, a second Studio), and so does a read that meets a sharing violation.
- **Content mode (SFW / NSFW)** (slice 3, design `docs/superpowers/specs/2026-12-07-content-mode-switch-design.md`):
  **one switch for the whole app, no per-module toggles or overrides, ever** (owner decision).
  - `IContentModeService` (Core) holds the mode and the start setting (`contentMode` / `startMode` in
    the settings file). The header pill `ContentModeSwitch` and Ctrl+Shift+N (`shell.js`) change it. The shortcut first leaves the field that has the focus, so
    that a text which is saved on `change` (a caption) is saved. It does not leave what holds nothing unsaved: the search box, the box of the Tags panel, any checkbox (#83).
    **A new text box that acts on every key and needs its focus after the switch goes into that list.**
  - Every list, search and viewer filters through `ContentRules.Filter`; a module only says what NSFW
    means for its items. SFW **hides** what is NSFW (never blurs it), so hidden items cannot be selected or sent.
  - **The one thing it blurs that is not known to be NSFW: a gallery file nobody has checked** (#89, the owner on 2026-12-22: "In SFW
    Mode blurr unrated Images with the options to unblur and a hint why they are blurred"). It counts as a shown picture everywhere;
    only how it is drawn changes, and the user can unblur it ("Gallery" below). The guards against dragging hold for it too. The Image Comparer
    does the same, and blurs both pictures of a pair when nobody has checked one (#113).
  - **The exceptions: what the user asked for himself is shown** (the owner on 2026-12-21: "The user should be in
    control of the app… definitely show it"). The four below; only the first two blur, the last two mask, and no other place does either. Their blurred
    picture is never sharp in SFW mode **and never draggable** (a drag picture is the image's own bitmap without the CSS
    blur: `draggable="false"` on the blurred `img`, `-webkit-user-drag: none` as the second guard), and no hover, focus or
    click takes a blur away. A picture that is not blurred keeps its drag (the recipe's in NSFW mode, as before #66).
    - **Browse Civitai** (#63): a model whose link the user pasted is shown in SFW mode though it is NSFW
      (`BrowseVisibility.IsShownThoughNsfw`), with its safe picture, else its picture blurred (`.bc-blur`), an "NSFW"
      badge and a line above the cards. **A link is a Civitai address, never a typed bare number** (review round 2: a
      number is looked up as a model id and as a version id and can find a model nobody asked for; its NSFW models are
      hidden and counted; `BrowseResult.IsPastedAddress`, `BrowseSearch.IsAddressLookup`). The card's and the dialog
      head's `img` are never draggable (review round 2). Nothing else on Browse blurs: a text search still hides and
      counts NSFW models. The search box's row of that link is shown too (`SearchEntry.AskedByLink`): it says "NSFW"
      after the name and has the safe picture or the grey icon, never a blur.
    - **The recipe page** (#66, "Blur, prompt on a click"): the recipe of a pasted picture link rated NSFW or not rated is
      shown guarded in SFW mode, its picture blurred (`.rc-blur`) and its prompt closed until "Show the prompt" ("Recipes"
      below). The Recipes page (`/recipes`) still hides and counts such recipes: a list, not an item asked for by name.
    - **A recipe's "LoRAs and models used"** (#66, the owner's choice): in every recipe, also a safe picture's, SFW mode
      lists the NSFW models too, each with an "NSFW" badge and its safe picture or none; nothing there is hidden or
      counted as hidden, because "Download the missing" must download all that is missing. **Their names are masked**
      with `NsfwMask` until "Show the names" or "Show the prompt" (#69, the owner on 2026-12-21: "yes mask the names in
      the recipe too"; details under "Recipes").
    - **The Downloads panel** (#65, the owner on 2026-12-21: "how about we show the first 2 letters and then a NSFW
      label"): the panel (Queue, Waitlist, Finished), its footer cell and its questions **mask** an NSFW download or
      waitlist entry in SFW mode, never hide it: everything there is something the user put there himself, and he
      must be able to watch, pause, cancel and remove it. `NsfwMask` (Core) is the one mask: the first two text
      elements of the name and "…" (`Mihaila Krea` → `Mi…`), then an "NSFW" badge; no picture and nothing else that
      names the model (details under Downloads). Every count there includes the masked ones; the panel has no "N
      hidden by SFW mode" any more. The panel and the recipe page (#69, above) are the two places that mask: Browse
      Civitai, the LoRA Viewer, the Gallery, Datasets, the search box, the Recipes page (`/recipes`) and the notices keep
      their rules.
  - **The Gallery** (#75) hides what the user marked NSFW or the tagger rated so, and shows what nobody checked, blurred (#89), with the
    number on the page. It shows no picture at all in SFW mode while Studio's library cannot be asked ("Gallery" below).
  - Wherever SFW hides something, the page says how many ("N hidden by SFW mode").
  - Content made from NSFW content is NSFW (a copy, a new version, an image sent on).
  - Search entries carry `IsNsfw`; `SearchIndex.Find(query, mode)` filters centrally, before it counts. An entry with
    `AskedByLink` (a pasted link's own row, #63) is never hidden and never counted as hidden.
- **Selection** (slice 4, design `docs/superpowers/specs/2026-12-07-shared-selection-design.md`):
  every selectable list uses `SelectableGrid<TItem>` + `SelectionModel<T>` (Core) + `SelectionBar`
  (`Components/Grid/`). **No module handles selection clicks or keys itself.**
  - Explorer clicks: click / Ctrl / Shift (replaces with the range) / Ctrl+Shift (adds); a hover
    checkbox; Ctrl+A, Esc, Ctrl+C; double-click opens; a click on empty space does nothing.
  - The grid gets the visible items (already through `ContentRules`) and calls `SetItems`, so hidden
    items leave the selection. Layouts: Grid, Showcase, and Masonry in a windowed grid ("Masonry" below).
  - **Two callbacks for the module's own keys, both optional** (#79): `OnCopy` (Ctrl+C, only with a selection) and `OnOtherKey` (every key the
    grid has no use for, without Ctrl or Alt: Delete, 1/2/3). A grid whose page passes neither does nothing for them. `OnOtherKey` comes for
    every key that is held; a page with many tiles passes it an `EventCallback` without a receiver, as the Gallery does, or each one draws
    the page. The grid hears the keys of everything inside it: a text box in a tile would need its Ctrl+C for itself.
  - **Dragging a tile out** (`OnDragOut`, #81, optional): only with it does a tile carry `draggable="true"`; without it the grid's markup is as
    before. The browser's own drag is always cancelled (it would take the small preview along), and the page hands the files over ("Gallery"
    below). A drag selects and opens nothing: the click the browser sends at its end is ignored, that one alone.
    - The browser gives a drag to the **next draggable element around the mouse**, not to what was pressed. So what must not start one has to be
      draggable itself and cancel it: the checkbox is, and a tile's tools are with `TileTool InDraggedTile="true"`.
  - Buttons inside a tile go in `TileTool`, so they never select the tile. A tile's buttons share one
    `TileTool` (with ~1,800 LoRA cards, one per button was ~5,400 components more).
  - The grid caches each item's click, double-click and checkbox handlers while the item is in `Items`
    (by reference, pruned when `Items` changes), so a render sends no new handler IDs for untouched
    tiles, and it renders only for a selection change or new parameters: one grid render per click.
  - The bar takes the model (`<SelectionBar Selection="_selection">`) and reads count and total from
    it. The page re-renders through the grid's required `SelectionChanged` (`"() => { }"`), never by
    subscribing to the model. Items must be distinct (comparer and `Equals`) and the same instances
    from render to render.
  - **Headings between the items** (`HeadingBefore`, #49: the Recipes page's day groups): a text for an item draws a heading
    before it across the whole row (never an item: not counted, selected or focused; a range, Ctrl+A and Esc span it).
    A heading and the tiles under it sit in a `div.sgrid-group` (`role="group"`, labelled by the heading, `display:
    contents`, so it takes no part in the layout); the heading itself has no ARIA role, because a heading is not allowed
    inside a listbox. One grid and one model for all groups; a grid without the parameter renders exactly as before.
    **A group's `@key` is its heading's text unless `GroupKeyBefore` gives a stable one** (review round 2): a heading that
    holds a count ("Today · 3 recipes") passes the group's name ("Today"), or every change of the count rebuilds the group
    and every tile in it.
  - **Windowed** (`Windowed`, #74: the Gallery's tens of thousands): the items are cut into blocks of 120 (never across a
    heading). Near blocks hold their tiles and have no box (`display: contents`); a far block is one empty element of about its
    height, so the scroll bar covers the whole list. **C# decides what is drawn, `shell.js` measures** (`windowGrid`,
    `NearAsync`): drawn from two screens away, dropped from three, and it calls only when something is different.
    - The selection still holds every item: Ctrl+A, "Select all N", ranges and the viewer work on tiles that are not drawn.
    - `Prepare` gets the items of blocks that are about to be drawn for the first time; they are drawn when it is done. **Its token is
      cancelled when other blocks are wanted meanwhile**, and a cancel is no error (review round 1: a fast scroll read nearly
      every picture it passed, and the view stayed blank until the last). A new `Items` instance hands the drawn ones over again.
    - One press of End reaches the last tile: the script jumps there itself (the browser glides to where the end was at the press) and
      keeps a grid at its end there after each swap, because the far blocks' heights are estimates.
    - **Swapping a block must not move the tiles in view:** a near block after a far one starts where its first tile belongs in
      its row (`--place` in columns, the measured `--lead` in Showcase, `--break` after a jump; app.css says how). bunit does not
      see any of it: check a change of it in a real browser, headless (the plan of #74, task 6).
    - `keepScroll` keeps a windowed grid's place by its first visible tile, not by the scroll offset.
    - A grid without `Windowed` renders exactly as before.
  - **Masonry** (`GridLayout.Masonry`, #84, plan `docs/superpowers/plans/2026-12-23-gallery-masonry.md`; the Gallery's third layout): columns of one
    width, each picture in its own proportions, one from 1.25 on two columns wide, but only where no column of the wall ends more than a quarter column above its
    place there: a hole beside it, or a column landscape pictures alone would never ask for (else one column; no other pair is tried). Only a windowed grid draws it; any other draws Grid.
    - **C# lays it out, not the browser** (`MasonryLayout`, pure): only then does the grid know how high a block is that it does not draw. A tile is
      placed absolutely in its block. `MasonryLayout.Gap` and the `gap` of `.sgrid` are one number: change both.
    - **A block is a real box here, with the same height and margin near and far**, so swapping blocks moves nothing. The boxes overlap where one fills the
      notches of the other: they take no mouse (`pointer-events: none`), their tiles do.
    - **A wall grows in both directions from where the user landed.** A block goes on from the column ends of the block before it (its skyline) when that one
      is laid out, and rises into it by a negative top margin. Else, when the block after it is laid out, it is laid out **backward**: the same
      placement upside down, from its last picture to its first, on that block's upper edge (its roof), and sinks into it by a negative bottom margin of
      its own. The block after it is never touched. Without either neighbour it starts flat.
    - Of two negative margins that meet the browser takes the greater one, not the sum: a block that later goes on from one that sinks always rises at least as far
      (`AWallThatGrewInBothDirections…` holds it).
    - **A layout is kept** as long as the columns and the list up to it stay the same (a tile size that changes no column moves nothing), and is never made anew because a neighbour became known:
      tiles in view must not move. Another list drops the layouts from the first block that holds something else (what is above a deleted picture
      stays where it is); another shape of a picture (a new file is drawn before its size is read) lays out its block anew, and those that went on from it.
    - **A group's first block always starts flat**, also when the block after it is known: its upper edge is a straight line.
    - **A block between two edges that stay fits both** (`LayOutBetween`, #97): laid out downward, or as a group's first, while the block after it belongs to a wall that is
      on the page. Its middle pictures get one column each, so that the columns end where the wall below begins, and take up the rest: **they are up to an eighth higher or lower than
      their picture's shape** (2 to 6 % as a rule, more in very wide windows; cropped by `object-fit`). No picture of the middle is wide, so each landscape one in it has its price (`WorthAWideOne`): fitting to the last percent made
      whole blocks narrow. In a gallery with many landscape pictures such a block keeps 70 % of its wide ones in seven columns and half in 17; where they are few, fewer. Only such a block has both a rise and a sink, or a flat top and a sink. Before it, a whole way back up after End left a hole of up to 850 px.
    - **A kept wall that is not on the page gives way to the wall coming down** (review round 1): when a block is laid out downward and reaches an older wall that does
      not go on from it, that whole wall is forgotten and laid out anew from there. **A wall of which one block was drawn and stays drawn never gives way;** the block above it fits it.
    - So **there is no seam, from the top down or from below up:** the most that is free above a picture is the quarter column beside a wide one.
      (Above some 12 columns, with very flat pictures and very high ones together, a fitted block may leave more; above some 25 also with ordinary ones.)
    - **A list that starts anew is drawn from its first block** (`StartsAnew`, Masonry only), with as many blocks as hold 240 pictures: the page passes the identity it gives `keepScroll` (one place builds it),
      and with another one the grid forgets every wall, instead of laying out the places it had drawn. The old place must not come back before `keepScroll` has
      moved the page: it counts as another cut, so no report on its way is taken and what was being prepared is dropped, and the script goes to the top for the
      new `data-anew` **in the same task as the markup**, before it measures or anything is painted. In Grid and Showcase the parameter does nothing.
    - A flat picture in one column is a quarter of a column high: **whatever is added to a Gallery tile needs a look at 120 px** (the `@container` rules in `app.css`).
    - **Only a drawn block follows another shape of its pictures.** One above the view that did would move what goes on from it in the view.
    - **The width comes from the script** (`NearAsync`'s fifth argument), and nothing is drawn before it is known. It is taken from a report of an older
      cut too, because the script sends it once. Another width is held like another tile size: the first picture in view stays.
    - Nothing is rounded inside the sums. A tile's edges are rounded when its style is written (`MasonryColumns.BoxOf`), and a block starts a whole number
      of px below the one before it; columns that end within 0.001 px of each other are equal, or the last digit of a sum would pick the column.
    - `scrollbar-gutter: stable`: a wall that just fits would lose its scroll bar, grow with the width, get it back, and so on for ever.
    - What far blocks above the view are taken for changes as others are laid out; that the view stays put then is the browser's own scroll anchoring.
      bunit sees none of it: check a change in a real browser, headless (the design's "As built" of #84 says what to measure).
  - **`TileSize`** (#76, px): the row height in Showcase, the least column width in Grid (`--tile` on the grid's element, read by
    `.sgrid-grid` and by the page's own rule for it). Null: as before. In a windowed grid the script takes another size, and another
    `keepScroll` identity, for another list to measure; it holds the first visible tile in view from the first change of the size
    until the user scrolls. Another grouping cuts other blocks: what is drawn is then the same places in the list, not the same
    block numbers (twenty days drawn as twenty blocks of 120 were 2,400 tiles). **A block's number is only true of one cut** (review
    round 1 of #76): the grid's element carries the number of its cut (`data-cut`), the script sends it back with what it measured,
    and `NearAsync` takes nothing of an older one; the script is told of every cut and measures again.
  - The bar's frame ("N selected", "Select all N", "Clear") is always visible; module tools go in it:
    `DestinationMenu` (destinations only from `Destinations`; the Gallery's "Mark as…" too), `RatingBar`, `FavoriteToggle`.
- **Image viewer** (slice 5, design `docs/superpowers/specs/2026-12-07-image-viewer-design.md`): every
  `SelectableGrid` of pictures opens `ImageViewer` through a `ViewerLink<TItem>` (`Services/Viewer/`);
  **no module draws its own viewer.**
  - Panels come from what an item implements: `ICaptionedItem`, `IGenerationInfoItem`, `IRateableItem`,
    `IFavoriteItem`, and for `ContentPanel` (#75) `INsfwMarkItem` and `IContentTagsItem` (with `IViewerItem` as the base). A caption and
    a rating are set on the item, and the page that opened the viewer saves them (`ViewerLink.Edited`). **A mark, a star (#77) and
    "Show picture" (#89) are only asked for** (`ViewerLink.MarkRequested`, `FavoriteRequested`, `UnblurRequested`), for the picture the
    click was made on: the page decides what the item says. One within 400 ms after another picture came on screen is ignored
    (`ViewerSession.RequestMark`, `RequestFavorite`, `RequestUnblur`): the second click of a double-click. S does nothing while it is held.
  - **A blurred picture** (#89, `IBlurredItem`; an item without it is drawn as ever): the viewer blurs it (`.viewer-blur`, which grows with
    the stage), says why (`ViewerWords`) and has the button "Show picture" / "Show video". While it is blurred there is no zoom, no
    `<video>` element (it would show its first frame), and in place of the generation data one sentence, also when the data is known.
    **A new panel that says what is in a picture has to be left out for a blurred one too.** The viewer asks once per render, **first for the
    picture, then for its flag** (review round 2): the session sets the blur before it puts a new file into the item, so whoever reads in
    this order never draws a new picture without its blur. The tile does the same.
  - **A picture that cannot be loaded says so** (review round 2 of #89): "This picture cannot be shown right now: its file has changed or is
    gone." The stage draws a background, which says nothing; a hidden `<img class="viewer-probe">` of the same address does, by Blazor's
    `@onerror`. The sentence is about one address: another one, or another picture, starts anew.
  - **A note of the viewer is about one picture, or about none** (review round 2 of #77; `ViewerSession.ShowNote(note, about)`): one about a
    picture goes with the first list that does not hold that picture, and is not shown at all when it is not listed any more. Why a
    picture left ("… is hidden by SFW mode"), which `SetItems` writes itself, goes with the very next list, also when the picture is
    back in it (review round 3). So in SFW mode no note names what a filter or a
    deletion took away before. Pass the item with every note that names a file or a folder. A page whose `whyGone` names pictures also
    calls `ViewerLink.GiveItemsAgain` after a switch of the content mode that changed no list, as the Gallery does. Whether the viewer
    has the list of a mode is decided by the mode of the view that was drawn, never by the service's: another window may switch it
    while the list is handed over.
  - **How the picture was made** (#78, `GenerationPanel`) is `GenerationInfo`, which is null as long as it was not read: then there is
    no panel. A row only for what was read, never an "unknown"; blank text is nothing; `Note` is one sentence in place of all rows.
    CFG, guidance and denoise have up to three decimals and no zeros nobody wrote; `NaN` and infinities are no value
    (`GenerationInfo.IsNumber`). `GenerationLora.Weights` comes ready for the screen ("0.80").
  - "Send To…" (#80) gives the viewer the keyboard focus before it asks the page: the menu's entry is gone by then, and a dialog gives the focus
    back to what had it when it opened. It is about the picture it was clicked on: when another one is on screen after that, nothing is sent.
  - An item that is an `IDeletableItem` has "Delete…" and key Delete in the viewer (datasets, and the Gallery since #79). They only ask; the page's
    dialog lies above the docked viewer, and for an undocked one the main window comes to the front.
  - `CopyButton` says "Copied", or "Not copied" when the clipboard throws: an error nobody catches in an event handler stops the window.
  - Key M and "Hide details" hide the side for as long as the viewer is open, in both windows (`ViewerSession.IsSideHidden`); nothing
    is saved. The side is only out of sight, so
    what stands in the caption box stays. The viewer hears the keys of everything inside it: **a text box that is added to the
    viewer has to stop its keys** (as `CaptionBox` does), or an "m" in it hides the side and a "1" rates the picture.
  - Docked by default (`DockedViewerHost`, an overlay in `MainLayout`; only the SFW pill and the Windows
    buttons stay usable). Undocked through `IViewerWindowHost`: its own Electron window on
    `/viewer/{id}` (`ViewerLayout`).
  - Grid and viewer follow each other. A different list (another dataset version) closes the viewer: the
    link lives in the component that owns the grid.
  - `ViewerSession` is shared by two Blazor sessions; events are marshalled with `InvokeAsync` (the link's
    dispatcher). `ElectronDetection.IsActive` is the safe Electron check (the library's throws in tests); it is about the build, not
    about whether Electron runs (#79).
- **Downloads in the shell** (#43): the footer's `DownloadsFooterCell` (what downloads, left, speed, "N failed"; it renders
  itself on the queue's events; it counts every job and every waitlist entry, #65) opens `DownloadsPanel`, a column right of `<main>` in `.body` (390 px, 340 px under
  1,100 px), per window through `DownloadsPanelState`. `MainLayout` renders the one `DownloadDialog` while `DownloadPrompt`
  has one, and the toast "N downloads added" with "Show". The docked viewer covers the panel as it covers the page.
- **The footer is one line, whatever is in it** (#151): every cell keeps its width, and what downloads is cut short when it gets too full. A new cell needs a look at 1,000 px with all others filled.
- **The console in the shell** (#99, "The log" below): "Console" in the footer opens `ConsoleDrawer`, 250 px between `.body` and the footer, per
  window through `ConsolePanelState`. The page gets lower, nothing is covered. **Whatever is fixed to the window's lower edge adds
  `var(--console, 0px)` to its `bottom`** (the docked viewer, the toasts), and in a low window the sidebar scrolls.
  - It has a tile for Studio's own log and one for each installation (#170, `ProgramTiles`): a click shows what that program writes, live (`ProgramView`), a second one Studio's log again. **The two never mix:** what a program
    writes is read from its own file, and never gets into the log, its counts or an export.
  - The footer's counts of warnings and errors are filled badges (#107; as coloured text the owner had not noticed them). CSS alone draws them,
    the sign too (`::before`, with an empty spoken text): the button's text stays "1 warning".
- **Shared parts** (`Components/Shared/`, #36): `Dialog` (the one modal frame: every question that blocks the page uses it; one
  that goes busy keeps the keyboard focus inside itself, `dnShell.keepDialogFocus`, so Esc and Tab go on working, and one whose button goes with its own click gets the focus itself, #166; Tab never leaves it, or the next key would change the page behind it: `stopsOf` in `shell.js` counts a group of radios as the
  one stop it is for the browser, and `DialogKeysTests` runs it in Node),
  `PopMenu` (the "⋯" menu, one per page), `Toast` (what was just done; one per page, or two lie on top of each other),
  `DropArea` (files from Explorer; with `OnRightPaths` it takes them in two halves, #113), `CaptionBox` (as high as its text, by CSS alone), `WorkProgress` ("12 of 160"). A page that shows the disk looks again on
  `WindowFocus.Returned`.
- **Mockups:** `Components/Mockups/` and `Mockups/` hold the sample-data pages. Every mock page shows
  "Mockup: sample data", and every mock button says "Mockup: this would …".
  - The Gallery is real since #74; its sample store went with its page, so `AddStudioMockups()` registers nothing right now.
  - Nothing outside those folders may use them, except the `AddStudioMockups()` call in
    `Program.cs` and `DependencyInjectionTests`.
  - A real module replaces its mock page; when none are left, delete both folders, that call, and
    the "MOCKUP pages" block at the end of `wwwroot/app.css`.

## The log (Unified Console)

#99 (plan `docs/superpowers/plans/2026-12-23-unified-console.md`, design `docs/superpowers/specs/2026-12-23-unified-console-design.md`).
**Every new feature writes its steps into it, from its first line.** The user reads it in the drawer, exports it, and it is kept in
`…\logs\studio-YYYY-MM-DD.log`.

- **How to log:** take an `ILogger<T>` (built by hand: an optional last argument, null logger as default) and use the helpers of
  `Core/Logging/LoggerNotes.cs` only: `Info`, `Warning`, `Error`, `Debug`, and `Step` for whatever takes time (`Done`, `Failed`, `Stopped`:
  "X: done in 2.1 s (5,300 files)"). Its "X: started" is what is found when something hangs.
- **Whoever catches an error and goes on writes a warning where he catches it** (review round 1). Most parts of the start do, so that Studio starts
  all the same: the start's line for a part says "finished", never "done" (`StartUp.RunAsync`), because it cannot know.
- **The message is fixed words and numbers; everything from outside is the detail** (a name, a path, a title, a URL, a search text, an
  answer, an exception's text). In SFW mode the screen and "Copy" show the messages alone (the owner, 2026-12-23); the file and an export have
  the details in both modes. A line that does not come through the helpers (the framework's, a library's, `LogWarning` of our own) is taken
  for all detail and says only "ASP.NET Core reported an error.".
- **Levels:** Error: what the user asked for failed. Warning: something did not work and Studio goes on. Info: a step the user would recognize.
  Debug: for finding a fault. **Never a line per file at Info:** one per batch or run, the refused ones listed in its detail (`LogText.List`
  cuts after 50). What is tried again and again (a save every 5 s, a picture per tile) says its first failure only (`FirstOfARow`).
- **What a repeated look finds again and again is said when it gets worse, not per look** (#107): the Gallery looks at its folders at every focus
  of the window, and a warning each would fill the console and let the footer's count climb by itself. Whoever looks remembers what the last
  look found (`GalleryList.SayUnread`): the same thing in another order or case is nothing new, **fewer than before is no warning** (review
  round 1: removing dead folders one by one would count up), a look that failed says nothing and forgets nothing, and one Info says when it
  is over, in words that are true however it ended ("… that is switched on can be read now": come back, removed or switched off).
- **No key gets in, by its value:** `LogSecrets` replaces every key `ApiKeys` handed out or was given, wherever it stands in message, detail or
  exception, also as an address or JSON writes it. `ApiKeys` and `ApiKeyCheck` cannot be made without it. Whoever gets a secret from anywhere
  else registers it first. An address is logged without its query all the same (`DownloadLog.WithoutQuery`).
  - **The patterns (`LogSecretPatterns`) are only the second net,** for a key nobody registered (rules of review round 3): behind a name that can
    only be a secret (`api_key`, `accessToken`, `client_secret`, `Authorization`, …, whole words) everything goes to the end of the line, in JSON the
    value alone. Ordinary words (`token`, `key`, `sig`, `password`, …) count in an address's query and nowhere else: `token=sks woman` is a
    prompt. Then a Hugging Face token (`hf_…`), a JWT, and `Bearer` with 16 characters or more, but only where a value begins (the start of a
    line, or behind a quote, `,`, `[`, `(`, `:`, `=`): "Shield Bearer Illustrious_v2" is a file.
  - **It has gaps, and they are known:** cookies, connection strings, `user:pass@host`, a command-line switch without a sign (`--api-key x`), XML,
    `[X-Api-Key, x]`, a name inside a longer one (`CIVITAI_API_KEY`), and any other key by its shape (a Civitai key looks like a hash).
    Also `Bearer x` in the middle of a sentence or in lower-case letters alone, a line break between a JSON name and its colon, blanks as JSON
    escapes other than tab and non-breaking space, terminal colour codes around a name (**strip them before Studio logs another program's
    output**), and a secret with more than 512 characters before the cut of a huge text. Electron's token is registered by its value only when
    Electron starts the .NET part (the installed app); otherwise the pattern `electronAuthToken=` has to do. So whoever handles a secret
    registers it, and hands no foreign text to the log that may hold one.
  - A change of them is held by `LogSecretPatternsTests`: every form with every surrounding leaves nothing of the value, a table of ordinary
    texts comes out unchanged, JSON stays JSON, and the work for a hostile text grows no faster than its length (in processor cycles, `ThreadWork`). `STUDIO_TESTS_ALL_SECRETS=1` tries all 30 million.
  - A text longer than a million characters is cut before it is looked through, and its end goes, where half a key may be left.
- **Never log under a lock that a page may want,** though the log itself neither waits nor throws: it puts the line into memory, and a page
  draws it from a timer (`RedrawLimit`, at most four times a second), never on the thread that logged.
- **In memory** are the last 5,000 lines from Info on and, apart from them, the last 2,000 Debug lines, so that no number of these pushes an error
  out. The footer counts the warnings and errors that are there to be looked at, not those that were.
- **The file is started by `Program.cs` alone** (`StartUp.BeginLog`). Resolving any service writes nothing and makes no folder
  (`DependencyInjectionTests`), and the Electron tests run with a data folder of their own (`OwnDataFolder`). Never call `LogFile.Start` in a
  test on `StudioPaths`.
  - Studio is killed when its window closes: lines wait one second at most, an error for nothing. `UncaughtErrors` writes an error that ends
    Studio before it returns; one of a task nobody waited for is a warning, the same one once a minute, and its thread (.NET's finalizer) waits for no disk.
  - Lines that wait for a file that cannot be written are bounded (100,000 and 32 MB of text): the oldest go, and file and console say so.
  - A day goes on in `_2`, `_3`, … at 20 MB. At the start, files older than 7 days go, and the oldest beyond 200 MB.
- **Studio's own lines go to the console alone** (the `DiffusionNexus` = None rule in `HostServiceCollectionExtensions`): .NET's default
  listeners write on the caller's thread, one of them into Windows' event log.
- **The Installer SDK's own warnings and errors come in through `SdkLog`** (#133): the SDK writes with Serilog, into that library's one logger for the whole
  process. The message is fixed words ("The Installer SDK reported a warning."), what the SDK said is the detail.
  - **Nothing of the SDK may be used before `StartUp.BeginLog`:** its classes take their logger when they are first used and keep it, so one that was used
    earlier stays silent for good, and nothing says so. Registering services is fine, resolving them is not. The Electron tests open it before all tests
    (`OwnSdkLog`), so they would not notice.
  - The same warning again is a Debug line, until the Console is cleared: the History tab looks at every focus of the window, and the SDK warns at every look.
- **A test of a feature's lines** uses `TestLog` (one file, linked into every test project): the line is there, `NoMessageHolds(…)` the names,
  and the name is in the detail.
- **No test of it counts on the PC's speed** (all projects run side by side): no limit in seconds as an assertion, no sleep for a background. A
  `LogFile` in a test has `InBackground = false`, and the test takes the background's turns (`Turn`). Where a real background or a page has to
  be waited for, the wait ends with what it waits for, and its limit (a minute or two) only ends a test that hangs (`PatientWaits`, `Wait.Until`).
- **"Copy" cuts at 900,000 bytes:** a longer message ends the connection to Electron (#81).

## Library data

Slice 6 (design `docs/superpowers/specs/2026-12-08-lora-library-design.md`, with an "As built" list at
its end). Studio has its own SQLite library, `%LocalAppData%\DiffusionNexus.Studio\studio.db`, and
thumbnails as files in `…\cache\thumbnails`. It never shares a database file with the old app.

- **No database context outside `DiffusionNexus.Studio.Data`.** `StudioDbContext`, its entities and
  `LegacyDbContext` are `internal`; pages get plain data objects (Core, `Library/LibraryModels.cs`)
  from public singleton services (`IStudioDatabase`, `ILegacyImportService`, `ILoraLibrary`, `IGalleryMarks`).
  - Every method opens its own context (`await factory.CreateDbContextAsync(ct)`) and disposes it
    before it returns. **Never inject or keep a context in a component or a field:** a Blazor scope
    lives as long as the window, and a long-lived context shows rows that are already deleted.
  - A read of several statements that feeds an NSFW verdict runs in one deferred read transaction
    (`LoraCards.BeginReadAsync`), so cards and their pictures come from one snapshot.
  - Dates are stored as UTC ticks (`UtcTicksConverter`), so SQLite compares and sorts them. EF's own
    `DateTimeOffsetToBinaryConverter` orders by local clock time and must not be used.
  - File paths are compared in memory with `OrdinalIgnoreCase`, never in SQL: SQLite's `NOCASE` folds
    ASCII only, so a path with an umlaut would not match in another case.
  - A new migration: `dotnet ef migrations add <Name> --project src/DiffusionNexus.Studio.Data
    --context StudioDbContext --output-dir Store/Migrations` (the assembly holds two contexts).
- **Startup** (`StudioDatabase.InitializeAsync`): with a migration pending on an existing file it first
  makes a backup (`studio.db.before-<migration id>.bak`, never replacing an older one: the next is
  `.2.bak`), migrates, and restores the backup if migrating fails.
  - **The opening runs in the background; the window never waits for it** (owner, 2026-12-11).
    `Program.cs` calls `LibraryStartup.StartOpening` (thread pool, never throws) after the settings and
    the content mode are loaded, then `app.Run()`. `InitializeAsync` runs once (a second call gets the
    running task).
  - The status goes `NotInitialized` → `Opening` → `Ready` or `Unavailable`; `IStudioDatabase.Changed`
    is raised after each change, on the opening's thread. **`NotInitialized` and `Opening` both mean
    "opening"** (`DatabaseStatus.IsOpening()`).
  - While it opens, the LoRA Viewer, the missing-files page and the Settings section's "Last import" show
    "Opening your library" (`LibraryWaiting`: a `role="status"` line whose three CSS-only dots are its
    ellipsis, still under `prefers-reduced-motion`; the `aria-label` keeps the "…". Also every "Loading"
    line, the detail panel's too). They subscribe to `Changed` through their `Post` helper and load once
    it is `Ready`, without the user doing anything. The Settings section shows the old database's path
    and probe meanwhile; "Import again" stays off until `Ready`. An import started meanwhile fails with
    "Studio's library is still opening." and touches no file (no log row).
  - **The picture endpoint answers 404 until the library is `Ready`**, without touching the file (it may
    be mid-backup or mid-migration).
  - **Never stamp a migration, never add a column by hand, never silence
    `PendingModelChangesWarning`.** `SchemaTests.Model_HasNoPendingChanges` is the guard.
  - The app always starts. A library that cannot be opened is `Unavailable`, and every page that
    needs it says "Studio's library could not be opened: …" instead of its content.
  - **Library pages make no library call in the static prerender** (`RendererInfo.IsInteractive`): they
    render their header and the waiting line and read in the circuit, so a full reload is not held back
    and reads (or checks the disk) once. Their bunit tests set an interactive `RendererInfo`.
- **The local server answers only to localhost names** (`LocalHosts`: `AllowedHosts`
  "localhost;127.0.0.1;[::1]", set before `Build()`). A rebound domain in the user's browser gets 400.
  A new window must load one of these names.
- **The old app's database is only ever read**, and its file stays byte for byte as it was.
  - Only `LegacyProber` and `LegacySnapshot` touch it, through `ReadOnlyDatabase` (`Mode=ReadOnly`,
    no pooling). The importer reads only a backup-API copy in a temp folder.
  - `ReadOnlyDatabase` removes the empty `-wal` / `-shm` its own open created, never a `-wal` with
    data and **never a `-journal`**: those belong to the old app, and deleting one corrupts its file.
- **The import is add-only** (`LegacyImporter`, one run at a time through `LegacyImportService`).
  - Studio's state is read once before the first batch. An old model is skipped when Studio already
    has its legacy id, one of its file paths (case ignored), its Civitai model id or one of its
    version ids, or when it is in `DismissedLegacyModels`. A matching hash alone never skips.
  - Settings come first, after the copy and before any model, and only into keys that are absent: the
    cards that fill in during a first import already follow the imported LoRA folders. A failing
    settings step fails the run before any model is brought over. The two protected API key texts are
    passed through as they are and must never reach a page, a log line or an error message
    (`ImportedSettings` prints them as `***`).
  - 100 models per batch, each in its own context and transaction. Thumbnail files are written before
    the batch is saved and deleted again if it fails.
  - Every run writes a `LegacyImports` row, also one that ends before the importer starts (except one
    started while the library still opens: it touches no file); its outcome
    is one of `ImportOutcomes`. A run whose row cannot be written ends `Failed`.
  - **After the models come the gallery's ratings, tags and marks** (#75, `LegacyGalleryReader`, 1,000 pictures per batch, the phase
    `ImportingGalleryRatings`). **The old app's tables for them are optional:** they are read by hand and never added to
    `LegacyDbContext`, whose columns decide what is "too old". A path Studio has a rating for is skipped; **a mark is taken only
    where Studio has none**, asked in the transaction that writes. `IGalleryMarks.Changed` is raised after each batch.
  - **The user's own write goes before the import's next batch** (`UserWrites`, one for the app): `GalleryMarks.SetMarkAsync` says that
    it waits, and before every batch (models, ratings, marks) the importer waits until nobody does, 5 s at most. Without it an
    import takes the write lock again before SQLite, which asks every 150 ms, finds the gap. A new write of the user that may meet
    an import does the same.
  - A page learns that a run ended from `ImportRunWatcher` (a new end state of the service), never
    from having seen it running: a short run, or one started from another window, would be missed.
- **What is known about gallery files** (#75) is in four tables behind `IGalleryMarks`: `GalleryChecks` (a tagger's word and score for
  a file, with the file's size and time as it was), `GalleryTags` and `GalleryCheckTags` (what it saw), and `GalleryMarks` (the
  user's own NSFW or safe). The marks are the user's data: only he, and the add-only import, writes or removes one, and no
  rebuild of the tagger's data may touch them.
  - A file's key there is its full path in upper case, made in C# (`GalleryPathKey`): the one comparison of paths in SQL, on a
    value where case is gone already.
  - **`GalleryChecks.Id` only ever rises** (AUTOINCREMENT, and a new check is a new row): the filter by tags reads what is new by it (#83).
  - The label is stored as the tagger wrote it. What it means is `GalleryNsfwRules`' answer at every read, never stored.
  - **`GalleryChecks.IsStill`** (#101): whether the rated file is a still picture. Null: nobody has looked, as every rating the import brings. False: it moves, or it is no
    picture Studio can tell. It is on the rating's row because it is about the file as that row has it. `SaveChecksAsync` writes true (the tagger is shown still pictures only),
    and `SetStillAsync` is the only other writer: on the row of that very size and time, only where it is null, and **never a new row**, or the filter by tags would read it again.
    **What is noted is final for that rating:** a file Studio cannot read as a picture is false too, and never looked at again until it changes or the tagger rates it. A safe rating of it never
    counts, so it stays "not checked".
  - Every call throws `LibraryNotOpenException` while the library is not ready. "Nothing is known" would be the wrong answer.
- **One list of cards** (`ILoraCardList`, singleton, `Services/Library/`, #29): the only caller of
  `ILoraLibrary.GetCardsAsync` for a page. The LoRA Viewer and the search both read it, unfiltered; each applies the content mode.
  The second caller is the library itself (`GetCardPicturesWithoutCopyAsync`, #51): it reads the cards in the background as soon as
  the library is open, and after every change of them.
  - The list is read on demand (the viewer opens, the search box gets the focus), never at startup, on the thread pool, one read at
    a time with at most one more after it.
  - Out of date after an import batch, a run's end and `ILoraLibrary.CardsChanged` (a missing-files check or cleanup).
    **Whoever adds another way to change cards raises `CardsChanged`** (a change of the LoRA folders raises `LoraFolderChanges`, #42). `GetAsync` never answers with cards from before
    the last change; an open page keeps its cards until the new ones are there.
- **Cards** (`ILoraLibrary.GetCardsAsync`) follow the old viewer's rules; the design lists them. One
  card per Civitai page and enabled LoRA folder; LoRA family only; files verified missing are left out.
  - The NSFW verdict is `LoraNsfwRules` in Core, a port of the old `NsfwPolicy` with its tests. The
    user's rating wins (the card's own row first), an unrated card is hidden.
  - **In SFW mode a card shows its safe picture or "No preview", never an NSFW picture** (owner,
    2026-12-11). `PictureId` is NSFW mode's (the old primary rule); `SafePictureId` is the shown
    version's first safe still, else its first safe picture, else the same through the other installed
    versions newest first, else none (`LoraNsfwRules.SafePictureIndex`, each picture judged in its own
    version). The page passes `SafeOnly` to `LoraTile` and Showcase uses the shown picture's ratio.
  - `LoraTile` renders only when it gets a new card instance, or when a mode switch changes the picture it
    shows: with about 1,800 cards a keystroke or a click must not re-render every tile.
- **Pictures** come from one endpoint, `GET /library/images/{id}?size=thumb|full&v={version}`
  (`LibraryImageEndpoint`). It serves only what a database row names, never a path or URL from the
  request: the thumbnail file, a local preview (picture and video types only), or a redirect to an
  http(s) address. A file that is gone or locked falls through to the next source, never a 500.
  - Picture URLs carry a version token and are built only by `LibraryImageUrls` (Core). A library
    started over counts its ids from 1 again, so an id alone never names a picture for good: an answer
    is cached for good (`immutable`) only when the request's token matches the row's; every other file
    answer is `no-cache` with an ETag of the token and the file.
- **Copies of the cards' pictures** (#51, plan `docs/superpowers/plans/2026-12-26-lora-preview-pictures.md`): a card shows its
  picture without a connection, also for a LoRA Studio downloaded itself. The endpoint knows nothing of it: it serves a row's
  thumbnail file before it redirects, whoever stored the file.
  - **Only what a card shows gets a copy:** each card's `PictureId` and `SafePictureId`, both, whatever the content mode is. Which
    these are is asked of the cards, never decided a second time.
  - **The one door is `ICivitaiPreviewPictures`** (Civitai project): the address the endpoint redirects to (450 px, a video's
    poster), on the host `image.civitai.com` only (redirects go to Civitai's own domains). The picture is held in memory, so 4 MB at
    most. No test asks the real server but `TheRealServer_SendsASmallJpeg` (`STUDIO_TESTS_ONLINE=1`).
  - **Whoever waits inside the pacer holds back the next caller** (review round 1): it waits in its one slot. So the door waits out its
    own 1.5 s between two pictures first and then takes its turn with `TimeSpan.Zero`; a search is held back by its own interval at
    most. Background work that is new does the same. The door waits for a cooldown the API drew, after its own interval, so that one
    drawn meanwhile counts too, but **a 429 of the picture server is not reported to it:** that is another server.
  - **What a file is, is read from its first bytes** (`PreviewPictureType`), never from a header or a name: an error page answered
    with 200 is no picture. A new type there needs its extension in `LibraryImageEndpoint.ContentTypeFor`.
  - **Three calls of `ILoraLibrary`** (`PictureCopies`): the list, `SavePictureCopyAsync`, `NotePictureCopyFailedAsync`. Both writes
    name the row by its id **and** its address, and only while it has no copy: it may have gone, or its id be another picture's.
    The file is written and flushed to the disk first, then the row names it; when no row does, the file goes again.
  - **"Gone" is a 404 or a 410 and nothing else.** A failure is noted on the row (`PictureCopyFailure`) and the picture left alone for
    as long as `RetryAfter` says: **a day** for what may be the surroundings (`refused`: any other 4xx, sent elsewhere, an empty file;
    `not-now`: 408, 5xx, 429, too slow, no answer or one that breaks off; `not-a-picture`: a block page), **30 days** for every other
    word (`gone`, `not-civitai`, `too-large`, and the old app's, which are in the same column). A noted date in the future is due.
  - **The list's order:** pictures without a noted failure first, newest row first; then the ones that are due again, the oldest try
    first. A picture that fails every time keeps nothing behind it.
  - **`LoraPreviewCopies` (Downloads project) runs a pass** when Studio starts, when the library is `Ready`, on `CardsChanged` and on
    `LoraFolderChanges`. One at a time and at most one after it, as `StillLook`; a pass that sees another one owed ends after the
    picture it works on, so a LoRA that has just arrived does not wait behind an older library's hundreds. It never gives way before
    its first picture: under a stream of events nothing would be fetched.
  - **No answer of Civitai ends a pass without a note** (review round 2): every answer but a kept picture is noted on its row, "no
    connection" and a 429 too. .NET says "no connection" also when a server closes the line for one address alone; without a note such
    a picture ends every pass at its place and nothing below it is ever fetched. The door throws nothing for an address either (review
    round 3: an unreadable host name did). The one ending without a note is the library refusing the write (a full disk, a busy
    database): that is about no picture.
  - **What ends a pass:** no connection or a 429 at once; three pictures in a row noted with a word of one day, because then it is the
    surroundings; ten `gone` or `too-large` with no kept picture between them, because a picture server that answers 404 to everything,
    or sends every picture whole, must not cost the library its next 30 days.
  - **A warning is for news:** an ending warns only when one of the pictures that brought it about had not failed before
    (`PictureWithoutCopy.FailedBefore`; a failure the old app noted counts as before), and once per run of Studio until a picture comes
    (not until one is "gone": a server that answers 404 to everything would warn at every pass). Else its "stopped" line is at Debug, as is
    the line of a pass that gives way. The step's detail says for each picture that was noted its word, address and reason.
  - **Storing a copy raises no event.** The address an open page has serves the copy too (with the old token it is only not cached
    for good), and `CardsChanged` here would start the next pass for ever.
  - **Nothing of it runs in a constructor:** only `Start()`, called by `Program.cs` alone, subscribes and asks.
  - Known limits: the other pictures of a version's strip still come from Civitai. Without a connection at the start, the next
    try is the next change of the cards or of the LoRA folders, or the next start: there is no timer. The one picture that was asked for
    then waits a day. Cards an import adds while Studio runs are looked
    at then too (it raises `BatchCommitted`, not `CardsChanged`). A picture Civitai changes later under the same address is not
    fetched again. Studio is killed when its window closes: a file written a moment before its row stays without one.
    A copy whose file was deleted from the thumbnail folder is not fetched again, as the import's thumbnails: the row still names it, and
    without a connection the card shows none. A LoRA that is downloaded again keeps its old picture rows and is not at the top of the
    list. While an import runs, a save may be refused by the database: the pass ends with one warning and the next one goes on.
    Many pictures that always fail take several passes until everything else is fetched: three at a time for a word of one day, one at a
    time for no connection or a 429, ten for `gone` or `too-large`. A library whose pictures all failed in the old app warns of nothing
    under a filter: none of it is news. One row whose write the database always refuses ends every pass at its place (no cause that hits
    one row alone is known).
- **Missing files** (`/lora-viewer/missing`): the cleanup removes rows from Studio's library, never a
  file on disk and nothing in the old app. A file on a drive that is not reachable right now is
  "unknown": it is neither flagged nor removed. So is a file under a junction or symbolic link whose
  target is offline, and one whose drive dropped out during the check (the roots of the files found
  absent are asked once more before anything is written). A model removed completely is remembered in
  `DismissedLegacyModels`, so "Import again" does not bring it back.

## Datasets

#36 (design `docs/superpowers/specs/2026-12-14-datasets-design.md`). The old app's Dataset Management on **the same folders in the
same format**: both apps work on them side by side. There is no database and no copy; the folders are the data.

- **All file work is in `Core/Datasets`**, tested on temp folders. Pages read through `DatasetReader`, change through
  `DatasetEditor` / `DatasetImport` / `DatasetExport`. No page touches a dataset file itself.
  - Reading changes nothing: no file, no folder (the old app makes empty ones on every opening).
  - **Read through `AtomicFile`**, which shares the file: a plain `File.ReadAllText` stops the old app from saving at that moment.
  - Copy with `AtomicFile.Copy`: a copy of a read-only file could never be changed or deleted.
  - A change is whole or not at all. A new version is copied into `.new-version-…` and renamed when complete; an old dataset
    without version folders is moved into `V1` only after that.
  - **The export hands over what a trainer reads** (#142): every caption as UTF-8 without a mark (AI-Toolkit stops at any other encoding, and a mark becomes part of the words), and a PNG in place of a BMP or GIF (it leaves
    them out without a word). Only the copy is changed, never the dataset. A new picture type in `DatasetFiles.ImageExtensions` needs an answer in `DatasetExport.BecomesPng`.
    - **An export never goes into a dataset, its own or any other, whatever the path looks like** (`DatasetExport.WhyNotTo`): a junction, a `subst` drive or a share may lead there. What it replaces goes to the bin as one folder, "{name}, replaced".
      A caption nobody can read as text (UTF-16 without a mark in a script Studio cannot tell) stops the export with the file's name. `FileIdentity.HoldsFolder` decides, before the copies are
      made and once more right before anything at the target is touched. A new folder gets its name only when it is whole. Only when a copy is held open does it get it before, and is filled file by file: an export that gives up then takes back
      what it has placed and nothing else (`TakeBack`, #178), because somebody else may have put a file into it meanwhile. The NSFW mark stays as long as one of its pictures does.
  - Failures are a `DatasetFileException` whose message is a sentence for the page.
  - **Whether two paths are one file is `FileIdentity.IsSameFile`'s answer** (`Core/Files`, #80: Windows' volume and file number), never a comparison of the
    texts, wherever a file is replaced or deleted because there is another one: through a junction, a `subst` drive or a share one file has several
    paths. A picture never takes its own place: "Override" of a file by itself counts as ignored. It opens the file with no rights at all, which works
    also while another program holds it for itself alone. When Windows does not say, the answer is no: whoever deletes asks `FileIdentity.Of` and keeps the file then.
  - **`ImportResult.Arrived`** (#80) holds the source paths of the pictures and videos that are in the version now, whatever their name there: not
    what was ignored, failed or not reached. Whoever moves files deletes these originals and no others.
- **Deleting and replacing go through `IRecycleBin`, never `File.Delete`** (Electron's `trashItem`: it refuses what the bin cannot
  take, where .NET's call deletes it for good). False means nothing was deleted. Deleting for good is a second question.
  - Electron.NET's answer does not name its item, so `ElectronRecycleBin` asks one at a time.
  - A long deletion can be stopped between two items, and what was refused or left is always said. The notice is built from what
    `DeleteResult` reports, never from the lists of the page: those change while a dialog is open.
  - Deleting a folder for good renames it first (`.deleting-…`), because that works for all of it or not at all. From then on the
    version counts as gone; files Windows keeps all the same are `DeleteResult.Leftovers`, and the page names their place.
  - Rename a folder that was just written with `AtomicFile.Patiently`: a virus scanner may have a file in it open.
  - A version in the bin keeps its entries in `config.json`, so restoring it brings back its NSFW mark and runs. Only a "safe" mark
    goes: the old app picks the newest version marked safe without checking that it exists.
- **`.dataset\config.json`:** read again right before each write, only the changed value is written. **Never add a key of Studio's
  own:** the old app rewrites the file from a fixed class and drops it. A file that cannot be used is never replaced, its
  versions count as NSFW (the marks may be in it), and its fields are off.
- **Ratings:** the rules are the old app's `ImageRatingStore`; `OldAppContractTests` reads what Studio wrote with copies of the old
  classes. Any change of a format starts there.
- **An open dialog follows the content mode:** what SFW mode hides meanwhile is no longer chosen in it.
- **A caption that is not saved keeps its page:** `DatasetPage` stays on a version that is gone as long as `VersionView` has one.
- **Saves of one file run one after the other** (`_captionSaves`, `_ratingSave`): a second change while the first is being saved
  would be compared with a state that is about to change, and get lost.
- **Captions** are saved when their box is left, never with a button. A text that cannot be saved stays in its box. One that
  somebody else changed meanwhile is put one Undo step back. Text boxes use `\n`; the file keeps its own line ends.
  Whether a picture has a caption is decided by `DatasetCaptions.HasText` alone (a file with only blanks is none).
  - **On the Captions step the box with the cursor stays where it is** while captions arrive above it, else the row under the mouse (`dnShell.holdPlace`, #163; the Check step too, #220). The script scrolls the list, since the browser's own holding does nothing at the top of a list.
    - Whatever listens there first takes back what has grown (`settle`): the mouse and the focus are told before the sizes are. **But before that it asks whether somebody has scrolled** (`isScrolled`): they are told before the `scroll` event, too, and a wheel with a moving mouse
      or Tab would be undone (review round 1). Until a scroll has come to rest nothing is held, or a gliding End would stop halfway.
      A list that has become too short for its place is scrolled by the browser, and told of in the same way: that is nobody's scrolling (round 2).
    - While a mouse button is down, the row it went down on is what stays: somebody pulls its box larger.
  - **A row there has no `content-visibility`:** a row that is not drawn has a guessed height, and with captions longer than the guess one press of End stops short (200 words at 1,000 px: 425 px). The cost with 1,000 rows of 200 words: 0.4 s when the step is opened, and 0.15 s for every change of the list's width.
    bunit sees none of this: check a change in a real browser, headless.
- **Pictures** (`/datasets-media/{key}`): `DatasetMediaKeys` gives out a key per file, size and time; a request never names a path.
  Tiles show a 480 px WebP from `cache\datasets` (`DatasetPreviews`, SkiaSharp), made on first use.
  - **A video's preview** (#93) is the old app's picture (`.thumbnails`) when there is one, else the one Windows makes of it
    (`IVideoPictures`, `WindowsVideoPictures`), kept like every other. No FFmpeg: no library, no licence question. Only when Windows has none
    (FLV and ProRes on a plain Windows 11, a broken file, a missing codec) does the tile show the video itself, or its type when the window cannot play it.
    - **Windows is told to keep nothing** (`WTS_EXTRACTDONOTCACHE`): it would put a `Thumbs.db` into a network folder, and Studio writes nothing
      into the folders it shows. So never the simpler `IShellItemImageFactory`, which has no such switch.
    - **No request of the window's waits for a video** (review round 1): it has six at a time for all its pictures, and slow videos kept every one of them
      waiting. The endpoint gives only what is there (`GetAtOnceAsync`). When that load fails, `DatasetThumb` has the preview made (`GetAsync`) and
      loads again; lazy loading still says which tiles are near enough. Meanwhile the box is dark, with its "▶ video".
    - **The queue is `VideoReads`:** three at a time, one read per video, and none for a tile that is gone (its token). Windows cannot be stopped: a read of
      more than 20 s gives its turn to the next and what it brings is kept for a later look; when three such reads are alive no new one is started.
    - Windows is asked twice before it counts as "has none": while Explorer makes thumbnails too, it now and then refuses a good video.
    - **Nothing in it may throw, for the old app's picture either** (review round 2): a tile asks from its event handler, and what is thrown there ends the window.
    - The proportions of such a tile stay 16:9 in the Gallery: only an old preview picture beside the video says more (`GalleryItem.ReadSize`).
  - **An address is for the file as it was listed, and for no other** (review round 1 of #89): when the size or the time on the disk is
    another one, it answers "not found", the small picture too, and no preview is made (`DatasetMediaKeys.IsAsListed`). The page knows
    something of the file it listed, for one that it is safe, and that is not true of the new one. A tile that was not drawn yet says
    "No preview" until the next look at the folder, which gives the new file its own address. A video's preview picture is not in the address: another one
    beside the same video is not noticed.
- **One list** (`IDatasetList`): the overview, the search and the open dataset read it. Whoever changes a dataset calls
  `RefreshAsync`. Categories are places in the list from the settings, as in the old app.
- **Counts** are those of the versions the content mode shows, and the hidden ones are named. Hidden versions are never deleted,
  copied or offered.
- `VersionView` owns the open version's pictures for all steps, so a selection, the undo steps and an unsaved text survive a
  change of the step. Its reads are thrown away when they overlap with a write.
- **Pictures dropped on the Datasets page** (#157, plan `docs/superpowers/plans/2026-12-31-drop-to-dataset.md`): `FilledDatasetDialog` makes a dataset of them with `NewDatasetDialog` and `AddPicturesDialog`.
  - **It looks before anything is made** (`DatasetImport.PlanAsync` without a version) and says what is there and what is left out. Without a picture or a video nothing can be created. The very same plan is then added, so the import's dialog covers the page from "Create" on.
  - What comes out of the folder of a version that is marked NSFW is NSFW (`NsfwFolders`), and the tick cannot be taken away.
  - "Also create captions" is off at every drop (#172, the owner's wish), and the check's tick comes with it unless every picture has a caption. The set opens on its Captions step only when they were asked for.
  - Everything that decides how the captions are written is asked or said in the dialog (#161): nobody sees the caption dialog here. What was chosen is kept as that dialog's, so "Recaption" does the same.
  - **It and "Write captions…" have one size whatever is in them** (#164, plan `docs/superpowers/plans/2026-12-31-drop-window.md`): they stand in the middle, so a window that grows moves everything under the
    mouse. What grows scrolls inside. Every field and choice there has a `title` that says what it is; a new one needs it too (`EveryChoice_SaysWhatItIs`).
  - Beside the settings stand the pictures (`DroppedPictures`), whole. In SFW mode they are shown as the dataset will show them: not at all when it is going to be marked NSFW. They are not drawn again when a key is pressed.
  - What the user ticked there (captions for the pictures without one, then the check) goes to the new version's page in `NewSetErrand`, **never in the address: a reload would write the captions again.** `VersionView.RunErrandAsync` takes it once and uses its own ways, so a full card asks as ever.
  - The check begins only when that very run of captions ended by itself (`_checkAfter`), or at once when no picture needs one, and never asks for the tagger's download: nobody would see the question.
  - An errand is for the folder it was left for, not for its name (`FileIdentity.OfFolder`, #176): another dataset that gets the name of a deleted one gets nothing.
  - A version that SFW mode hides keeps its errand until it is shown. A page that is left while the files arrive stops them, and the set says so when it is opened.
  - **What is not settled goes back into the errand when the version's page is left** (`_pending`: captions that were not begun; `_checkAfter`: a check that waits). When another run of captions has begun since, the captions themselves say whether the check can begin.

### The check before a training

#139, #141 (design `docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md` with "As built" and all measurements, plans `docs/superpowers/plans/2026-12-30-dataset-check-quick.md` and
`2026-12-31-dataset-check-captions.md`, `2027-01-02-dataset-rating.md`; why the rating is as it is: `docs/superpowers/specs/2027-01-02-dataset-rating-research.md`).
The step "Check" says whether a version is ready to train, and lists what to look at with everything to act on it. It blocks nothing, and nothing starts by itself.

- **A run measures, the rules judge.** `IDatasetChecks` (one run in the app) writes numbers per picture and the pairs of equal ones into the version's `.studio-check.json`. **Findings are never
  stored:** `CheckRules.Judge` (Core, pure) makes them from the numbers, the captions as they are and the three settings, so an edit counts at once. A number belongs to a file by its size and time.
- **A limit changes only with a measurement on real sets** (`CheckRealSetsTests`; copies, `-c Release`; the numbers go into the design). What was never measured there is a Note, not a Look. **No picture, caption or name of a
  real set gets into this repository.** Tests make their pictures (`MadePictures`).
- **Weights:** Fix (the training suffers for certain), Look (very likely a fault), Note (counts for nothing). While something was not checked, the verdict is never plain "Ready" and the page says what is missing.
  - **What is wrong with a file is a finding, never an error:** `PictureMeasurer` throws only when the file cannot be read right now, because an error counts as "not looked at", and that names nobody. So a damaged head, or a size no program can
    hold (more than 2 GB of points), is "cannot be read". `WhateverIsBrokenInAFile_IsNeverAnError` breaks 1,200 files at random.
  - Right after a check has ended its rows take no answer for 400 ms: another picture may be under the mouse.
  - A picture that a whole run could not open counts as not looked at, also when an older run had seen it: it was compared with nothing. Only a stopped run takes over what was known.
- `.studio-check.json` is Studio's own file: the old app never sees it, the export and the counts neither. `CheckFile` is its only reader and writer, one read-change-write under a lock: the page's settings and "It's fine"
  win over a run that ends meanwhile. **In use is not empty** (`CheckRead.IsUnread`): `VersionView` keeps what it knows then, and what is not saved yet (a run's result, what the user said) is kept as changes
  that the next save applies to what the file holds by then, never as a whole record; the next look at the folder and the next check bring such a save about by themselves. A damaged file is set aside as `.bad`; one of a newer Studio is never replaced. A new version takes the settings and "It's fine" along, not the results.
- "It's fine" is remembered by the finding's fingerprint (what it is about and its values), so it ends by itself when the picture or the caption changes.
- **Nothing moves under the mouse** (`CheckRows.Merge`): each finding that is settled stays where it is, dimmed and with its state in its own line. Whatever a click brings up must not take a line above the rows. While somebody types in one of the boxes, a check that ends merges instead of listing anew.
  - **What the tagger finds of a listed picture is a row of its own at the end** (review of #141): a row that grows pushes the ones under it. Only what comes of a caption the user has just edited goes into that row.
  - A finding that is gone is "In order now" only when it could still be told (`CheckView.CanTell`); else it says "Not known any more".
- The page has no second way for anything: captions, ratings, the menu, the viewer and the engine's caption are `VersionView`'s. "Write a better caption" shows a text and saves nothing until "Use it".
- A caption file that cannot be read is no missing caption (`DatasetPictureItem.IsCaptionUnreadable`), and two pictures with one caption file are no "same caption".
- **Every finding says who can solve it** (#220, plan `docs/superpowers/plans/2027-01-02-fix-all.md`): "Studio can do it: …" or "You: …" (`CheckWords.Solution`; a new `CheckKind` needs its sentence, and `Why` holds no advice). A Note has none.
  `CheckFixes`, in the view, is the one place that says whose it is; the two boxes under the rating (`FixBoxes`), the filters and the rows ask there. Studio's are the findings about captions that are a Fix or a Look.
  - **It writes only what nobody would miss** (review round 1): pictures the check has looked at, because a finding about the whole set is not about one that came later with a good caption; and right before the run begins
    only what still has the fault, because the card is asked after the click and the user may have typed a caption meanwhile.
  - **"Fix all" is an ordinary run of `ICaptionWriter`** for these pictures, written as the caption window was left (the box says how), and the order says that it was one (`CaptionOrder.IsFix`), so who comes back later still gets the result. A training that runs and a full card are asked about as everywhere.
  - **"Undo all" brings back what every run of it has written** (`ICaptionWriter.TakeFixesBackAsync`, review round 2), also of runs that are forgotten: the writer keeps what it wrote in each version's folder until Studio is closed (`WrittenIn`). "Take it back" in the Captions step is about the last run alone.
  - **The trigger word comes from the captions that stay** (`VersionView.FixTrigger`), and the box names it: taken from all of them, a refusal made every caption begin with "Sorry, ".
  - **"It's fine" and "Trash" count while it writes** (`ICaptionWriter.Leave`).
  - **What Studio has written and is still doubted becomes the user's,** or "Fix all" would write the same picture for ever; and a caption the user writes after that is his, whatever the check says of it. An empty one is Studio's again. Both hold for that picture alone (size and time). What a row says of its solution stays when it is settled (`CheckRowFinding.Solver`).
  - The boxes' numbers are those of the filters (rows); how many captions are written is said in words. Their height never changes: what they say is cut to three lines and stands in the `title`.
  - The box takes no click within 400 ms after its buttons have changed, by a click or by themselves ("Undo all" stands where "Stop" stood when the run ends).
- Every sentence is in `CheckWords`, the boxes' in `FixWords`. Outside its own page a run has no name.
- **Captions against pictures** (#141): the Gallery's tagger scores each picture once, and Core judges from the scores. `CaptionMatch` says whether a caption fits its picture (relative to the set, from 10 pictures and 3 known words on),
  `PictureWords` finds a wrong colour, writing in the picture and what nearly all share. The scores are never a finding: an edited caption is judged anew without the tagger.
  - A caption of which nothing is in any picture (at least 4 **things** it says, `CaptionMatch.Things`, seen under 0.005 on average) is wrong too. A thing is what stands together in the text; one tag inside another is the same thing. What "It says" names has to stand together as well.
  - Another picture counts against a caption that speaks for its own only by a clear margin (`Clearly`): without it half of the right captions got a Note in a set of two scenes. One in another language is not judged, and what it denies ("no hat") it does not say.
  - **A run has two results:** `CheckRun.Result` is there as soon as the quick part is over, while the tagger still works (`IsWithTagger`), and once more at the end, with the captions as they are by then. It is **one check**: its line in the
    history keeps its time and gets other numbers (`CheckRecord.WithLine`), so the page merges its rows and never lists them anew. Whoever takes a result compares the instance, not the run's number.
  - What was worked out of the pictures is kept with their `WordScores` (`CaptionMatch.Sight`), so an edited caption costs one caption; and a record that says the same as before gives the same view. Without both a
    set of 1,000 froze the window at every look.
  - **`TaggerScores` is a cache** (`StudioPaths.CheckCacheFolder`; 16 KB per picture, by path, size, time and the tagger's revision; 90 days). What is missing or damaged there counts as "not compared", never as fine. `WordScores` goes by
    file name: whoever keeps one across a look at the folder may hold the scores of another file. Only the steps Check and Train read it (`VersionView.NeedsScores`).
  - **Plain "Ready"** is said only when nothing was left out: no video, no moving picture, every caption compared.
  - The first line of "left out" is always about the captions, also when all is well, and the progress line stays when the tagger is done: the rows under them must not move after a minute of work on them.
  - The download is started by the user alone (`GetTaggerDialog`), is asked for once per start of Studio, and never when there are fewer than 10 still pictures (a caption is not needed: what repeats is in the pictures).
- **The rating** (#200, `CheckRating` in Core, `RatingWords`): Weak, Fair, Good or Strong for five parts (amount, variety, what belongs together, captions, picture quality), and **the weakest part is the rating.** Nothing is averaged: in the old app
  many sharp pictures made up for a set that shows the same thing 30 times. There is no number on the screen.
  - It always says what holds it back and what to do about it. Without the tagger no set is Good: it is "Not rated yet", unless a part that is known is Fair or Weak already.
  - **Praise is for all pictures, a fault counts at once** (review round 1). While more than a tenth was not measured, not seen by the tagger or has a caption nobody can read, or while the check was stopped, that part has no word better than Fair (only a fault is said of it), and so the set has none; the page says how much was looked at
    (`CheckRating.IsNearlyAll`). So a stopped tagger is never "Good", and 8 pictures of 40 are never "too few". No caption anywhere, or one for all, is as Weak as most of them missing.
  - **"Strong" needs to know whether all pictures show the same character, and nobody looks at that yet** (#215), so the best word is "Good", and the page says why. Whoever adds that look lifts the limit.
  - It is worked out anew from the findings, like them, and only the history keeps a word. What the user called fine does not hold it back, except for the variety and the amount: the pictures are no different for it, and a copy stays a copy. It stops nobody from training.
- **What repeats** (#199): `PictureTraits` reads eight things out of the tagger's scores (distance, view, background, outfit, pose, expression and light for a character; what it shows, background, distance and light for a style or a concept), and `VarietyRules` says how much is the same.
  - **A picture the tagger says nothing about is no proof of either:** the share is taken of those that are known, and the unknown ones lift the word by one step at most. One known thing, or a character whose distance is not known, is no praise, and less than half of them is "Good" at most. A picture the tagger has not seen is one it says nothing about.
    - **Most of all pictures have to be known** (review rounds 2 and 3), for a style as well, not only most of those with somebody in them: ten people among sixty pictures of a style made it Weak. And at least 6 (`LeastKnown`) of at least 10: the tagger cannot tell the view of about one in four. A concept that is a thing has its places alone, and that is "Good" at most.
    - Whatever is asked about the clothes is a share of the pictures that show some: counted against all, one more face close up took the user's "Yes" away. Dresses of several colours are several outfits (`PictureTraits.ClothesIn`: the tagger says "dress" beside each "red_dress").
  - What all pictures of a concept show may be the concept itself (a car): that bar is shown and never judged (`VarietyRules.IsItself`).
  - **Clothes may belong to the character, and only the user knows:** the page asks ("Belongs to it? Yes / No", `CheckSettings.Clothing`, in the version's file). The answer holds for the clothes it was given for, and other ones are asked about again. An older Studio drops it, and the history's words, at its next save. Until it is answered they hold a set at Fair and never at Weak; "Yes" takes them out of it, "No" counts them like the rest.
  - Only what holds the variety back is a finding (`CheckKind.Repeats`), or one set would have seven rows that say the same. So a row that is gone may hold all the same (`CheckRowState.StillRepeats`), and is not "In order now".
  - **The help never asks for more of what repeats** (`RatingWords.Bring` takes what it is): only faces need pictures from further away, not from nearer.
  - **How many pictures the tagger could look at is `CheckView.MayBeSeen`,** for the button, the question and the sentences alike: the run counts only those that can be read, and with another count the button could not do anything.
  - With more videos than pictures a set has no word.
  - A picture that is only a part of another one (`SameHow.Crop`) is a note: cutting out a close-up is a way to follow the advice. It counts as no other picture in the amount.
  - **The list under the rating must not say "ready" while the rating is under Good** (`CheckWords.Verdict(view)`, `Empty`): what holds a set back is often no fault of a single picture.
  - The answer is kept with its `WordScores`: it is asked for at every caption that is edited, and 2,000 pictures take 0.2 s.
  - The box and the parts have fixed heights (app.css: `.ck-rate`, `.ck-parts`), so nothing below them moves with a click or a check. A longer sentence needs a look at 1,000 px, also with the Downloads panel open: under 640 px the parts stand in a row above (the last `@container` step).

- **What belongs to it, and the picture that differs** (#215, plan `docs/superpowers/plans/2027-01-02-what-belongs.md`, which has the measurements): "Eyes: green here, blue in 25 of 26". `BelongsRules` (Core) judges from the tagger's words, `BelongsWords` has every sentence,
  and the part "Belongs together" of the rating has its bars and boxes. It says nothing of whose face it is (#203), so Good is its best word.
  - **Nothing is judged that nobody has said,** but for a style: one look is what a style is. A concept has one thing, and the trigger word may name it.
  - **One answer, three places.** What the captions of a character leave out is what it always has (`Belonging.Answer`, `Into`): the drop dialog writes it into the new version's check file, the check shows and changes it, and "Write captions…", "Recaption" and "Write a better caption" take it for their
    choices (`CaptionChoice.For`), and the dialog gives a change back. A text of the user's own, and a preset of his, are never changed by it and say nothing of it. It is kept with what it was said of (`Belonging.Kind`): one of a character says nothing of a style.
    - **A box nobody has touched is no answer** (review rounds 1 and 2): `Always` and `MayChange` are both said, what is in neither is captioned as usual ("Not said yet"). A tick in the caption dialog answers for itself alone, also when nothing is written or
      another text is taken after it. Writing answers for all six boxes, but only while they stand as this version's character has them (`_isOfThis`): not with the text of a preset, also of one that is deleted in the open dialog, and not when the check file could not be read.
      Then the setting keeps what was written, or "Recaption" would write something else.
    - **What is changed is put into what the file holds** (`Belonging.Merge`, review round 3): the page may not know all of it, when the file was in use as it was opened.
    - **The caption dialogs open as they were left in every dataset, but for what a character always has** (`CaptionChoice.ForTheNext`: hair, eyes, skin, body, clothing, accessories stand as usual again): the next one's is another character.
  - The clothes have one answer, the `ClothingAnswer` of the variety. From the drop dialog it comes without the clothes' name (`Outfit` is empty): whatever most pictures show. One that was given for other clothes does not count, by one rule for the variety, this part and the captions (`BelongsRules.IsOfThese`); without the tagger's words, as on the Captions step, nobody can tell, and it counts.
  - **A picture that cannot be told never differs**, and colours the tagger mixes up are no difference (`PictureWords.MixedUp`). More than one in ten that differ: then the trait is asked about, and no picture is named. Of the eyes that is a note only: their colour is read by the light.
  - "It's fine" counts here, unlike for what repeats: then Studio has seen it wrong.
  - **The part is never Weak:** with a few more that differ it is the trait that may not belong to it, and a worse set would get a better word.
- **Trigger words** (#201, plan `docs/superpowers/plans/2027-01-02-trigger-words.md`): `TriggerAdvice` (Core) says what speaks against a word, `TriggerWords` has every sentence, and one window, `TriggerHelp`, is used in the five places that ask for one (Check, "Write captions…", the drop
  dialog, both training windows), opened by `TriggerLink`. **A version has one word:** every one of them begins with the one of its check, and a new one in "Write captions…" goes back there, when the check has one. A new place that asks for one takes these, with what the LoRA learns as `Kind`. It lies after the other dialog's markup, never inside: the keys would reach both.
  - **It says only what is known:** that everyday words and long random strings are bad was tested, on older models; whether a name or an invented word is better on newer ones nobody has compared. It never refuses a word.
  - **A caption without the trigger word is a Note,** set-wide, and holds no dataset back: AI-Toolkit puts the word in front of it. Nobody does so for Civitai as long as Studio sends nothing there (#183), and no sentence may say so. The export, which changes no caption, says how many do not hold it, for who trains elsewhere.

### A training in AI-Toolkit

#147 (design `docs/superpowers/specs/2026-12-31-train-with-ai-toolkit-design.md`, plan `docs/superpowers/plans/2026-12-31-train-start.md`). "Train with AI-Toolkit…" on the Train step starts a training in the AI-Toolkit the user has.
It copies one of his jobs there with the pictures, the name, the trigger word, the steps and the test prompts of the new one.
- **What is copied unseen can hurt** (review round 1): the job's own `name` in its process made the new training write into the old one's folder, `push_to_hub` would have put a private LoRA on Hugging Face, `dataset_path` trained the old
  pictures, and `use_wandb` would have sent the test pictures to a cloud (round 2). `TrainingTemplate.Fill` takes out what AI-Toolkit prefers to what Studio sets, and what belongs to the old training alone. A key that is found later goes there, and what the user would not guess goes into
  `TemplateFacts` and `TrainWords.OfTemplate`. All else stays as it is, also what Studio does not know.
- **One door:** `IAiToolkit` (Core, `Training/`) is the only class that asks AI-Toolkit, and only on this PC. `ITrainings` is the pages' door to it. Neither starts a training by itself, and AI-Toolkit is started by `IInstallations` alone ("Installations" below).
- **Never** a POST with an `id` (it would change a job of the user's) and never `/delete` (it removes the folder with the checkpoints). The answer of its settings call holds a Hugging Face token: only the two folders are read out of it, and it
  never reaches a log or an error.
- **The copy of an NSFW version that lands among Studio's own datasets is marked NSFW there** (review round 3; `DatasetExport.Mark`, every export into a folder): both apps may use one folder, and SFW mode would else show it as another dataset. It has settings of its own then, so a later export does not go into it.
- **What would end the training at its first line is refused before the start** (`WhyNotName`, `WhyNotWith`): `${` anywhere, also without its bracket, and letters Windows' code page does not have (`LogLetters`): AI-Toolkit prints the name into a log it opens without an encoding.
- **The steps are the template's until the user says otherwise** (#155). When its pictures can be counted (`TrainingTemplate.CountPictures`) and the set here is another size, the dialog says which number shows each picture as often, and takes it on a click. It proposes nothing under 500 steps, no
  more than 10,000 when they would rise, nothing for a batch size from 4 on (AI-Toolkit does not fill up a batch, so the rule is not true there), and nothing once a number was typed. A number that was **taken** is Studio's and is doubted again when the pictures change; the steps never change by themselves.
- **A name is used once.** AI-Toolkit goes on from what it finds in the folder of that name, also when the job was deleted.
- `StartAsync` has an order that must stay: the pictures first, then the job, the version's file, the queue. Whatever goes wrong before the job exists leaves nothing behind.
- What Studio remembers is in the version's `.studio-trainings.json` (`TrainingFile` alone reads and writes it), never in the old app's `config.json`. The state is AI-Toolkit's and is not stored.
- **"Not reachable" is never "failed":** the list keeps what was last known and says so once.
- **SFW mode:** `TrainingJobs.OfNsfwVersions` says which of the user's jobs belong to an NSFW version. Whoever lists AI-Toolkit's jobs filters through it, and no sentence names another job. When a file of an NSFW version cannot be read it is unsure, and then hides every job that is not known to be a safe version's. The job a training was made from (`StartedTraining.Template`) is left out in SFW mode always.
- **Bringing it home** (#149, plan `docs/superpowers/plans/2026-12-31-lora-home.md`): "Add to my LoRAs…" on a training. `TrainingOutput` (Core) reads what was saved, `LoraCopy` (Core) makes the copy, `TrainedLoras` (Electron, one at a time in the
  whole app) does all of it in this order: is the library open, copy, library, note. What fails before the library has it takes the copies away; what fails after it is only said.
  - **`LoraCopy` is the only way a file gets from AI-Toolkit into a LoRA folder.** AI-Toolkit writes in place and deletes old steps while it trains: a file has to be whole by its own header, older than 10 seconds and the same after the copy. It is
    never moved, and never replaces another file, nor another picture beside it (`{name}.preview_2`). What is there already is taken, half a pair too: only what is missing is copied (`OwnLoraFile.IsNew`).
  - `ILoraLibrary.AddOwnAsync` is the second way into the library, for LoRAs without a Civitai page: `DataSource.Manual`, one card for each name, a version for each step.
    Under the same name and path it is the same version, renewed: trigger words, base model, picture. With a folder for each base model, another base model is another place, and so a second file and a version of its own.
    The version's NSFW mark is read once more after the copy. **A row of another LoRA that had this place loses it** (review round 1), unless the bytes are the same: else the user's LoRA would get a page of Civitai's.
  - `TrainingOutput.Read` needs `TrainedModels.IsPair`: of Wan 2.2 14B one half can be trained alone, and half a pair is otherwise no step. The step of the last file, whose name has none, stands in its header.
  - Copying, hashing and the library call run off the page's thread, and the write goes through `UserWrites`.
  - `TrainedModels` proposes a base model only where the job leaves no doubt. A wrong one puts the file into the wrong folder.
- **Seen on every page** (#151, plan `docs/superpowers/plans/2026-12-31-training-in-the-footer.md`): `ITrainingWatch` (one for the app) knows the trainings that are not over and asks through `ITrainings.LookAsync`, every 15 seconds, every minute while AI-Toolkit does not
  answer, and by itself not at all when none is open. It starts and stops nothing. The footer's `TrainingFooterCell` says what it knows and **never names a training, in either content mode**.
  - It hears of trainings when Studio starts one, when the Train step tells what it has just learned of one (`Tell`), and when the list of datasets was read by whoever needed it: it never reads that list itself, so the start of Studio costs nothing. After a restart it asks for those
    of the last 14 days whose end nobody has seen (`StartedTraining.EndWasSeen`, in the version's file).
  - An end (finished, failed) stays in the footer until its Train step shows it; a click leads there. One that was stopped goes without a word: the user did that. When the user comes back to the window the ends are asked for as well (`LookAgain`): a failed one may go on by now.
  - **AI-Toolkit can go on with every training that is over, and tells nobody** (review round 2). So the watch keeps what the footer has no word for any more (stopped, or its end was seen) in `_aside`: shown nowhere, asked for by `LookAgain` alone. The Train step asks for its finished ones when it opens.
  - An answer that was under way when the step told something newer of a training counts for nothing (`_told`).
  - **The step tells the watch only what AI-Toolkit has just answered, never what it heard from the watch** (review round 1): the two told each other what each knew, and asked AI-Toolkit again each time, some 60 times a second. `TrainStepTests.WithTheRealWatch` runs both together; every other page test has a stand-in and cannot see it.
  - A training belongs to its version's folder. When that has another name or place (renamed, or moved into `V1`) it goes along; a copy of the folder, notes and all, takes nothing. After a restart the same training found twice is one, and seen when any of its notes says so.
  - Known limits: one whose program was killed counts as running for as long as AI-Toolkit says so, and one that begins is known up to 15 seconds later.
  - A silent AI-Toolkit changes nothing but `WatchState.IsSilent`. One that was never told of (`Job` is null) is not in the footer: nobody knows how it is.
  - Whatever starts the engine shows `TrainingRunsNote` first (`TrainWords.Runs`): both want the graphics card. Where the click itself starts it ("Write", "Write a better caption") it is a question. It forbids nothing.
- **The test pictures** (#153, plan `docs/superpowers/plans/2026-12-31-test-pictures.md`): "Test pictures" on a training opens `TestPictures`, a table in the page (steps across, the newest first; prompts down), read from the folder alone (`TrainingOutput.Tests`), so
  also of steps whose file AI-Toolkit has deleted. It looks again whenever `TrainingList` draws itself. **A `TestPictureItem` stays the same instance while its file is the same,** or an open viewer would lose its picture at every look; a picture that was not whole yet is another one then.
  - It is no dialog, because the viewer lies below dialogs, and it rates and deletes nothing; the one mark is the picture that was looked at last.
- **Which settings gave which LoRA** (#159, plan `docs/superpowers/plans/2026-12-31-compare-trainings.md`): "Compare" beside the heading, from two trainings on, opens `CompareTrainings`: a column for each, first what differs, then the newest test picture of each prompt (below ten prompts nobody would find the settings).
  - The settings are those a training **ran with** (`TrainingSettings.Read`: `.job_config.json` in its folder, which AI-Toolkit writes at each start), because a job may have been changed or deleted since. Only without that file AI-Toolkit's word counts. Studio stores none of it.
  - **Above the settings stands what they do not say:** "Trained until" when one was stopped early, and "Pictures" when the numbers differ. "The same settings" never means the same set.
  - **Two trainings of the list may have one folder:** the job and its folder were deleted in AI-Toolkit, and the name was used again. The folder is the newest one's; the other has no pictures and no settings of its own then.
  - A folder that cannot be read keeps its column as it was, and a sentence says why. Nothing here throws while it is drawn: a config that breaks (half a character in it) counts as not known.
  - `TrainingSettings.Compare` leaves out only what always differs (`Silent`). A setting without a name of ours is shown under AI-Toolkit's own, never dropped. A path is its last part, and in SFW mode "A file on this PC", also one below AI-Toolkit's folder: it may name what that mode hides.
  - A prompt is the same whatever the trigger word is, but the very same words come first: the trigger may be a common word.
- Tests use `FakeAiToolkit` and `MadeLora`; a page's tests have `FakeTrainingWatch`. A real training is a hand test and needs the owner's word.

### A training at Civitai

#182 (research with "As built" `docs/superpowers/specs/2027-01-02-civitai-training-research.md`, mock-up beside it in `assets/2027-01-02-train-at-civitai/`, plan `docs/superpowers/plans/2027-01-02-civitai-training-price.md`).
"Train at Civitai…" on the Train step shows what a training would cost and how much Buzz the user has. **It starts nothing, sends nothing of the set and pays nothing:** that is #183.

- **One door:** `ICivitaiTraining` (Civitai project, `Training/`) asks, on a client of its own beside the paced one, which follows no redirect. The key comes from `ICivitaiToken` alone, so that a sign-in can take its place.
- **The price is Civitai's answer (`whatif=true`), never Studio's number.** What has no answer says so; an old price is never shown for other settings. "No connection", "refused" and "not understood" are different things (`PriceState`).
  **A refusal has Civitai's words in it, or is a 402;** a no without a word may be a page of whatever stands before Civitai, and can be tried again.
  - **What came of the chosen kind of Buzz is what is shown, also a no** (review round 1): another kind's price stands in only while the chosen one is asked for. A no to one kind says nothing of the others, and the list is then asked for with the new kind.
  - A file of the settings that cannot be read right now is no missing key (`ApiKeyState.Unread`, `PriceState.KeyUnread`), and no key is not a refused one (`NoKey`).
- **`PriceRequest` is built from numbers only** (`TrainingRun`): no name, caption, trigger word, prompt or path can get in. **Never an `externalId`:** the real start would get the price request's answer back. Always `steps` and `epochs` together, never `resolution`.
  `NoPictureNameCaptionOrPrompt_IsInAnyRequest` holds it through the whole window.
- **The base models are one table, `TrainingBases`.** Pony, Illustrious and NoobAI name their checkpoint: without it Civitai trains plain SDXL and says nothing.
- **The balance is undocumented** (`buzz.getBuzzAccount`), so nothing depends on it: without it the line says so, and "enough or not" comes from a price request for each kind. It is never logged nor written down (`BuzzBalance.ToString` has no numbers).
  Where the number says "enough" and Civitai's price says no, Civitai wins.
- `CivitaiPrices` decides what is asked when: the same again asks nothing, a typed number is asked for after 500 ms, three at a time, the chosen model first. Another key forgets everything.
  Back in the window (`Renew`) it asks for the chosen model again, and for every one without a price, with "too little", or with one older than a minute. A "too little" of Civitai's counts until a balance is told that was asked for after it.
  A "too many requests" holds back every price, not only the one it answered (`CivitaiTrainingClient`).
- **Nothing about money is behind a click or a scroll:** all three kinds, the price and why there is none stand in `BuzzPanel`, which has to fit at 1,000 × 650 also with the balance not told. What is added there needs a look at that size.
  The reason has two lines, whatever Civitai says (the rest by scrolling, all of it in the tooltip): what one pays with must not move under the mouse.
- `CivitaiSet` says what Civitai would not take, before any price; for no picture, or more than it takes, no price is asked. A caption file that cannot be read is not called a missing caption. Green Buzz is off for a version marked NSFW.
- **Tests and looks at the page use a made-up server and key.** Nobody calls the real Civitai with the owner's key without his word, not even for a free price.

## Gallery

#74 (plan `docs/superpowers/plans/2026-12-22-gallery-page.md`, design `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`).
The pictures and videos of the switched-on gallery folders. **The folders are the data:** no database table, no
index file, and reading writes nothing into them.

- **The page says "Reading your gallery" only while nothing is known** of the folders that are set: a look over other folders than the
  one before starts from `NotRead` when the list holds no files (review round 3), or "No gallery folder is set." would stand there while the
  first folder is read. Otherwise a known state, an empty one too, keeps its text and its
  buttons while a further look runs (review round 2): every focus starts one, and a click that also brings the window to the front
  would find "Open Settings" gone before the mouse is up. A look is started and not awaited by the page, which renders when the
  look begins and when it ends.
- **One list** (`IGalleryList`, a singleton, in memory). Nothing reads it at app start: the first visit of the page does. It looks
  again on Refresh, on `WindowFocus.Returned`, whenever the page is opened (what is known shows at once), and on
  `GalleryFolderChanges` once it was read at all.
  - A look that finds nothing new keeps `Current` the same instance. A look that fails as a whole keeps the files and sets `Error`;
    a settings file that cannot be read is such a failure, never "no folder is set".
- **Reading** is `GalleryFiles.Read` (Core): which file is what is `DatasetFiles`' answer (the old app's lists), size and times come
  with the folder's listing, never from a `FileInfo` per file. `.thumbnails` is not searched; it gives a video its preview picture.
  - **A file is listed once,** also when gallery folders overlap, are spelled differently, or are links themselves. Known limit: only
    a gallery folder itself and the links below it are resolved. A link **above** a gallery folder is not seen, so `link\sub` and
    `real\sub` (`link` leads to `real`) list a file twice.
  - **A file's `Root` is the innermost gallery folder that holds it**, whatever the order in the settings (review round 1 of #76): what
    lies directly in one of them is in no sub-folder. A file behind a link belongs to the folder the link lies in.
  - **A folder that cannot be read is never "empty"** (review round 1): a gallery folder goes into `NotReachable`, a folder inside one is
    counted in `FoldersNotRead`, and the page says both. A folder is read whole or not at all.
    - **The page counts them and never names them** (#107): one line however many they are, or the paths push the pictures down. Its button leads to
      "Gallery folders" in Settings (`GalleryPage.GalleryFoldersAddress`, the `id` of that section's heading), which lists them and can remove
      the dead ones. The Console has the gallery folders' names as the detail of a warning, written when something new cannot be read ("The log"); of the folders inside
      one, only the number is known.
  - A link (junction, symbolic link) is followed once, and never back into a gallery folder or above one, so nothing is read in
    circles. A folder Windows hides as its own (hidden and system: the Recycle Bin of a drive) is left out.
- **The datasets' media parts are reused as they are:** a file is handed on as a `DatasetMedia`, and `DatasetMediaKeys`,
  `DatasetPreviews`, `DatasetMediaEndpoint` and `DatasetThumb` serve and draw it. They only ever knew "a file"; "Dataset" in their
  names is history. No copy of them, no second cache folder.
- **`GallerySession`** (scoped) holds the window's layout, selection and items. **One `GalleryItem` per path for as long as the file
  is listed; a changed file changes its item in place** (`File` is another instance then, and the tile draws again for that). So a
  picture that is changed on the disk stays selected and open in the viewer.
  - A picture's size is read by `PrepareAsync` alone (eight at a time, once per file, off the page's thread), in every layout.
    `GalleryItem.AspectRatio` never reads: a render asks it for hundreds of tiles. What the scroll brings into view is
    drawn when its size is known. Only a file that is new, or changed, among the tiles already drawn is drawn once before: a new one as a
    square, a changed one with its old proportions. A file that cannot be read right now (locked) keeps its size unknown, so a
    new list and the viewer ask again; `DatasetPreviews` keeps only answers that came from the file.
  - The layout (`galleryLayout`: Showcase, Grid, Masonry) saves itself on change; one that cannot be saved is used all the same, and the page says so.
    A name this build does not know is Showcase. In Masonry the slider is the least column width.
- **What is NSFW** (#75, plan `docs/superpowers/plans/2026-12-22-gallery-sfw-marks.md`) is `GalleryNsfwRules.Judge` (Core): the
  user's mark, else a rating that counts ("general" and "sensitive" are safe, anything else is not), else **not checked, which counts as safe. That last rule is one constant,
  `UncheckedIsNsfw`,** and it stays false: the owner's answer was to blur such a file, not to hide it (#89, below). A video has no
  rating, only a mark.
  - **A rating counts (`GalleryNsfwRules.Counts`, #101)** when it belongs to the file (`Belongs`: same size, last-write time within one second, never a video) **and says NSFW, or the
    file is known to be a still picture.** A tagger sees the first frame alone: "NSFW" of one frame is true of the file, "safe" is not. While nobody has looked, "safe" does not count.
    **Whoever asks whether a file has a rating asks `Counts`**, never `Belongs`: the badge, the blur, the tags and both numbers of unchecked pictures are then of the same files.
- **Which rated pictures are still** (#101, plan `docs/superpowers/plans/2026-12-24-gallery-animated-imported-ratings.md`) `StillLook` finds out, a singleton in
  `Services/Gallery/Tagging/`: one look per rated file, for the ratings the import from the old app brought, and those from before #101. Nothing on the screen says so; the log has a step.
  - Nobody starts it: `GallerySession` takes it as a dependency, so it is there from the first Gallery window on and never at the start of the app. From then on it follows the list, the
    ratings and the library.
  - **One pass at a time, and at most one after it.** A pass that notes something raises `IGalleryMarks.Changed`, so one more follows. One that notes nothing must raise nothing: a file that
    can never be read would keep it going for ever.
  - **An idle pass reads no rating** (review round 1): every focus of the window makes two passes, a star and a batch of the tagger one each. After a pass that had nothing to look at, the next ones
    ask `GetNotLookedAtAsync` alone (how many ratings nobody has looked at, and the highest number among them) and end there while that answer and the list's files (the instance) are the same.
    It is asked **before** the ratings are read, or one that comes in between would never be looked at. **Whoever changes a rating's row in place, or sets `IsStill` back to null, breaks that.**
  - It looks only at listed pictures, in the list's order, four at a time; `AnimatedPicture.Of` says what a file is (JPEG and BMP by their first bytes). The file must be the rated one before and after the
    look, and **one that is not on this PC is never opened** (`SeenFile`, by its attributes): a cloud folder would download it, and nobody asked for this look. What it found is saved by 500, or after 2 seconds.
  - **What it found is said of the rating, by the rating's own size and time,** which may be a fraction of a second away from the file's: with the file's time it would never be noted, and looked at for ever.
  - `LookAsync` ends with the pass that knows everything there was at the call. "Check my pictures" waits for it before it picks its pictures, or still ones with an imported rating would be tagged
    again; its question and "Check all pictures again" do not wait.
  - That a picture was looked at makes no other rating of one that counted before: `GalleryItem.Judge` keeps the instance, so its tags stay and nothing is arranged anew.
  - Known limits: during the one pass after the update (8,000 files: 3 s) "safe" ratings do not count yet, and the question of "Check my pictures" may name more pictures than the run looks at. A
    rated picture that cannot be read is tried by every pass, which every focus of the window makes; as long as there is one, every pass reads all ratings (50,000: 0.2 s). A picture a cloud
    folder keeps online only is such a one: it stays "not checked" until it is on the PC, and every pass asks the disk for its attributes once and ends its log step at Debug. **A file link
    is not followed** (`FileInfo` gives the link's own attributes): a link in a gallery folder to an online-only file looks as if it were here and is opened. No real cloud folder was tried.
    An animated picture whose first frame is safe and a later one NSFW is "not checked", not NSFW.
- **What nobody has checked is blurred in SFW mode** (#89, plan `docs/superpowers/plans/2026-12-22-gallery-blur-unchecked.md`).
  `GallerySession.Blur` is the one place that decides it and sets `GalleryItem.IsBlurred`, which the tile and the viewer draw: SFW mode,
  the library known, verdict `NotChecked`, and not unblurred by the user. Never blurred: what has a rating that counts or a mark, and anything in
  NSFW mode. Such a file is shown, selected, counted, filtered and starred like any other.
  - **Unblurring is this window's, for this session, and never saved:** a reload or a restart blurs again, a switch to NSFW mode and back
    does not. It arranges nothing and asks nobody: `Shown` stays the same instance, only `GalleryView.Blurred` is another number.
  - **There is no "all"** (review round 1): the session knows only the files he chose to see (`_chosen`), and the button beside the number
    is about the files that line counted, never about one the search or a filter hides, or one that comes later. "Show it" for the one
    file a search had found made the whole gallery sharp.
  - **What he chose is remembered as the file it was,** by path, size and time (review round 1): another file under the name, also under
    that of a deleted one, is blurred. A file that leaves the list is forgotten, and blurred when it comes back.
  - A mark ends it: Safe makes it sharp for good, NSFW hides it. **Whoever says "NSFW" takes back that he chose to see it** (review round 2):
    a mark of this or of another window, or a rating; `Judge` forgets it, nobody else. A mark Safe that is taken back does not. **What SFW mode hides stays as it was
    drawn until it has left the screen** (marked or rated NSFW, or the library cannot be asked any more): it is on it until the grid and
    the viewer have the new list. A changed file gets its blur before it is published in its item, and loses it again when it is judged safe.
  - The tile: "Not checked" and a real button "Show" (always there, not only on hover), in the tile's one `TileTool`; a click on the words is one on
    the tile. The line that counts the unchecked files says that they are blurred, or how many of them are, and has "Show them"; or that
    the user chose to see them, and has "Blur them again". It is one button that changes, so the focus stays, and it takes no second
    click within 400 ms. "Show" on a tile is under the star's rule: not within 400 ms after the grid was given another list. Within 400 ms
    after it the tile takes no click (`SelectableGrid.IgnoresClick`): the button is gone by the second click of a double-click.
  - The blur is as wide as 16 % of the drawn tile's height (`.ga-blur` in app.css, `cqh`), not of what the slider says: one column in a
    narrow window is twice as wide. A fixed one leaves a big tile readable.
  - How a blurred picture was made is not read (`PrepareAroundAsync`), and a read that waits is dropped when its picture is blurred meanwhile.
  - **What the viewer's panel says is of the listed file too:** when another file has its name by now (`DatasetMediaKeys.IsAsListed`, asked after
    the read), neither its generation data nor its size is taken, in time or late, and there is no panel. A look at the folders begins,
    which nobody waits for (`GallerySession.LookForAnother`): once for one listed file, and for the same picture not again within 5 s after
    that look ended, or a file that keeps changing would keep the folders busy. One that cannot be opened says why, as ever.
  - **The size of a file that is another one since is read again by the session** (`GalleryItem.SizeIsStale`, after a look; review round 2), and
    `Changed` says when the shape is another one: the grid hands a tile over once, and a changed file changes no list. Only a size somebody
    had asked for.
  - Known limits: the window draws the blur, so the picture's own address still gives the sharp file to whoever asks for it; with 32,000
    files what was sharp in NSFW mode stays so for 2 to 5 frames after the switch, until the new view is made.
- **The page draws, selects and opens `GalleryView.Shown`, never `Items`.** The session works the view out once per change (the
  files, the library's answer, the mode, the toolbar, the search, the day), never in a render: what is shown and in which order, the
  groups, how many SFW mode and the filters hide, how many of the shown ones are not checked. What is the same stays the same
  instance, so an import batch that says nothing new draws nothing, and nothing is worked out twice for the same `Basis`.
  - `GallerySession.View` is always of the mode as it is now: whoever asks first after a switch makes the new view, from memory.
  - A file the session has not seen is judged before it is in a view, also when nobody has heard of the new list yet.
- **While the library cannot be asked, SFW mode shows no picture:** "Opening your library", or why it could not be opened or read (a
  failed read of an open library is tried again by itself, then at every Refresh and focus). NSFW mode shows the files, without
  badges, and says so.
- **A mark counts from the click on, whatever its save or an older read takes** (review round 1). `GallerySession` keeps the marks asked
  for in this window as an overlay by path (`_asked`), and `Judge` is the one place that decides: the overlay's mark, else the
  library's. `MarkAsync` puts it there, rebuilds the view and raises `Changed` before it saves anything.
  - An entry goes only when its save failed (the sentence is said on the page and in the viewer), or with the answer of a **read of
    the library that started after its save had ended**: a read counts when it starts, a save notes the count when it ends. Never
    settle an entry by its value, nor as soon as its save returns: a read that began before still knows nothing of it.
  - Every request has a click number. A save speaks only for the entries that still carry its number. The saves run one after the
    other, in the order they were asked for. After each the library is asked again, or another window's newer mark could stay hidden.
  - Known limit: a mark is on screen at once and in the library within about half a second, during an import within a few seconds.
    Closing Studio in that time loses it.
- What nobody checked is counted apart for pictures and videos: no tagger looks at a video.
- **"Check my pictures"** (#82, plan `docs/superpowers/plans/2026-12-23-gallery-check-pictures.md`): Studio's own tagger gives the pictures their ratings
  and tags. `Services/Gallery/Tagging/`; what needs no native library is in Core (`TaggerWords`, `TaggerSquare`).
  - **One run in the whole app** (`IPictureChecks`, a singleton built like the import): started by the user alone, it goes on whatever page is open, and
    every window shows it. It never throws: whatever is in the way (the import runs, the library is not open, the download was cancelled) is its end, with
    a sentence **that names no file**, because SFW mode shows it too.
  - **It looks at every picture of all gallery folders,** whatever the page shows, that has no rating that counts for it (`GalleryNsfwRules.Counts`), newest
    first; also at one the user marked: his mark wins all the same. "Check all pictures again" is the same run over all of them; an old rating stays until
    its new one is saved.
  - **A picture that moves is never judged by its first frame** (review round 2): the tagger sees one frame, the viewer and SFW mode show them all. So a run leaves
    animated pictures out, as it leaves out videos: they stay not checked, and blurred in SFW mode. `AnimatedPicture` asks what is in the file, never its name: more
    than one frame (GIF, WebP), or an `acTL` chunk before the first `IDAT` (PNG: Skia shows one picture, the browser plays it). They have their own count and sentence,
    and an older rating of such a file is left as it is: one that says NSFW counts, one that says safe does not (#101). **A format added to `DatasetFiles.ImageExtensions` needs an answer there.**
    When nothing else is left, the run ends before the tagger is fetched or loaded: it looks for the first picture that may be a still one (mostly the very first file).
  - **Saved is the file that was seen:** its size and time are read before and after the tagger looked, never taken from the list. A file that changed
    meanwhile, or cannot be read, is only counted, named in the run's last line of the log, and tried by the next run.
  - A batch is 25 pictures or 10 seconds (`IGalleryMarks.SaveChecksAsync`: the whole row and its tags are replaced, marks never touched), and the last one is
    saved however the run ends. A batch that cannot be saved goes with the next one; the third refusal in a row ends the run. The last batch, which no other
    follows, is tried three times too, a second apart, also after "Stop"; then the run has failed, and its sentence counts only what was saved. A library
    that was closed is not asked again. A mark of the user goes first.
  - **"Every picture" is never said when a gallery folder, or a folder inside one, could not be read** (`GalleryWords.NothingToCheckText`): the question and the end
    say how many (`UnreadText`, the page's own words), and the names are in the log's detail alone.
  - **The question's number is not the page's** when the user marked pictures himself: the page counts them as judged, the run looks at them. So the question
    says how many of its pictures those are.
  - **The tagger and the import share the table of words:** each reads the words the other added inside its own transaction.
  - **Its files** (`TaggerModel`: one fixed revision on Hugging Face, size and SHA-256 as constants) come through the download queue alone
    (`DownloadKind.StudioTool`) into `StudioPaths.ToolModelsFolder`, which is no cache. `TaggerFiles` looks at size and hash before every run, first where
    the queue says the file is, then in the folder, also under a name with a suffix. A stop pauses the download, a start continues it.
    - **A job that left the queue's list was not cancelled by that alone:** "Clear list" takes a finished one out while the other still loads. Its file decides, looked
      at once (361 MB).
    - **A file that cannot be read right now is no damaged one:** nothing is fetched, and the run ends with a sentence that says so and names the console, which has the file. Only a file of another size or hash
      is fetched again.
    - However a run ends while it waits for the queue, what it asked for is paused, unless the check of a dataset still waits for it (#141); the next start continues it. An error of the pausing is a warning and never takes the place of
      why it ended.
    - A start tells every job to go on, not only a paused one: a transfer that is still ending after a pause says that it runs.
  - **ONNX Runtime is touched only in `OnnxPictureTagger` and `TaggerRuntime`,** behind `IPictureTagger`. **Only `TaggerRuntime.Open` makes a session,** and there is no
    `TaggerRuntime` without the telemetry having been switched off. The processor alone, half of its threads, which do not spin. **The Gallery's run and
    the check of a dataset share one model** (`UseAsync`, #141): it is unloaded when the last of them has disposed its use. Another execution provider needs the owner's word ("Licences").
    - Tests hold: the variable `ORT_DISABLE_TELEMETRY` is there before the environment is made, the number of threads, and that "no spinning" is among the settings
      a session is given. **No test can hold the rest, only the code's shape:** ONNX Runtime does not say whether its telemetry is off, nor
      what settings a session has. Read `TaggerRuntime` before changing it.
  - **A picture is decoded smaller** (JPEG in eighths, WebP) only when its longer side is then still at least twice the model's; else in full
    (`TaggerPicture.SizeToDecode`). Skia answers with the nearest size it has: measure its answer, never the size that was asked for.
  - The run says something several times a second: `GalleryCheckLine` draws itself, and the page is drawn only when a run begins and ends. Which of the two it is, only the
    page's own thread asks.
  - Known limits: a picture on a drive that does not answer holds the run, and its stop, until Windows gives up. A file that is no picture is tried
    by every run.
- The viewer's tags are those of the open picture, read when it is shown, and only when their rating counts for the file as it is now. **All files' tags
  are read only for the filter by tags** (#83, below), into an index of its own that the viewer does not use.
- **How a picture was made** (#78, plan `docs/superpowers/plans/2026-12-22-gallery-generation-data.md`) is read from the file when the
  viewer shows it (`GallerySession.LoadGenerationAsync`), for that picture alone, never for the list or a neighbour, and stored nowhere.
  `GalleryGeneration.InfoOf` is the one place that turns the readers' answer into the panel's words. A fault of the file is said with
  the system's reason; one of the readers with a fixed sentence, because theirs hold the parser's words ("BytePositionInLine: 46").
  - **The reads run one after the other, and one that has not started is dropped when its picture left the screen** (review round 1:
    stepping over 59 slow files had 58 reads running). The page asks `LoadGenerationAsync` with the question whether the picture is
    still wanted. Nothing waits for it, nor it for anything: the picture's size and tags, its generation data and its neighbours' sizes
    are read apart, and each is drawn when it is there (`GalleryItem.PutTogether`).
  - **Nobody waits longer than 2 seconds** (`GenerationLimit`, review round 2). A read that takes longer answers `TookTooLong`: the panel
    says that the data could not be read, and the next picture gets its turn, also when a network drive does not answer. **The read goes
    on, and its answer comes late** (review round 3: an ordinary picture that a sleeping disk or a busy PC held back was said to be
    unreadable for good): the item takes it (`TakeLate`) if its file is still the same, the session raises `Changed`, and the panel shows
    it with nobody touching the page. Until then the file is not read a second time. So no wrong answer is kept; only a drive that never
    answers leaves the sentence where it is.
  - A reason that comes late ("The file could not be read: …") stays while the file is tried again, and **the
    page hears of a late reason once for the file as it is,** whatever the later ones say: who hears of one asks again, and the page and
    the read would call each other for ever. Late data is always news.
  - `GalleryItem.Info` belongs to one `File`: as soon as the file is another one it is null, and the next look at it reads again.
    Callers that ask at once share one read.
  - **A file that could not be read is said and never kept:** whoever asks next reads again. The item keeps the instance as long as
    the answer says the same (`GenerationInfo.SaysTheSameAs`, LoRA by LoRA; the record itself compares lists by reference), and the
    page compares instances (`Viewed`). A new instance for the same answer would draw the viewer for ever.
  - The size is the file's own, from its header. A settings text is never asked for it, and a video has none.
- **The toolbar** (#76, plan `docs/superpowers/plans/2026-12-22-gallery-toolbar.md`; `GalleryToolbar`, a row between the notes and
  the selection bar): sort, date range, groups, pictures or videos, "Include sub-folders", tile size.
  - **The pipeline, in this order:** all files → the content mode → the user's filters (sub-folders, kind, date, favorites, ticked tags, search) → the sort →
    the groups. `GalleryArrange` (Core) does all but the mode; `GallerySession` calls it on the thread pool. Only a switch of the
    mode and a mark are worked out where they are asked for: what SFW mode hides must be gone at once.
  - **Every number is a file of the enabled gallery folders, and they add up:** all = hidden by SFW mode + hidden by the filters +
    shown. A file is counted once, by the first filter that hides it. The filters never see, count or name what SFW mode hides.
  - What the filters hide is said in one line (`.ga-filtered`, `GalleryWords.FilteredText`) with "Show all", which undoes every
    filter and the search and leaves the sort, the groups and the tile size. A filter that is added needs its number there.
  - Every choice saves itself into one key, `galleryView`; each field that is missing or unknown is its own default. The slider saves
    when it is let go (`change`), the tiles follow it at each step (`input`). The search text is never saved.
  - **The first start's choices are never saved over the user's** (review round 1): when the settings could not be read at the start
    (`SettingsLoad.IsUnread`, or an error), the next save reads them first, takes every choice nobody has touched, and saves nothing as
    long as that fails.
  - The viewer without a picture says who hides them: SFW mode, the filters ("Nothing matches your filters."), or both ("SFW mode and
    your filters hide everything else."). While the library cannot be asked it blames no filter.
  - A page that is opened waits ("Reading your gallery") until the view has the box's text, so a text of another page never draws the
    whole gallery first. Once it was there, typing takes nothing off the page until the narrowed view is ready.
  - Dates are the creation time in the PC's local time; ranges start at local midnight. A timer makes the view new at midnight.
  - A group's grid key is its label, never the heading with the count. Two gallery folders of one name are one group.
  - The controls' `@key` changes only when a value comes from elsewhere ("Show all"): keyed by the value, a select would lose the
    keyboard focus at each arrow key.
  - The place `keepScroll` keeps belongs to one arrangement (layout, choices, ticked tags, search), not to a tile size.
- **The filter by tags** (#83, plan `docs/superpowers/plans/2026-12-24-gallery-filter-by-tags.md`): the toolbar's toggle "Tags" opens `GalleryTagsPanel`, a column
  beside the files; a picture is shown when it carries **every** ticked tag. The ticked ones stand in a strip above the grid, also while the panel is closed.
  - **`IGalleryTagIndex` (a singleton) holds the tags of all checked files in memory,** because a mark and a switch of the mode make the view new at once and must
    not ask the library. Nothing is read until a window opens the panel or ticks a tag (about 1.5 s for 30,000 files with 25 tags each). From then on it
    follows `IGalleryMarks.Changed` **by what is new alone** (`GetTagsAfterAsync`: ratings with a higher `GalleryChecks.Id`; a file that is checked again gets a new one),
    one read at a time. Whoever writes checks another way than by deleting and inserting the row breaks that.
  - **A file's tags count only when they are of the very rating the session holds** (`GalleryTagsView.TagsOf`, the one place): `GalleryItem.Check` is not null, and the index's
    tags have the same file size and time (`GalleryTaggedFile.AreOf`). So a video, a picture that changed since and an unchecked one have none, though the index
    may hold some for the path; nor has one that was checked again, until the index has read that too (review round 1: SFW mode named the old rating's tags).
    Therefore tags are counted in C# over the session's items, never in SQL.
  - **A tag's number is how many of the files that are shown carry it,** so it is what would be left after ticking it. Worked out in `Rebuild` with the view
    (`GalleryView.Tags`), only while this window's panel is open.
  - The ticks and whether the panel is open are the window's (`GallerySession.Ticked`, `IsTagsOpen`), outlive the page, and are **never saved**: a filter that comes back at the
    next start would hide most of the gallery without a word. "Show all" clears the ticks.
  - The tags come **before the search** among the filters: the search's note takes "shown and hidden by the search" for all files, which is true of the last filter only.
  - **SFW mode never names a ticked tag that no file carries which the mode leaves** (ticked in NSFW mode): it goes on filtering, the panel leaves it out, and the strip counts it
    ("1 tag not named in SFW mode"). `Tags.Ticked` and `Tags.Unnamed` hold such names: only `Tags.Named` and `Tags.List` are for the screen. What was typed into the
    panel's text box may be such a name too, so the switch to SFW mode empties it.
  - **It fails closed:** while the tags or the ratings cannot be told, ticked tags hide everything, and a note says why.
  - In the text box a blank and an underscore are the same. The list draws 200 rows at a time and searches all of them.
  - A ticked row moves to the top, and the browser drops the focus of an element that is moved, as of one that goes: the panel gives it back
    (`dnShell.focusIfNone`), to the row, or to the text box when the row is gone, whoever changed the list. Without the focus in the panel Esc does not close it.
    **What had it last is ended by the next `focusin` in the panel, never by a `focusout`:** the browser sends one too when the whole window loses the focus (review round 2). Within 400 ms after a tick no **other** row takes a click (the second
    click of a double-click), and so it is with the strip's buttons. With its last tag the strip goes and the selection bar takes its place, so within that time **no button of the
    bar takes a click either** (`SelectionBar.IgnoresClick`; the page guards its own tools there: a new one goes through `FromTheBar`).
  - **An event in the panel draws nothing by itself** (its own `IHandleEvent`, as `SelectableGrid`'s): a handler that changes something calls `StateHasChanged`.
- **The favorites** (#77, plan `docs/superpowers/plans/2026-12-22-gallery-favorites.md`) are the old app's: one `.favorites.json` per
  folder, a JSON list of file names, which **both apps write**. `GalleryFavorites` (Core) is the only reader and writer of it;
  `OldAppFavoritesContractTests` holds a copy of the old class, and the bytes of both are equal. Any change of the format starts there.
  - **The folder is listed first, then the file is read again, changed and written, with nothing slow in between** (review round 1:
    listing 20,000 files between the read and the write lost what the old app wrote meanwhile). The entries of files that are gone are
    dropped in the same write, after a second look: for each of up to 16, by one more listing for more. An empty list deletes the file. A damaged file is set aside as `.favorites.json.bad`; one that cannot be read is never replaced. When the
    folder cannot be listed nothing is written, or an unplugged drive would empty its lists.
  - **`IGalleryList` owns them, reads and writes** (`GalleryListState.Favorites`, `SetFavoritesAsync`), so every window shows the same
    stars. A look notes each file's size and time from the folder's listing and reads only what is new or changed; one in use keeps
    what was known of its folder.
  - **The order rule:** `GalleryList._turn` is held by a look from before it reads the favorites files until `Current` is replaced, and
    by a save from before it reads its file until then. `Replace` is the only place that writes `Current`, always with the favorites as
    they are known at that moment. After a save the folder has no size and time (`Seen` is null), so a look that had listed it before
    asks the file itself: it can take no star back. The folders are listed without the turn, because that takes seconds.
  - A save that failed for any folder starts a look, which nobody waits for: a file that is gone would fail every further click.
  - `Replace` keeps the instance of the files, too, when they are equal: another one makes every window arrange everything anew.
  - **A star shows when it is saved, not before** (unlike a mark): `GallerySession.FavoriteAsync` asks the list, and the flags of the items
    follow `Current`. The save takes milliseconds, so there is no layer of stars that are only asked for. Why one failed is said on
    the page (`.ga-favorite-problem`) and in the viewer.
  - **Why one failed names no file that SFW mode hides** (review round 1): the sentence holds a file name or a path, so the session keeps
    the files of that call beside it, and says only "Some favorites could not be saved." while SFW mode hides one of them. It is
    worked out with each new view (`SayFavoriteProblem`), so it follows the mode, the marks and the library. A file that has left the
    list counts by what was known of it last.
  - **A click on a tile's star is not taken within 400 ms after the grid was given another list** (`ViewerSession.MeantForTheOneBefore`):
    with "Favorites only" on the next tile slides under the mouse, and a double-click took two stars. The bar's buttons are not under
    this rule. When the star's own tile leaves, the grid takes the keyboard focus, or Ctrl+A and Esc would not reach it, but only
    when nothing has it by then (`dnShell.focusIfNone`): the user may be in the search box or in the viewer.
  - `GallerySession.RefreshAsync` never takes the lock on the caller's thread, also not to ask an unreadable library again: the page calls
    it before its first render, and an arrangement may hold it.
  - "Favorites only" is a filter like the others: counted ("N without a star"), saved (`galleryView.favoritesOnly`), undone by "Show
    all". Only while it is on do the favorites belong to the `Basis`: otherwise a star arranges nothing anew.
  - The bar's button gives stars to a mixed selection (`FavoriteToggle`); "Select N favorites" selects those that are shown.
- **Deleting** (#79, plan `docs/superpowers/plans/2026-12-22-gallery-delete-explorer-copy.md`) moves files to the Recycle Bin, one after the other,
  and never deletes for good: `GalleryPage` asks (`GalleryDeleteDialog`), `GallerySession.DeleteAsync` takes only what is shown,
  `IGalleryList.DeleteAsync` does it through `IRecycleBin`.
  - **The list owns it**, for the reason it owns the favorites: a look that had listed a folder before must not bring a file back. The list notes for
    each moved file how many looks had begun (`_moved`), and a look drops those that were moved since it began. A later file of the name
    is shown by the next look.
  - It gives the bin nothing that is not in `Current.Files` when its turn comes, and never a folder. What the bin refuses stays listed and is
    returned. A file somebody else deleted meanwhile is neither: it is not "still in your gallery", and the look that follows takes it out.
  - **What SFW mode or a filter hides is never deleted, also when it was selected a moment ago** (`GallerySession.OnlyShown`). The open question
    follows the mode: its number is of the files that are still shown, and it goes when none is. Once it was answered, what was shown then is
    moved. **The dialog names a file only if it is shown at that very draw,** also while it works, which may take seconds (review round 1); a
    hidden one is counted ("1 picture", "and N more"). Only the one file this very work has moved keeps its name until the dialog closes, unless
    SFW mode hides it (`IsHiddenInSfwMode`).
  - **The star and the NSFW mark are taken back right after their file went, before the next one is tried, and awaited** (review round 1): at the
    end of a long run they would be those of a new file of that name. The library is asked once per run which files have a mark. Such a file
    leaves `Current` in the same step, without a word: without its mark it would count as not checked, and SFW mode would show it. A
    failure of either is not said. The tagger's rating stays: it belongs to a file's size and time.
  - Marks and stars that were asked for before are saved first. A stop while that lasts means that nothing was tried.
  - The session knows what it sent to the bin **before** it is sent, each file right before its turn: the viewer asks why a picture left while the call still runs.
    One that still waits is not among them: it may leave the list for another reason (review round 2 of #80).
  - The answer's place is taken by "Cancel", and that one's by "Close": neither takes a click within 400 ms after it came there.
- **"Show in Explorer"** (#79) opens one window per folder with the first selected file of it (`ExplorerWindows`); more than three only after a
  question. **Ctrl+C** puts the selected files on Windows' clipboard (`IClipboard.SetFilesAsync`), and the page says how many, or that
  they could not be copied, until the list or the selection changes.
  - Electron's clipboard takes no files, so `WindowsFileClipboard` calls Windows itself: `CF_HDROP` and "Preferred DropEffect" = copy. The bytes
    are made by functions with tests. **No test and no script ever calls `SetAsync`: the clipboard is the user's.** The same holds for the
    real Recycle Bin.
  - **Never press Ctrl+C in the Gallery in a headless check.** `ElectronDetection.IsActive` is true of every build for Electron, also when Electron does
    not run: the page then gets the Electron classes, not the `Null…` ones. Their calls end nowhere, because nobody is at the other end, but
    Windows' clipboard needs no Electron. `ElectronClipboard` therefore asks for a window of Studio's first (`ElectronDetection.HasWindow`). **Any new call that goes to Windows
    itself needs the same guard.** `WindowsVideoPictures` (#93) has none on purpose: it only reads a file and touches nothing of the user's.
- **Dragging files out** (#81, plan `docs/superpowers/plans/2026-12-23-gallery-drag-out.md`): a tile dragged out of the grid (every layout) hands the file
  itself to Explorer, ComfyUI or any program that takes files. `GalleryPage.DragOutAsync` works out the files, `DragPicture` makes the picture beside
  the mouse, `IFileDrag` asks Electron. Nothing in the gallery changes by it.
  - A selected tile takes the whole selection, its own file first; any other tile its file alone, and the selection stays. **Only what is shown**
    (`OnlyShown`), asked again when the picture is made: a switch to SFW mode in that moment stops the drag. The viewer has no drag.
    - **First the files, then `IsBlurred`** (review round 1): only asking for the session's view brings the blur up to date after a switch in another
      window. The other way round the sharp picture was beside the mouse in SFW mode.
  - **A blurred file is dragged, but its picture is never in the drag picture:** a plain sign stands for it, as for a file without a preview and for
    one whose preview is not there within 150 ms (the mouse button is down while it is made).
  - **The drag is Electron's `webContents.startDrag`, through a host hook** (`ElectronHostHook/`, Studio's only code in Electron's main process):
    Electron.NET has no call for it. **Nothing compiles that folder:** the `.js` files ship as they are (`TypeScriptCompileBlocked`), and the `.ts`
    files are the same bytes, there only because Electron.NET counts them. `HostHookTests` compares them: change both.
    - The hook checks everything itself: a window that has the focus, 1 to 5,000 absolute paths, each a file right now. Electron.NET 0.7.0 sends the
      arguments of `HostHook.Call` as **one array**. Never `CallAsync`: the hook answers nothing.
    - **A message of more than 1,000,000 bytes to Electron ends the connection, and with it everything Studio asks of Electron.** `ElectronFileDrag`
      therefore starts nothing for more than 5,000 files or 900,000 bytes. Whoever sends Electron a list of any length needs such a limit.
    - It asks for a window of Studio's first (`ElectronDetection.HasWindow`, shared with the clipboard). **No test and no script starts a real drag.**
    - **Right before the call it asks Windows whether a mouse button is still down** (`MouseButtons`, review round 1): Chromium drops a drag that starts
      with none down at once, on whatever is under the mouse. Nothing slow may come between that question and the call.
    - **One drag at a time is only kept by the hook's call,** which holds Electron's main process for as long as the drag lasts: a second `startDrag` during
      one would crash Electron. Whoever moves it out of there adds a guard. Every other call to Electron waits meanwhile.
    - What the hook does is tested in plain Node (`HostHookTests` runs `TestData/HostHook/run-hook.js` with a stand-in for Electron).
  - Only one reason for a drag that does not start is said: **too many files** (`FileDragResult.TooMany`, a note that goes as the one about Ctrl+C does), because
    nobody could guess the limit after "Select all". Every drag, and why one did not start, is in the log (#99). An error of `startDrag` itself is written to Electron's own output.
- **Adding to a dataset** (#80, plan `docs/superpowers/plans/2026-12-23-gallery-add-to-dataset.md`): "Add to dataset…" in the bar and "Send To… →
  Dataset" in the viewer open `AddToDatasetDialog`. It asks where (a dataset or a new one, a version or a new one) and whether to copy or to
  move; **the adding is the datasets' own `AddPicturesDialog` and `DatasetImport`, never a second way.** Only the pictures and videos are handed
  over; a `.txt` beside one is not looked for.
  - The datasets and versions offered are what `ContentRules.Filter` leaves of the one list, as on the Datasets page. Only the files that are shown
    at "Add" are added.
  - After "Add" the folders are read once more before anything is changed, and the choice stays the one that was clicked: when it is gone, that is said, and
    nothing goes into another version. A new version is made then, not when it is picked; it counts as made from the newest one shown.
  - **A version that gets an NSFW file** (`GalleryItem.Verdict`: a mark or a rating; "not checked" is not) **is marked NSFW before the first file
    arrives.** When it cannot be marked, nothing is added. **At the end the files that arrived are judged again** (`SettleMarkAsync`, review round 1), and once
    more at the end of a move, whether or not an original went and also when the page was left, by the item the Gallery lists at the path by then
    (`GallerySession.AsListedNow`, review rounds 2 and 3): one may have been marked, or
    its rating become known, only after "Add", and the version is marked then. A mark made here is taken back only when none
    of them is NSFW, neither at "Add" nor by now, also when the page was left (it waits for an import that runs); one that was there before never is,
    which is why the folders are read again first. A new dataset gets its mark in
    `NewDatasetDialog` (`MustBeNsfw`: the tick is set and fixed), and keeps it.
  - **A switch to SFW mode that hides one of the files, or the version, takes the dialog away at once.** An import that runs stops before its next
    file; what has arrived is counted, and neither named nor offered ("Open dataset").
  - **"Move" is a copy, then `GallerySession.TakeOriginalsAwayAsync` for exactly the files in `ImportResult.Arrived`:** `DeleteAsync` with all its
    rules, so the star and the mark go with the original, and one that is hidden by then stays. Never a delete of its own.
    - **An original is deleted only when it is another file than the version's own, and still the file that was handed over** (review round 1). A
      gallery folder may lead to the version through a link: paths are no answer, `FileIdentity` is. A file that is in the version already is not handed
      over, and right before the originals go they are compared with every file of the version's folder once more. One whose size or time is not that
      of "Add" stays, and the note says so. **"Cannot tell" is always a reason to keep it** (review round 2): the version's folder cannot be listed, or the
      original cannot be identified or asked for its size.
    - **"N moved to the Recycle Bin" is what the bin took,** which the gallery list tells for each file (`toBin` of `DeleteAsync`), never what left the list: a look
      during the move takes out whatever was renamed or lost its folder. The same answer decides what the viewer says of a picture that left (`MovedTo`,
      `IsInRecycleBin`). Both forget what is listed at the end: another program may have written a file under the name, and the item is that one's then.
  - What went wrong with "Add" is shown only in the content mode it was clicked in: the sentence may hold the path of a dataset another mode hides.
  - The page's note goes when the user changes something (the mode, the toolbar, the search, the selection), **not with another list of files:** a
    look follows every move, and the note may say what went wrong. The viewer says where a moved picture went (`MovedTo`, asked by `WhyGone`),
    but no dataset that SFW mode hides.

## Image Comparer

#113 (design `docs/superpowers/specs/2026-12-27-image-comparer-design.md`, with "As built" and the old app's comparer point by point; plan
`docs/superpowers/plans/2026-12-27-image-comparer.md`). For upscales and edits beside their originals, pair by pair. It reads files and changes none.

- **`PicturePairs` (Core) is the one place that says which pictures belong together:** the same name in two places, or a result's name
  (`x_upscaled`, `x_edited_001`) beside its original. **A bare number is no pair** (`x_2`): ComfyUI numbers everything it makes. In one place only the result's name
  counts. Both names are always on screen, because a pair is a guess.
- `ComparerSession` (scoped, one per window) holds the two sources, the pairs, what is on the stage and what SFW mode leaves of that. **The page draws
  `ComparerState`, one value that is worked out under the lock and replaced as a whole**, and works nothing out itself: the header, the line under
  the sources and the strip can only agree. What is open stays while the user visits other pages; nothing but `comparerView` (Slider or Side by side)
  and `comparerBar` is saved.
  - The first choice of an empty comparer fills both sides. Another source keeps the picture on the stage when it is there too (`ComparerSet.StayAt`).
  - **Each side has its own last choice** (`_beforeChoice`, `_afterChoice`): a later one for the same side drops the answer of the older one, and so does Clear; one for the
    other side drops nothing, and Swap takes both along.
  - **Swap turns the pairs and never works them out anew** (`_isTurned`; `ComparerSet` matches as if nobody had swapped, and turns the answer). The pairs by hand (`_kept`)
    are stored unturned, the result as After.
  - **On `WindowFocus.Returned` both sources are read again.** Pictures that are all gone at once are kept: their drive is off, as far as anyone can tell.
- **SFW mode** (`ComparerJudge`): no rule of its own. A dataset's picture follows the mark of its version, any other the Gallery's rule, asked through
  `GalleryKnowledgeReader`, which both pages share. **A file below the folder of an NSFW version is NSFW, however it got here,** also after the dataset was deleted or renamed
  while its pictures were open (each judge takes over what the one before knew). **A pair is judged as one:** the
  worse of the two decides for both. Hidden ones are counted and never named, a source too ("Hidden by SFW mode"); unchecked ones are blurred until "Show".
  While the library cannot be asked, nothing that needs its answer is shown. The stage is keyed by the mode and by what it hides, so a hidden pair
  does not stay until the next one has loaded. What the user was at stays remembered while it is hidden (`At()`), through a reread and a swap;
  what he sees instead stays on the stage too (`_lastPair`), whatever a reread puts between the two.
- **`CompareStage` knows two pictures and nothing of where they come from,** for the pages that will need it later. A pair is a layer: the next one is drawn unseen
  and takes its place, names included, once both pictures are loaded. **Where the pictures lie is written by `shell.js` alone** (`compareStage`), without a round trip per mouse
  move; C# writes no style and no number there. Both are drawn in the size of the larger one, so an upscale lies exactly over its original.
  - **Zoom, place and slider stay for the next pair**, and when the page is left; "Reset" and Clear take them back. **They belong to the name in
    `KeepAs`, not to a stage,** because SFW mode puts another stage there: whoever empties it calls `CompareStage.ForgetAsync`.
  - **The keys (← → Home End + − 0 X Space) are heard by `shell.js` wherever the focus has no use for them:** nothing focused, the comparer's own controls, and the shell's
    menu, its fold button and the mode switch, which keep the focus after a click. Never a text box. Space stays a button's own when it was reached with Tab.
- **The strip** (`ComparerRow`) draws only the tiles near the view: 2,000 pairs cost what 40 do. It is no `SelectableGrid`, because it has a current pair and no selection. Its
  tiles have one width, which stands in app.css (`.cmp-tile`) **and** in `ComparerStrip` (`PairPitch`, `PicturePitch`): change both.
  - **What it does is one switch, `CompareBar`: "Show bar", "Auto-hide", "Hide bar"** (one control, so that no two can say two things). A hidden one comes back only by the
    switch, or by a click on "Pairs" or "All pictures", which say what is in it. A sentence that sends the user to the pictures asks `Bar` and names the way there
    (`ComparerWords`). A search is said also while the bar is away, because it narrows what the arrows go through.
  - **Auto-hide** (`ComparerTray`, `compareTray` in `shell.js`): the bar slides up over the stage and takes the tools with it, so **the pictures never change their size for it**.
    It opens at its edge and at the window's footer below it, where a thrown mouse ends, not at the tools, which are used all the time. The script alone writes `data-open` and
    `--cmp-rise`, and hears no mouse while a button is held: a slider that is dragged to the edge opens nothing. Tab opens it too, and the focus closes it only while
    the mouse is not at it: the stage takes the focus from every button that is clicked.
- **Sent here:** "Send To… → Comparer" in the bars of the Gallery and of a dataset's Images step, and in the viewer of both (`Destinations.ToComparer`). One picture is enough:
  its partner is looked for in the version its own was made from, then in its own folder. Videos are left out and counted, and so are files that
  are gone or cannot be read; their names go to the Console.

## The engine

#117 (design `docs/superpowers/specs/2026-12-27-engine-captions-design.md`, plan `docs/superpowers/plans/2026-12-27-engine-captions.md`). Studio
installs, starts, stops and removes a ComfyUI of its own; its first job is captions for datasets. A ComfyUI the user has is never touched.

- **Two doors, and no other:** `IEngine` (set up, start, stop, remove) and, for each job, a door of its own (`ICaptionWriter`). A page never talks to
  ComfyUI, starts a program or looks into the engine's folder. Neither throws for what goes wrong: it is a sentence in the state, and the log has the reason.
- **State, not events:** pages show `IEngine.Current` and `ICaptionWriter.Current` (records, never changed, always replaced) and hear `Changed` from any thread,
  several times a second during a download. They redraw through `RedrawLimit` and `InvokeAsync`. What asks the disk or the driver runs in `Task.Run`.
- **What belongs into the engine stands in the catalog**, in its own entry (`EngineEntry`), not in the code. Studio brings a catalog along
  (`Assets/Catalog`, embedded): `Scripts/Update-CatalogSeed.ps1` replaces it, `Test-CatalogSeed.ps1` stops a release whose catalog lacks the entry.
  **Since #126 it is the Preview catalog** (`-Preview`), because no Stable one has the entry yet; that check refuses a release until the Stable one is embedded.
  `DIFFUSIONNEXUS_CATALOG_PATH` names a checkout for a try; `tests/DiffusionNexus.Studio.Engine.Tests/TestData/Catalog` is a complete small one.
  The entry's `workloadTarget` is `Studio` (Installer SDK 2.9.0 and newer, #121): an older SDK skips an entry whose target it does not know.
  - **The node pack and the llama.cpp wheel belong together.** The SDK always takes a pack's newest state, and the pack's `requirements.txt` names the
    llama.cpp it needs: with an older wheel pip refuses the whole list and the pack does not load (2026-12-28: V4.0 of the pack asks for 0.4.10, the entry
    had 0.4.2). Compare the two whenever the entry changes or step 5 fails.
- **The installation is the Installer SDK's** (`IEngineSdk`), in seven steps the user sees (`EngineInstaller.StepNames`). The caption model is fetched by Studio's
  own queue, like every other file; its key names the engine's folder, because the queue has one job for a key and that one keeps its folder, and a removal
  pauses the jobs before it renames the folder and takes them out of the list after it (`ICaptionModel.PauseAsync`, `ForgetAsync`): out of the list means that what has arrived is deleted. The step under way is written into `studio-engine.json` in the engine's folder **before** it begins: whatever
  ends Studio, the next start knows where it was. An engine counts as installed only after it has written a test caption.
- **Who may delete:** `EngineRemoval` alone, and only a folder with Studio's note in it, never a drive. It renames first: Windows refuses that
  while a file of it is open or a program works in one of its folders, and then nothing is deleted. A program that only runs from it (its python.exe, from a folder elsewhere) keeps its own files, and the page says so. Links are never followed: a link in the folder, or a part of the engine that is one, is removed itself. This is the one place that deletes for good without the recycle bin: gigabytes of packages, after a dialog that names them.
  - Who holds a file or works in a folder is asked with the right to **delete**, never to read (`EngineFolder.IsHeld`): before a read the virus scanner looks at
    every one of 65,000 files, and that took minutes. What a download has loaded is what its part takes on the disk (`EngineFolder.Bytes`), not its length.
- **The vision model can be another one** (#144, plan `docs/superpowers/plans/2026-12-31-engine-vision-model.md`): two GGUF files of the user's, or the one Studio brings along.
  - **What the engine's model is stands in the note, and the note is written last** (`ModelChanger`): only when the new one has written a test caption. A failure, a stop, an engine
    that is turned off or the end of Studio leaves the old one. Studio never copies, moves or deletes the user's files; the removal counts them as his, wherever they lie.
  - `ModelFiles.Handler` says how the node pack talks to a model. **The file's own header decides it** (`GgufFile`, `ModelKind.Of`: `general.architecture`), never its name; an unknown one takes
    the pack's general way. `GgufFile` reads 1 MB at most and trusts no length in it. A kind the pack learns is a row in `ModelKind`.
  - **Thinking is off, and what a model thinks all the same never gets into a caption** (`CaptionJob.Judge`: the text after the last end of thoughts; `Thoughts` has the marks of each family). Qwen3-VL's job has no such switch and stays as it was.
    Thoughts that the longest answer cut off look like a caption, and the node pack does not say why a text ended. Where the answer shows their **beginning**, that alone tells. Where it shows only their end (`HidesThoughts`: the beginning
    stood in the question, so it does for every picture), the model is noted (`Thinks`), and an answer of it without that end is no caption, from the first picture on that shows it. A test caption of more than 200 words is a thought too.
  - `EngineState.ModelChange` tells how it goes, and how it ended until the user has read that; the `Stage` stays `Ready`. **While one goes nothing else has the engine:** no captions, no removal, no second
    change; and it does not begin while the engine has work. Whoever adds something that uses the engine asks `IsChangingModel`.
  - Whether a model **sees** cannot be told by a program: one that does not writes a text as well. So the page shows the test caption beside what the test picture shows.
  - "Fetch it" is for Studio's own model alone. A user's that is gone leads to "Change…".
  - The old model is deleted only on a click, and only files Studio has fetched into the engine's model folder that are not the engine's by any path (`FileIdentity`). **What proves that Studio has fetched
    a file is `EngineNote.Fetched` alone, with its size and time; a name never does,** nor that the engine writes with it: "Nothing to download" means that the user had put it there. By name go only the
    queue's own parts (`.part`, `.part.json`). A download is noted before it begins, because the queue goes on after Studio was closed; **such an entry counts only for a file the queue says it has fetched** (`FetchedFiles.SettleAsync`),
    never for one of the same size: after a failed download the user may bring the very same file by hand. An empty list and none at all are two things: only a note of an older Studio has none, and then its own model counts as fetched. While the user's model cannot be reached, nothing is offered: it may be one of these files.
  - A model larger than the card is told apart from a card that others fill (`CardIsFull.TooSmallCardBytes`): "Close what you do not need" cannot help then.
- **Processes:** every program Studio starts for it is in `ChildProcesses` (a job object): it ends with Studio, also after a crash. `Add` also takes
  what the program has started before it could be added: Windows does that only for later ones, and an environment's python.exe starts the real one at once. Exceptions are the setup
  programs of Git and of Microsoft's runtime, which must not be killed halfway. The engine starts when something needs it (`IEngineProcess.NeedAsync`), listens on
  127.0.0.1 on a free port that is never 8188, and is stopped after 10 minutes without work. One the user stopped is not started again by a run, nor by
  anything that only cleans up (`IEngineProcess.Running` instead of `NeedAsync`). Waiting counts by steps with an upper limit each: a PC that slept has not waited.
  - That it has ended and that its last line is there are two things (`IRunningProgram.Exited`, `AllSaid`, #178): the first is acted on at once, or captions ask an engine that is gone; the log waits for the second, because the reason is in those lines.
- **Resolving a service starts nothing.** `StartAsync` in `Program.cs` only looks whether there is an engine.
- **Captions:** one run in the whole app, one picture one job.
  - **What the user typed wins, always:** a text is saved with `DatasetEditor.SaveCaptionIfStillAsync`, which writes only when the file still holds what it
    held when the run began. `SaveCaptionAsync` is for the person at the keyboard and never for a program.
  - `CaptionBox` tells where the cursor is (`ICaptionedItem.StartTyping`), in the viewer too; a new box for a caption has to do that as well.
  - The node pack reports its errors as a **text**: `CaptionJob.Judge` decides what is a caption. Nothing else may save an answer of the engine.
  - `VersionView` takes a run over by comparing it with the state it saw last, and never writes the texts of a run it meets when it is opened: the files are right.
  - After a run, and when the dialog closes after a try, the model is taken out of the card's memory (`DoneTrying`).
- **The caption dialog** opens as it was left (`StudioSettings.CaptionDialog`), in every dataset. The trigger word is not kept.
- **How the captions are to be** (#161, plan `docs/superpowers/plans/2026-12-31-caption-choices.md`): `CaptionAsk` (Core) makes the instruction from what it is (character, style, concept, anything), sentences or tags,
  and the ticks for what a character's captions name. `CaptionAskFields` asks it in the drop dialog and in "Write captions…".
  - **Only the finished text is saved;** `CaptionAsk.Of` reads the choices back out of it, by making it again. So a change of a word in it makes the texts of older settings somebody's "own instruction": nothing is lost, but the ticks are.
  - A dataset's category answers "What is it?" until the user has, and one that is taken back takes its answer along. An own instruction from last time stays until a choice or a category takes its place;
    its text and its limit are kept beside the setting all the same (`CaptionDialogSetting.Own`, `OwnMostWords`). A text in the box takes their place only when it is left or kept, never per key, and never a blank one.
  - **Two texts are kept** (#163): the user's own (`CaptionDialogSetting.Own`), and beside it the last one that came of changing anything else, one of Studio's texts or a preset (`Other`, "Made from these choices, changed"). It may be
    a slip, and then his own must still be there; it may be meant, and must not be lost either. So a changed text never takes the place of his own, until a run of captions is written with it, from "Write captions…" or with the drop dialog: then the two change places (`WrittenWith`).
    When his own gets a name of its own, the other one is his own (`HaveAnOwn`). Ticks alone, or a preset's text with another number, are kept in the place of his own only until he writes one (`IsWritten`).
    - Which of the two the text in the box is does not follow from the text while it is being changed: the dialog remembers it (`_kept`), and what was put into the box (`_from`). Whoever adds a way to fill the box sets both.
    - Known limit: only the last changed text is kept. Changing one of Studio's texts twice, without writing captions in between, costs the first change; and a slip that captions were written with is his own like any other text, so the next change after it costs the one before.
  - **`WordLimit` knows whether the user typed the number.** Studio's own number (200 for sentences, 50 for tags) goes with the instruction it came with, a typed one stays, an emptied box too.
  - **The user's own presets** (#173, `CaptionPresets` in Core): a name, the instruction, the word limit and the words to leave out, never the trigger word. They have a key of their own in the settings (`captionPresets`) and change only through
    `EditCaptionPresetsAsync`, on the list as the file holds it then. An entry nobody can read is left out and written back as it is.
    - `CaptionDialogSetting.Preset` names the preset a setting came from, and "changed" is found by comparing with it, never stored. What is changed and not saved is the own text or the one beside it (`After`, with `OwnPreset` and `OwnLeaveOut`, or `Other`).
      So whoever makes a new `CaptionDialogSetting` beside an older one uses `After`, or a text of the user's is lost.
    - The limit and the words to leave out belong to the preset, and to the own text: who leaves it gets back the general ones, also at another opening (`PlainMostWords`, `PlainIsTyped`, `PlainLeaveOut`; null: what is in the setting is general).
      `CaptionPresets.PlainOf` is the one place that says what they are, and the drop dialog's own choices start from it too (review round 2). At an opening only a deleted preset's are replaced by them: a number typed beside a style stays.
    - **What the dialog was left at goes along with its preset in the same write** (`CaptionPresets.Follow`, review round 1): without it a saved preset came back with its old text, as "changed", and "Recaption" wrote with that.
    - **Nothing but a text somebody has written takes the place of the kept own text** (`TakesOwnPlace`): not a deleted preset's (its name stays in `Preset`, which finds nothing any more), and not a preset's with another number, nor a text the
      choices made in place of one he wrote (review round 2: a tick in a preset deleted it).
    - No name is there twice, whatever the case or what one cannot see of it, nor one that the lists use themselves, "…, changed" too (`WhyNotName`).
      A new preset with the name of a deleted one has nothing to do with that one (`Forget`, in the same write). Its text stays "of a deleted one" all the same
      (`Preset` is empty then, never null), and only another **text** makes one the user's own, never another number alone (review round 3: both cost him the kept text).
    - The buttons, the box for a name and the question before a deletion share one line of the dialog, and the line for what came of it is always there, so nothing moves. Esc there ends the question alone.
  - What the engine is told to call a character (`CaptionAsk.PlainWords`: "woman", "man", …) is never proposed as a trigger word, in the captions and in the check.
  - **A `select` that code moves is set by its `value`,** never by `selected` on an option: a browser takes no notice of that once the user has picked one, and bunit does not see it.
  - **75 is no word limit of SDXL:** tokens, and one chunk of its text encoders. Of the programs AI-Toolkit cuts there. Whoever names a length says which program and which unit.
- **SFW mode:** outside its own page a run has no name: "another dataset", in the footer only numbers. File names and texts are in the detail of the log's lines.
- **Tests** use `FakeEngine` and `FakeCaptionWriter`; no test installs, starts or downloads anything. A real installation is a hand test and needs the owner's word.

## Installer Manager: the installations

#166 (design `docs/superpowers/specs/2026-12-31-installations-design.md`, plan `docs/superpowers/plans/2026-12-31-installations.md`). The AI programs the user has (AI-Toolkit, ComfyUI, Forge, …): a list in the settings
(`installations`), and Studio starts, opens, stops and updates them. What it installs itself has its own section below; it deletes none that is in the list. Studio's own engine is not in it.

- **`IInstallations` is the one door** (a singleton in `Services/Installs/`). It never remembers that a program runs: Windows is asked at each look, every second while one starts, every 5 s while one runs, else only when
  a page is opened or the window comes back.
- **The programs run on when Studio is closed** (the owner's choice, 2026-12-31). `WindowsStartedPrograms` puts each into a **named job object** (`Local\DiffusionNexus.Studio.Program.{id}`) and lets the program inherit a handle to it: the job
  lives as long as the program does, so the next Studio finds it by its name, with everything it has started. So never `ChildProcesses` for them, whose job ends with Studio, and never a limit on that job.
- **Studio stops only what it has started.** Another AI-Toolkit is known by its page (127.0.0.1:8675), any other program by one that runs from its folder; both are "Running", without a Stop. A stop that may end a training is asked first.
  - **A stop never ends the user's browser** (review round 1). ComfyUI, Forge and others open their page themselves, and when no browser was open all of it is then theirs and in the job. Every process in the folder of a browser that
    Windows knows (`BrowserFolders`), and what came of it, is left alone and does not count as the program. So never `TerminateJobObject` without asking `OwnIn` first.
  - **An AI-Toolkit "is there" when somebody listens at its port** (`ILocalPages.IsTaken`), not when it answers: one that trains may be too busy, and a second one would work on the same jobs.
  - Whether a stop asks is `TrainsAsync(id)`: only one that this very Studio has started and whose page was never there trains nothing for certain.
  - A busy AI-Toolkit takes up to 10 s for that answer: the row says that it is asked, and a question comes only when it still runs by then.
  - A program whose page is at another address than this PC's own counts as running, without "Open": Studio asks and opens no other address.
  - Known limit: Python's `subprocess` does not hand the job's handle on. When everything that has it is gone, a program that was left behind is not found any more.
- **One AI-Toolkit at a time:** all use the same address. "For training" is the marked one, else the first; the training window starts that one (`ToolkitStarter`) and goes on by itself when its page answers, with the boxes as they were.
- **The page shows the old app's cards** (#168, the owner's wish: "I want the old layout"), in its words: "Launch", "Console", "Open Web UI". Every part of a card has a fixed height (app.css), so a card never
  changes its size with its state: what is added to one has to fit into a part. What a kind looks like is `InstallationsPage.LogoOf`; one without a picture of its own gets `other.svg`.
  - A look at the folders (is it there, `GitVersion`: git's own files, no program is started) runs beside everything else, once per folder at a time and once more when it was asked for meanwhile: a drive that does not answer holds up no start and no stop.
  - `RestartAsync` waits up to 5 s for AI-Toolkit's address to be free. Until then it looks as if another one were running.
- `InstallationFolder` (Core) says what a folder is and what starts it. **A script that ends other programs, updates or installs is never offered** (`IsNoStart`: "F-This-Noise.bat" ends every Node program of the PC). An AI-Toolkit is started without a script (`LaunchPlan`).
  - Proposed is `FolderLook.Best` alone: a usual name, or the only script there is. Else the user chooses; a script nobody knows may do anything. One taken over from the old app comes without a script then, and cannot be started until the user has said it.
- **The entries' ids are file and job names,** so one that is no GUID (or twice) is left out when the settings are read.
- **A program's page is asked only when somebody listens at its port** (`LocalPages`): Windows tries a closed port for two seconds. A page shows what is known and looks meanwhile; it waits only when nothing is known yet.
- `OpenLocalPageAsync` opens a page of this PC alone (`DesktopShellRules.IsLocalPage`): the address is read out of what a program wrote.
- **What a program writes** is `logs\programs\{id}.txt`, anew at each start, and never in Studio's log. It is shown without the keys Studio knows (`LogSecrets`), and in SFW mode only after "Show it": it may name anything. The file itself has everything.
- **Nobody is left in the dark while one starts** (#170, the owner: "I can't see anything"). Every start by a click opens the console with that program (`ConsolePanelState.OpenProgram`; only ever from a click, so one the user has closed stays closed), and the
  card and the training window say how long it has been starting and its last line (`StartProgress`, `ProgramWords`). From 60 s without anything new they say that too. One that ended before its page was there is "Failed".
  - **In SFW mode the last line is never shown, in no place:** only how much it has written. Whoever shows something of a program's output goes through `ProgramWords.Progress` or `ProgramView`.
  - The console reads the last 300,000 bytes once a second while it is open. Its lines keep their numbers (`ProgramView.Gone`), so what is marked in them stays when older ones go.
  - Stop and Restart with the question about a training go through `ProgramEnding` alone (one per window), for the cards and the tiles; its dialog is the layout's (`ProgramEnd`), because the console may be closed while AI-Toolkit takes its time to answer.
  - A start takes the last run's file away first: should it come to nothing, its lines would look like the reason.
  - "Failed" is said only of what this Studio has started: an AI-Toolkit of an earlier one may have been too busy to answer for hours. An own script (kind "Other") has no page Studio knows; it has failed when it ends within 10 s.
  - What changes every second is not read out, so the card and the console keep a `role="status"` for the lasting sentence alone, which is there before it says something.
  - Whoever asks `ProgramEnding` says who it is (`asker`): only that one gives the keyboard focus a place afterwards, whatever the answer was.
  - The end of what is still being written may be the first half of a key: `LogSecrets.RedactUnfinished`, never `Redact`, for a text that grows.
- **Updates** (#169) of an AI-Toolkit and a ComfyUI, and of nothing else (`InstallationUpdater.Knows`). `Core/Installations/Updating/` is a port of the old app's two update services with what they had learnt on real AI-Toolkits; it
  works through `IUpdateTools` alone, so it starts nothing itself. Its rules about half deleted packages and the order of its steps come from faults that happened: read the comments before changing one.
  - **Nothing is updated without a click, and never while anything runs from the folder** (`Installations.WhyNoUpdate`, asked of Windows right before the first step). An AI-Toolkit at the address that Studio has not started may be this one, and may be training.
    While one is updated neither it nor another entry of the same place can be started; the state is `ProgramState.Updating`.
  - The look (`LookForUpdatesAsync`) is begun when the page is opened, at most every ten minutes, and ends after two ("Check for updates" gets half an hour). Two entries of one place are looked at one after the other, and never while it is updated. It fetches and changes no file of the program. That nobody answers is no warning and nothing on the card; only "Check for updates" says it.
  - **New code is all there or not at all** (`GitFolder.MoveAsync`, review rounds 1 and 2). When git cannot write a file (one that is held), `merge` leaves the files it has written and stays; **`checkout` leaves the old file, goes on and says that all is well.** Every later
    update would take either for the user's own changes. So Studio asks before whether a file is held, notes which files are going to change (`MoveMark`, in git's own folder), and **looks at them after every move, also a good one** (`SettleAsync`): they become those of the commit git stands at, whichever that is.
    When Studio or the PC was ended in that moment, the next update does so first. Whether the code is new is decided by where git stands, never by its exit code (a hook may fail), and it is **one** move: never to the old local branch first.
    - **Which files are right is compared with a list of its own** (`DifferentAsync`, `GIT_INDEX_FILE`): git's index is half new itself after an end in the middle. It is set right afterwards, or a file that is not there counts as deleted by the user.
    - A file the user has changed is never in the record. In a later mend only what is git's for certain is touched: the old or the new content, or the beginning of one (git opens a file and is ended before it is written).
    - **Git does not list a file as changed that it was told not to look at** (`update-index --assume-unchanged`, `--skip-worktree`: a usual way to keep a change of one's own), and refuses to replace it all the same. `PlanAsync` compares
      those itself before anything is touched, and names them like every other change of his (review round 3: one was overwritten).
    - Nothing of his goes: `--no-overwrite-ignore` (also what git ignores), `--no-autostash`, commits on no branch (`CheckItsHistoryAsync`), and a merge or rebase he is in the middle of stops it.
  - **A git that was ended leaves its locks, and every later fetch would fail.** What Studio ends, it tidies up after: the locks since that fetch began, once it is really gone (`UpdateTools.AskAsync` waits for that). Older ones than a minute go before an update, and when a fetch fails.
    `index.lock` goes only beside a record of Studio's own: an editor that waits for the words of a commit holds one for minutes.
  - Before the code is touched, the Python and its pip or uv have to be there: new code whose packages cannot follow may not start any more.
  - **The mark for the packages goes only when the code is back where it was** (`GitFolder.IsMoving`): a move that ended half new is brought to its end by the next update, and without the mark nobody would know that the packages are still missing.
  - "Close what uses its folder" is said only when git could not write a file. Any other refusal that is not known says that the console has git's words.
  - `UpdateState` reads from the files alone that an update is not finished: the card and the training window say it without a network, too.
  - What pip and uv call gets git's place and asks nobody for a password. `UpdateTools.Tell` never throws: it is called between steps that have to be finished or taken back.
  - Known limit: two Studios on one settings folder do not see each other's look.
  - **Until the packages are in, a mark in the folder says so** (the old app's own file name, because both may work on one folder), so an update that ended anywhere is offered again.
  - git and pip run in the job `{id}.update` (`IStartedPrograms.RunAsync`) and go on to their end when Studio is closed; the next Studio sees that. "Stop" ends what fetches or installs, never the moment in which new code is put in place.
  - Programs are looked for in PATH by Studio itself (`UpdateTools.Find`): Windows would take a git.exe out of the user's folder first. What comes from outside Studio (an argument with blanks) goes through `ToolCommand`.
  - ComfyUI goes where its Manager would. When that is back to an older release, the button says so, and `UpdateFinding.Question` is asked; the update refuses when the question would be another one by now.
  - Fixed words are the steps (`IUpdateTools.Step`), for the card in every mode and for the log; everything else goes to the program's own file (`Tell`).
- The old app's installations are offered once (`OldInstallations`, by the rule of `OldAppFolder`); its database is only read. "No, thanks" is for good.
- "Open the whole file" and the training window's "Show what it writes" open the file in Windows' editor, whole and in both modes: outside Studio, as "Open folder" does. The console lies behind the training window, so that window says itself how the start goes.
- Taking one off the list deletes nothing but Studio's file of what it wrote.
- Tests use `FakeStartedPrograms` and `FakeLocalPages`; `WindowsStartedProgramsTests` starts `cmd.exe` with harmless scripts. **No test and no check starts a real AI program.**

## Installer Manager: installing a program

#190 (design `docs/superpowers/specs/2027-01-02-install-from-studio-design.md`, plan `docs/superpowers/plans/2027-01-02-install-a-program.md`). "+ New Installation" installs AI-Toolkit, ComfyUI, Forge,
Automatic1111, Fooocus and ACE-Step: `/installer-manager/new` (which one), `/installer-manager/new/{id}` (what it needs, its folder, "Install"), then its card.

- **Two doors in the Engine project, and no other:** `IProgramCatalog` (what can be installed, and what it means on this PC; it changes nothing) and `IProgramInstaller` (one run, and what one has left). Both reach the SDK through
  `IProgramSdk` alone. Pages talk to `IInstallations`, which owns the cards.
- **One installation at a time in the whole app, the engine's included** (`InstallTurn`): they share pip's cache and Windows' setup programs. The others wait in their order and say for whom.
- **Each has a folder of its own, new or empty, and everything of it is in there;** the program itself goes to `{folder}\{repository}`. The folder never has the repository's own name: the SDK takes it for the program and installs one folder higher.
  A folder that holds something gets a new one inside it. One that waits has no folder yet, so whoever proposes one passes all rows' folders (`beside`).
  - Never into another program's folder, however deep, nor into the engine's: who deletes that one would delete this one too. Every folder on the way up is asked (`InstallationFolder.IsProgram`), so that question never looks into a folder's own folders.
  - Nor into a folder that is a link: its removal would take the link alone and say that all is gone.
- **One that is not finished is a row of the list (`InstallationRow.Installing` is set) and not in the settings.** It has a note of its own (`PendingInstalls`, `installing\{id}.json`), written before anything else happens. So whoever takes rows for programs asks
  `IsInstalled`, and whoever ends one asks `CanStop`: a button that ended another Studio's installation would do nothing.
  - The note is held by the Studio that works on it (a file lock); another one shows the card and leaves it alone.
  - Finished is noted first, then the settings get it. From then on nothing of Studio deletes it, whatever becomes of the list.
- **Studio deletes only a folder this installation has made, known by its Windows identity, and never one that was finished.** It is renamed first. "Try again" deletes what is there without a question, unless something in it may be the user's or it looks
  complete (`ProgramLeftover`). "Remove what is there…" always asks, and names the same. "Take it off the list, keep the files…" (⋮) deletes nothing: the user may have got it to work.
  - **A file's dates alone say nothing** (review round 1): one that is moved on the same drive keeps both. So a folder that changed since the end counts as well, and a model, a picture, a song or a ComfyUI workflow where users put theirs always does.
  - **"Not there" is not "gone"** (`ProgramLeftover.Unknown`): while its drive is away, another drive has its letter (`FileIdentity.Volume`), a link is at its place or Windows does not answer, nothing is forgotten, and no new try
    takes the place of the note, which alone knows whose folder it is. Nor while a folder it was renamed to may be beside its place (exFAT gives a renamed folder another number).
  - **The answer is for what was shown** (review round 2): `TryAgainAsync` and `RemoveLeftoverAsync` get the `ProgramLeftover` the user said yes to, look once more, and ask again when there is more by now. Right before the deletion the list is read from the settings: a folder
    another Studio has put there stays.
  - **A note without an end has the time of its last sign of life** (the file's own time; `At` once it was read). Whoever writes such a note keeps `At`, or everything the user has put in since counts as Studio's.
  - "It looks complete" is asked only when its last step was noted (`IsLastStep`): what starts it is there after the first one, mostly.
  - A removal that was cut off is gone on with once for each start of Studio, not at every look. Not when something has come into the folder since (review round 3): then nothing is deleted, and the card says why.
  - An end that is later than now (the clock was put right) says nothing: then everything counts as the user's, and is asked about.
  - **SFW mode names none of the files** that may be the user's, only their number: they may be his pictures.
  - An error while it looks or deletes is a sentence on the card, never an exception for the page.
- **A card keeps its place** (`PendingInstall.Begun`), also when it is finished, as long as Studio runs: one that moves takes its buttons from under the mouse.
- **Whatever changes by itself takes no click for 400 ms:** a card or a console tile whose program has come to its end or that has gone (the next ones take its place), "Update Available" where ⚙ was, a question that comes up when a look ends, the cards under a dialog that was just answered,
  and the list and the settings page when they are first shown, because "Install" lies over the cards and a tile over "Install".
- What went wrong with a removal is in the program's own file too (`Print`): the card's "Console" leads there, not to Studio's log.
- **A new AI-Toolkit takes the training only from the one that had it when it was begun** (`InsteadOf`): an hour later the user may have chosen another one.
- **Closing Studio ends it** (its programs are in `ChildProcesses`; Windows' setup programs are never killed halfway). Nothing begins again by itself. Studio asks before it closes ("Closing while something is installed").
- After "done" of the SDK Studio looks itself whether there is a program of that kind it can start. What is missing and not needed is named on the card.
- npm is started by `NpmInstallStep` instead of the SDK's own step: that one would go on after "Stop".
- What it prints goes to the program's own file, never into the log; each try is a run of the history.
- Sizes are measured or estimated (`ProgramKind`), so the page says "about". A new program is a row in `ProgramKind`.
- Tests use `FakeInstaller`, `FakeProgramCatalog` and `FakeProgramSdk`. **No test and no check installs anything; a click on "Install" in a scratch copy does.** The first installation of each real program is the owner's.

### Closing while something is installed

#191 (plan `docs/superpowers/plans/2027-01-02-closing-asks.md`, with what Electron.NET can and cannot do about a window that is being closed). Studio asks before its window closes, and before it restarts for an update, while a program or its own engine is being installed
or waits for its turn.

- **It must never be possible that Studio cannot be closed.** So whatever is in doubt closes it: the connection to .NET is gone, the page has crashed or does not say within 10 seconds that its question is on the screen, an error in the hook. Windows that ends and an update that
  installs are never held. Whoever changes `ClosingGuard` keeps every scene of `run-closing.js`.
- **Only the hook can hold a closing** (`ClosingGuard` in `ElectronHostHook/index.js`, and the same bytes in `index.ts`): Electron.NET's `OnClose` only reports, and its `BeforeQuit` and `WillQuit` prevent the end and then need .NET to quit, so they are never used. The caption
  button, Alt+F4 and the taskbar all come as that one event.
  - The hook is told beforehand that something is under way, so a closing without an installation asks nobody and waits for nothing.
  - The 10 seconds do not start anew with another press, and every press has to be answered anew.
  - Messages carry no press. So the user's click on "Close Studio" is a message of its own (`IWindowDoor.Close`) that closes also when an older answer has let go of the closing already.
- **`StudioClosing` is the one that decides** (a singleton; `Program.cs` gives it the window). What counts is its `UnderWay`: **another kind of installation that ends with Studio goes in there.** One that is being stopped, or that another Studio does, does not count.
  - Known limit: while "Try again" still deletes what the last try left, nothing is being installed yet, so nothing is asked; closing then only loses that click.
- **The page says "shown" only after a round trip through the browser** (`dnShell.answers`): a page whose connection is gone renders into nothing. And only when it can be seen: a video in full screen lies above every dialog, so that is left first.
- **Nobody calls `AutoUpdater.QuitAndInstall` but through `StudioClosing.Restart`:** it starts the setup program first and ends Studio then, so nothing can be asked after it.
- The question follows what happens: what has ended stays in its row ("is over"), and Studio never closes by itself then. Its text is true of the engine's step (`ClosingWords`): its model goes on by itself at the next start, everything before that begins anew.

## Installer Manager: the install history

#25 (design: the installer repo's `docs/superpowers/specs/2026-12-11-install-history-design.md`, sections 5, 6 and 8). The History tab shows what the Easy Workload
Installer ran on this PC, and every try to install Studio's own engine (#131). It lies at `/installer-manager/history`, beside the Installations.

- **One history for both apps**, in `%LocalAppData%\ITL-Shared\install-history`, read and written by the Installer SDK alone (`IInstallHistory`). Studio never
  opens a file in that folder itself, except to hand a run's log to Windows. With `DIFFUSIONNEXUS_STUDIO_DATA` set, the history is `install-history` in that folder.
- **What a row says and what a pill counts is the SDK's** (`InstallRunText`, `InstallHistoryView`): never word or count a run here, or the two apps differ.
- **Each try to install the engine is a run of its own** (#131, owner's decision; `EngineHistory` in the Engine project), also one that goes on by itself after a
  restart. The installer shows these rows too. Its log holds Studio's steps with their details and every line of the SDK, without keys (`LogSecrets`): whatever
  `EngineInstaller` tells of an installation goes to `Run.Out`, never to `_log`, or it is missing there.
  - A try that ends with Studio gets **no end**: the history then says "Did not finish". An end written there would say that the user stopped it.
  - "The Console says why" becomes "The log says why" there. Fetching only a lost model again is a "Model download".
  - Studio's own downloads (the Downloads panel) are not in the history: the page's lead sentence therefore does not say "every".
- The pages read again on `WindowFocus.Returned` and when a run of Studio's own begins or ends (`OwnInstallRuns`, raised by `ToldInstallHistory` around the SDK's
  history); a run's own page does so only while the run is under way.
- **A history that cannot be read looks like an empty one** (the design's choice); the Console has the SDK's warning with the reason (`SdkLog`, "The log"). The same
  goes for a single record that is skipped.
- **Whether a run's folder is there** is asked by `RunFolders`, per drive and off the page's thread; the list never waits longer than `Brief` for it. "Open folder"
  asks again before it opens: Explorer opens some other folder for one that is gone.
- **The log can be 20 MB** (`RunLogEnd`): the page shows the last 1,000 lines, "Copy log" copies as many of the last lines as the clipboard's way through Electron
  takes and says when that is not all, "Open log" shows the file. `DesktopShellRules.IsOpenableText` lets only `.txt` through: Windows runs what it is given.
- **Only one thing is opened at a time** (`ElectronDesktopShell.OpenPathAsync`): Electron.NET keeps one listener for the answer, so of two questions at once the first
  waits for ever and the second may get its answer. The Recycle Bin has the same gate for the same reason; a new call with an answer needs one too.

## Settings: folders and keys

#42 (plan `docs/superpowers/plans/2026-12-18-settings-folders-and-keys.md`, design `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`).
The Settings page shows and changes the LoRA folders, the model folders, the gallery folders (#73), the folder rule for
downloads and the two keys.
Browse Civitai's row "Downloads go to" (#63, `BrowseTarget`) edits the same settings (the LoRA download folder, the two
subfolder ticks, the model folders' `isDefault` mark) through the same store calls: one value, two places to set it.

- **The values stay in `settings.json` under the keys the import writes** (`loraFolders`, `baseModelFolders`, `galleryFolders`,
  `civitaiApiKeyProtected`, `huggingfaceApiKeyProtected`), so imported values show up unchanged; new are `loraDownloadFolder`,
  `loraSortByBaseModel`, `loraSortByCategory` (missing: on). One save per field, as for the other keys.
  - **A folder list changes only through `EditLoraFoldersAsync` / `EditBaseModelFoldersAsync` / `EditGalleryFoldersAsync`:** one
    read-change-write under the store's lock, on the list the file holds at that moment. Never write a list a page kept: an
    import may have added folders since the page opened (review round 1 of #42). The refusals of an add are checked inside
    the edit.
  - **An empty folder list is written as `[]`, never removed:** an absent key lets "Import again" bring the old app's folders
    back. Only a null path is refused (a load would drop the list); an empty path an older file holds stays, shows as
    "(empty entry)" and can be removed.
  - Rows are changed by their place in the list, and only if that place still holds the path that was clicked: a list may hold
    one folder twice.
  - Removing a folder removes a list entry, never a file.
- **Which folder downloads go to is `DownloadFolders` (Core) alone:** the chosen LoRA folder when it is listed and enabled, else
  the first enabled; the model folder marked `isDefault`, else the first enabled. **An entry with a blank path is never a
  download folder**, neither chosen nor as the fallback. A choice that no longer fits is never repaired in the file; the mark
  moves by itself. The sections mark the row by place with `ForLorasAt` / `ForModelsAt`, never with a rule of their own. The subfolder is `LoraFolderRule`, a port of the old `LoraPathBuilder`.
- Adding a folder goes through `FolderListEdit.CanAdd`: the same folder in another spelling, one inside a listed folder and one
  that holds a listed folder are refused (`FolderPaths`: case ignored, / and \ alike, whole segments).
- **One `FolderList` component draws the rows of all three lists**; the sections own the list and the saves. Without an
  `OnUseForDownloads` handler (the gallery folders) its rows have no "Use for downloads".
  - A section's reads and saves run one after the other. **A change that was asked for is saved also after the page was left**;
    only the display is then not updated.
  - The sections show what the file holds: they take the list each edit returns, and read again on `WindowFocus.Returned`
    and on a new phase of the import (`ILegacyImportService.Changed`). Accounts reads its keys again on a new phase too.
  - Whether a folder is there is asked of `IFolderReachability` and never awaited by a save: a dead network drive takes
    seconds.
- **Whoever changes the LoRA folder list raises `LoraFolderChanges`, and the model folder list `ModelFolderChanges`**
  (singletons, raised also after the page was left): the card list treats the first like `CardsChanged`, because the folders
  decide which cards there are, and an instance of a section opened again meanwhile reads the file again. A section ignores
  its own raise. Whoever changes the gallery folder list raises `GalleryFolderChanges` in the same way (#73; the Gallery's
  list looks again, #74).
- **The gallery folders** (`GalleryFoldersSection`, #73; plan `docs/superpowers/plans/2026-12-22-settings-gallery-folders.md`) are
  the LoRA folders' section without the downloads, plus "Remove the folders that no longer exist (N)…".
  - **"No longer exists" is not "not reachable":** a folder is gone only when it is not there and the root of its path is
    (`IFolderReachability.FindGoneAsync`). A folder whose drive or share is away is never counted as gone; it is "Not reachable
    right now". Known limits, which do count as gone: a folder on a drive whose letter another volume has now, and one below a
    junction or mount point whose target is away. The question names every path, and no file is deleted.
  - **Gone is decided on the error, never on `Directory.Exists`**, which says false for every error: only "file or directory
    not found" (or a file at that path) means "not there". A folder that may not be read is not gone.
  - **The clean-up removes only what its question named** (by place and path), **and of that only what is still gone when the
    answer comes.** Its step awaits that one look, because the look decides what is saved; no other step waits for a look.
  - **The clean-up's dialog stays open while it looks** ("Looking at the folders…"): a change clicked meanwhile would be
    queued with a place the clean-up then shifts, and would be lost. Cancel then removes nothing; leaving the page does not
    cancel it.
- **Keys** (`IApiKeys`, the only way to the plain key): DPAPI for the current user in the old app's exact format
  (`DpapiKeyProtector`), so a key either app saved reads in the other. One that cannot be read here is `Unreadable`, never an
  exception.
  - **A plain key never reaches HTML, a log line, a URL, an exception message or a `ToString()`.** The key box is not bound (no
    `value`), and a check sends the key as `Authorization: Bearer`.
  - A key DPAPI cannot protect (`CryptographicException`) shows "The key could not be stored: Windows could not protect it."
  - **A key holds only printable ASCII without blanks** (`ApiKeys.IsPlausible`, 0x21 to 0x7E). Anything else cannot be sent in
    a header: the check answers `NotAKey` without a request, the page offers no "Save it anyway", and `ApiKeys.SaveAsync`
    refuses it. The check never throws anything but the caller's cancel.
  - The import section's "Settings in Studio that came from DiffusionNexus" counts only what the import alone sets (dataset
    categories): the folders and keys may have been set in Studio.
  - `IApiKeyCheck` tries a key before it is saved: Civitai `/api/v1/me`, Hugging Face `whoami-v2`. Its "works" for Civitai is
    not proven with a real key, so a rejected key can still be saved ("Save it anyway"). The check never blocks storing a key.

## Downloads

#43 (plan `docs/superpowers/plans/2026-12-18-download-system.md`, design `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`).

- **One way in.** Nothing outside `DiffusionNexus.Studio.Downloads` opens a connection for a file, writes a downloaded file or
  keeps a list of downloads. Nothing outside `DiffusionNexus.Studio.Civitai` calls Civitai's API (the key check of #42 is the one
  exception). Every Civitai call goes through `ICivitaiClient` (the gateway, `AddStudioCivitai`); a page never makes one.
- **How a page asks:** `DownloadPrompt.Ask(link)` or `Ask(offer, askedBy)` opens the one dialog; or it hands requests to
  `IDownloads.AddAsync` itself. A `DownloadRequest` is plain data (`DownloadAuth` says which key it may use; there is no
  source object). A download begins at once, `downloadsAtOnce` (Settings, 1 to 4, default 2) at a time; there is no Start.
- **The queue** (`DownloadQueue`, `IDownloads`): one job per file; the same `Key` is the same job (under one lock). Its file is
  `downloads.json` beside the settings (`StudioPaths.DownloadsFile`): written whole through `AtomicFile` after every change and
  every 5 s of progress, **never with a key** (the key is read from `IApiKeys` when a transfer starts). An unreadable file or
  one of a newer format is set aside as `.unreadable` (`.2`, … never overwritten) and the panel says so. After a restart a
  running job is queued again and goes on from its part.
- **A refused save is repeated** (#102, plan `docs/superpowers/plans/2026-12-24-download-list-save-retry.md`): a program that holds
  the list longer than `AtomicFile`'s five tries (a virus scanner, a backup) no longer leaves the old list there until the next
  change. The queue saves again, `DownloadsOptions.SaveRetry` (one second) apart, until the newest refused list, or a newer one, is
  written or the queue is disposed; one retry at a time, its end decided under the file's lock (`SaveAgainAsync`). Closing
  (`Dispose`) tries once more when a save is owed. A retry is an ordinary save, so `BeforeSave`, `Saved` and the log's "said once" hold
  for it: a killed queue in the tests still writes nothing. A test that expects the old list holds the refusal for as long as it does.
  One save is not healed so: a removal's mark, whose refusal refuses the removal. A test that read the list (which may set a scanner
  on it) awaits `NobodyHoldsTheListAsync` before a save it cannot do without.
- **Names:** `DownloadNames.Safe` (no path parts, no device names), shortened by `DownloadNames.Fit` so the part's state file
  stays within 240 characters (a folder that leaves no room fails "The folder's path is too long for this file: …"), then
  `CollisionPolicy`: a file with the same SHA-256 is the download (done without a transfer), another file is never replaced
  (`{stem}_{version id}` with the id made safe too, then `_2`, `_3`, …). **A name is free only when neither it, nor
  `<name>.part`, nor `<name>.part.json` exists and no other job holds it**; the job's own stored name is continued. Each
  existing candidate's hash is read once per naming (#53: a 6 GB file read twice held every other download). Every path
  is checked with `LiesDirectlyIn` right before it goes to the transport. A job whose name changes deletes its old part. A file
  has its final name only when it is complete and its hash is right (the transport's rule).
- **Marks on a job** (round 1 of the review): `Removing` is set in the step that registers the removal; from then on nothing
  starts, resumes, pauses or counts it; the part is deleted only once the run has ended, and a part that cannot go leaves the job
  failed with nothing running. `Arrived` is saved the moment the file is complete, before the
  handler runs: such a job never transfers or picks a name again; at the next start it goes straight to the handler, or fails
  "The file was there and is gone: …". A Resume that meets a job still unwinding from a pause lets it go on when the run ends.
- **A removal is saved before it stops anything** (round 3): the `removing` mark of `StoredJob` is written (durably) before the
  run is cancelled or the part deleted. A job loaded with it is never started or shown as a download: the start finishes its
  removal (deletes the part, forgets the job), or, when the part cannot go, keeps it failed with the same sentence and the mark
  off. When the mark itself cannot be saved, nothing is removed ("It could not be removed: …"; a transfer stops as a pause would).
  **Once the mark is on the disk the removal is certain** (#102, review round 1): when the part is gone the job leaves the list for
  good, and the list without it is a save like any other. A refused one is tried again, and a Studio that ends before starts from the
  mark. The job is never put back: it would come back after a restart, with a name another job may have taken. **Once begun, a removal
  runs to its end in the background**; the caller's token only ends its own wait, and the mark never stays without a removal that runs (`_removals`). Each removal owns
  its completion (round 4): a job one removal gave up on can be removed again before the first has ended, and both callers
  get their answer. A second Remove of a job that is being removed waits for that removal's end (#53), never answers early.
- **A pause is saved when it is pressed** (round 4): the list stores a transfer whose pause was asked for as paused before it
  has stopped (`Stored`), and closing never turns a pause into "go on". Pause all the same.
- **What makes a file a job's own** (round 3): a job records what it left (`DownloadJob.FileSize`, and `FileSha256` when a hash
  was checked) when its file arrives. A done job counts as "still there" only when a file of that size is at its path; else an
  add forgets it and is a new job. A hand-over (first, at the start, or retried) also checks the recorded hash and never hands
  over another file under the job's details ("The file is no longer there: …"). At the start, a job not marked arrived whose
  file sits at its stored name with no `.part` beside it is taken as arrived when the request's SHA-256 (else its size) matches;
  with neither known, a stranger's file is assumed, as before. An add whose key is a done job with an open hand-over tries
  the hand-over again.
  - Round 4: what rules out "my finished file" is an unfinished part (`X.part`), not a state file: the SDK renames the part,
    then deletes `X.part.json`, so a lone state file beside `X` is a kill's leftover. The job's own stored name is verified as
    usual and the leftover is deleted (`DeleteLeftoverState`); in `CollisionPolicy` a lone `.part.json` does not make the job's
    OWN name taken (`ownPath`), for every other job any of the three files does.
  - Round 4: a job's file is checked with three answers (`CheckFileAsync`): its own; not its own; or not right now (its drive
    is away: "The drive is not there right now: {root}"; another program holds it: "The file is in use by another program
    right now: {path}"). A held file is read again first (#53 review: ten times `DownloadsOptions.HeldFileRetry`, 200 ms,
    apart; the caller's token ends the wait; never under the lock); a drive that is away is answered at once. "Try again"
    checks a file under the job's stored name with no part beside it by the same rule (its hash, else its size) before the
    collision rule. "Not right now" never closes a hand-over or forgets a done job, at the start, on a retry or on an add.
    The add compares the recorded hash too when the size matches (two versions of a LoRA often have one size).
    **Whichever look misses the file gives the same three answers** (#109, `NotRead`): the hash of a large file takes seconds
    to read, and a drive that dropped out after the size was read was "gone", so the done job was forgotten and the file
    fetched again. A new look at a job's file ends in `NotRead` too, never in "not its own" by itself. **Gone is only "not
    there, its drive there, still not there"** (review round 1): a drive that comes back between the two questions said "not
    there" and then "the drive is there", so the file is asked for once more after its drive; one that is there by then is read
    again like a held one. **This narrows the gap and does not close it** (review round 2): a drive that comes back and drops out
    again within the three questions is still "gone", and so may be a share whose "no such file" Windows remembers for some
    seconds (not tried on a real share). No number of looks closes it; a job forgotten so is fetched again, nothing else.
    Known gap in the collision rule, left as it is: `CollisionPolicy` takes a file whose hash cannot be read for a stranger's
    without asking for the drive, in `MatchesAsync` and for the job's own name alike. No file is lost by it (a transfer never
    writes over one); a drive that drops out for exactly that read and is back for the next look can give a second copy under
    the next name. The queue looks at the job's own name with `CheckFileAsync` first, so there it is next to unreachable.
  - #53: the start's check of a file a kill left under the job's name has the same three answers: "not right now" fails the
    job with that sentence and keeps its name ("Try again" and the next start look again); it is never taken for a stranger's
    file. The collision rule looks at the job's own stored name first and never passes it over for a new one when its file
    cannot be read (`CollisionResolution.InUse`: the job fails "The file is in use by another program right now: {path}").
    An add that finds a handed-over done job's own file again clears its "not right now" sentence.
  - Round 4: with a hash, the collision rule looks at every existing candidate name (plain, `{stem}_{suffix}`, the numbered
    ones up to the first gap) for the same content before it takes a free name: an earlier copy is reused. #53: a lone
    `.part.json` beside such a copy does not rule it out (a transfer always has its part and never writes over a file): a
    kill in the rename window whose name never reached the list (its save was refused) is reused, not fetched again.
  - Round 4: only a hash the transfer checked, or one computed from the file, is recorded (`FileSha256`); never the request's
    text unchecked.
  - Round 4: a file being checked at the start is `DownloadJob.Checking`: "Checking the file", counted neither as running nor
    as being added.
- **A drive that is not there is not "gone"** (round 3): a file not found on a drive or share that cannot be reached
  (`DriveSpace.IsReachable`: some folder on the way exists, junctions followed; the `Reachable` option in tests) keeps its
  hand-over open, "The drive is not there right now: {root}", and is tried again like every open hand-over.
- **No file-system call under the queue's lock** (round 3): what the disk says is read before the lock or after it and applied
  under it after checking the job is still as assumed. `Current` never takes the lock (it reads the published snapshot), so a
  sleeping network share never holds a window. A `Paused` job keeps the bytes it counted; the part is asked after the lock.
  **Every question to the disk, the network, the keys or the settings goes through `Disk(what)` first** (round 4); the test
  project switches on `DownloadQueue.WhenDiskUnderLock` (`DiskUnderLockGuard`, a module initializer), which throws when one
  comes while the lock is held. A new disk call in the queue gets its `Disk(…)` line (#53: also a file's hash, the handler
  call and `DownloadFailure.DriveOf`, through the queue's `DriveOf`).
- **A hand-over is not a transfer** (round 2): a job whose file arrived and whose handler works on it is `HandingOver` (on
  `DownloadJob`). It holds no slot (the limit counts transfers), cannot be paused, and a removal waits for it and deletes nothing.
  **A retried hand-over is one too** (#53: "Add it to the library", the library opening, an add of its key): `RetryAsync` sets
  `HandingOver` and the run (a `TaskCompletionSource`) under the lock before it looks at the file and clears both at its end,
  so a removal waits for it and the file is never handed over twice. A done job stays a finished row meanwhile (`Shown` does
  not show it as being handed over: the queue's line counts only what its list shows).
  **Every state change ends in `Raise()`: the event and the pump**, so no path can leave a free slot unused.
- **Same key during a removal:** the add waits for the removal to end, then the same-key rule applies (gone: a new job; the
  removal failed: that job, queued again). Never two jobs with one key: "is this key being removed?" and "add the job" are one
  step under the lock, and the wait honours the add's token.
- **Names are cut between whole characters** (`StringInfo` text elements), and a lone surrogate becomes `_`: the list stores
  the name, and half an emoji would come back as U+FFFD.
- **"Running" counts transfers** (round 3): the queue's line, the footer cell and the drive lines leave a job being handed over
  out (`DownloadText.IsActive`): it is not running and nothing of it is "left". The queue's line ends with "{n} being added to
  your library" while there are some. "Waiting" counts queued jobs only; paused ones are named ("· {n} paused", round 4).
- **Every removal of a job with bytes on the disk asks first** (round 4), a failed row's "Remove" too (the panel's question).
  The answer reads the job again (#53): one that finished meanwhile, or whose file is being added, is not removed.
- **"· checked"** on a finished row is `FileSha256` (a hash Studio compared with the file), never the request's text (#53).
- **The queue's guarantees are tested as a whole** (`DownloadQueueGuaranteeTests.cs`, rebuilt in round 4) on `DiskTransport`, a
  fake that keeps parts and state files on the disk as the SDK does (rename, then state delete), with keys of their own
  content, shared file names and one key without a hash (`Keys`):
  - random operations: 30 seeds × 150 calls of every public method and fake event; the even seeds are killed twice (the old
    queue is ended for good: its transport cut under the disk's lock) and compared before and after; some seeds refuse saves
    for a few steps; at the end every call returns, all settles, no content lies twice, and the list on the disk is the queue's;
  - `KillReplay`: a kill point after every disk change and every save, each replayed with a fresh queue (nothing removed back,
    nothing forgotten, nothing fetched twice or from zero, no second copy, it settles), for a scenario (every point) and three
    random seeds (60 points each).
  - #53: each kill point carries what the user had asked by then (`Asked`): a job paused (and not continued since) neither
    runs nor waits to run after the start; a job whose Remove was pressed with bytes in its part never comes back to be
    fetched from zero. A kill point is also taken right after each Pause. The random runs meet a drive that is away (its name
    stays taken), a file another program holds and one it replaced (asked for again before settling), and files held while
    Studio starts after a kill; a kill point with a complete file left unmarked is replayed once more with it held. A killed
    queue does nothing more (its transport is cut, its handler dead, its saves refused), and an add keeps a paused job's
    pause. Tests that read the list directly wait out a save and read patiently (`SettledListAsync`, `ReadPatiently`). Each of
    the review's four mutations (no mark save, "away" read as gone, an add that ignores the file, a pause not saved) fails them.
  **New queue behaviour must pass them**; a fault they find gets its own test as well.
- **What the row shows:** a job being handed over reads "Adding it to your library" (no bar, no Pause, no Cancel). A finished row
  whose hand-over is open has "Add it to the library" and "Remove" (asks; forgets the job, deletes nothing); a retry that finds
  the file gone closes the hand-over: "The file is no longer there: …". The panel reads the enabled LoRA folders once (and on
  `LoraFolderChanges`) and hands them to the rows; no finished row renders before they are known.
- **"New" by page** only when the downloaded file lies in the card's own LoRA folder.
- **The hand-over:** a done job whose handler answered a sentence or threw has `HandOverOpen`. It is tried again when Studio's
  library opens (same session), with "Add it to the library" on its finished row, and at the next start; "Clear list" leaves it
  ("{n} could not be cleared: their files are not in the library yet."). Once handed over, a job's payload is dropped.
- **Only a LoRA inside an enabled LoRA folder is "In your library"**; elsewhere its row says "Saved · … · not in a LoRA folder",
  and the dialog warns before: "This folder is not one of your LoRA folders, so the LoRA will not show in the LoRA Viewer."
- **Space** is asked of Windows for the folder itself (its nearest existing folder, `GetDiskFreeSpaceEx`), so a junction to
  another drive counts that drive; the drive a sentence names is the folder's real one (`DriveSpace.RealFolder`).
- `downloads.json` is written durably (flushed to the disk before it takes the name: `AtomicFile.WriteAllText(…, durable: true)`;
  the dataset files keep the default).
- **The transport** is `SdkFileTransport` on the Installer SDK's `FileDownloader.DownloadResumableAsync` (2.8.0; its contract is
  the SDK's `docs/version-history.md`, section 2.8.0), behind the seam `IFileTransport`. One `HttpClient` without an overall
  timeout. The job's stored `FinalPath` is the one spelling it ever hands over. "This file is already being downloaded" (the
  job's own earlier transfer still unwinding) is asked again for up to 5 s, never a failure. A failure without a refusal is
  diagnosed by the queue (folder gone, drive full, part kept: 5xx and 429 too, else the SDK's sentence). Removing a job deletes
  its part first (tried again for 2 s; one that cannot go keeps the job, failed, with a sentence).
- **`DownloadKind.StudioTool`** (#82) is a file of one of Studio's own tools (the Gallery's tagger): no model, in no dialog, in none of the user's
  folders, and nothing happens when it has arrived. The tool asks the queue for it and finds it by its job.
- **Kind handlers** (`IDownloadKindHandler`): what happens when a file has arrived. A sentence from it (or an exception) keeps
  the job done with that message and hands it over again at the next start. `LoraDownloadHandler` adds the LoRA to the library
  (`ILoraLibrary.AddDownloadedAsync`, payload `LoraToAdd`), waiting while the library opens. Every model kind has a
  `ModelFileHandler` that does nothing (#46): a kind without a handler ends "nothing in this build takes this kind of file".
- **Offers** (`ICivitaiOffers`): a link to what the dialog shows. States: Installed (version id or hash, via
  `GetInstalledAsync`), InQueue, Paid, EarlyAccess, NoFile, Free. While the library opens the answer is the problem
  `LibraryNotReady`, never "nothing installed".
  - **The root guards are in `RequestsAsync`** (review round 1 of #44), so no page can get around them: a page that is neither
    a LoRA (`ModelOffer.IsLora`) nor a model Studio downloads (`ModelOffer.IsModel`, #46) and, for LoRAs, a library that cannot
    say what is installed refuse with `OfferRefusedException` (the problem and its sentence,
    `CivitaiOffers.NotDownloadedYetText`: "This is a textual inversion. Studio does not download these yet."). The dialog
    judges an offer a page handed over again (`RefreshAsync`, no call to Civitai), as it judges a link.
  - **`RequestsAsync` refuses what is installed** (review round 2 of #44): it judges the asked versions with the library it has
    just read, never with the snapshot the caller's offer was made from (`CivitaiOffers.IsInstalled`: the version's id or its
    file's SHA-256). The one version asked for refuses with `OfferProblem.AlreadyInstalled` ("{name} {version} is already in
    your library."); of several, the installed ones are left out and named in `OfferRequests.AlreadyInstalled`, and the caller
    adds nothing then: it says which and lets the user confirm the new count (a count equals what is added).
  - **One library read per dialog step** (review round 2): the plural forms `RefreshAsync(offers)` and
    `RequestsAsync(picks)` read the library once for all models; the dialog of several uses them (opening, adding). Its
    waiting line says "Asking Civitai" only for a link; a handed-over offer and several say "Checking your library".
- **Where a download goes is one value, `TargetChoice`** (#71), taken by `ICivitaiOffers.RequestsAsync` /
  `TargetDirectoryAsync`, `IHuggingFaceOffers.RequestAsync` and `ModelKinds.TargetDirectory`; there is no other way to say it:
  `AsSet` (the settings' folder; a LoRA with the settings' two ticks, a model in its kind's subfolder), `Exactly(folder)` (the
  folder itself, nothing below it) and `Below(folder, byBaseModel, byCategory)` (below that folder, null for the settings'
  one: a LoRA with these two ticks, whatever the settings' are; a model in its kind's subfolder, the ticks ignored). Every
  caller but the dialog passes `AsSet`, or `Exactly` for the LoRA Viewer's banner.
- **The dialog's "Goes to"** (#71, design `docs/superpowers/specs/2026-12-22-download-dialog-folder-controls-design.md`; the
  owner on 2026-12-22: "Clickable texts? Why not use proper UI elements"): real controls, and **no text button in the block**.
  - A dropdown (`select.dest-folder`, in the dialog's own select look): the side's enabled folders with a path in the settings'
    order, each once (`FolderPaths.Same`), then the chosen folder when it is none of them (beside a version, or picked by
    hand), last "Another folder…", which opens the folder picker. A picked folder that is listed is that entry.
  - For LoRAs two ticks, "Base model folder" and "Category folder" (Browse Civitai's words). They start as the settings have
    them, both off when the page named a folder (`DownloadAsk.Folder`), and hold for whatever folder is shown. Models have
    none: a listed model folder keeps the kinds' subfolders, any other picked one is taken as it is.
  - **All of it counts for this download only: the dialog writes nothing to the settings**, which is why it does not use
    `BrowseTarget`.
  - The select's `@key` is its side, the generation and every entry, its options are keyed by their value ("Downloads go to"
    under "Browse Civitai" says why). **Every return from the picker raises the generation**, whatever was picked: the browser
    shows "Another folder…" by then, and a closed picker changes nothing in the markup, so only a new select shows the folder.
    **A select drawn anew gets the keyboard focus** (review round 1; `_focusFolder`, after the picker and after a choice
    that drops the extra entry): the old element took the focus with it, and `Dialog` hears Esc only inside itself.
  - Sentences only where the controls cannot say it: "Beside the version you have." (that folder, both ticks off), "Each kind
    has its own subfolder." (several models), the two warnings, and "No LoRA folder is set." / "No model folder is set." with
    the buttons "Open Settings" and "Choose a folder…".
- **Texts** of failures are in `DownloadFailure`, of the footer and panel in `DownloadText`. Content mode: the dialog goes
  through `ContentRules`; in SFW mode no NSFW picture anywhere in the downloads (the one exception of the downloads is
  Browse's blurred card of a pasted link, never sharp).
  - **The panel, its footer cell and its questions mask, never hide** (#65, the shell's exception for the panel): in SFW mode an NSFW
    job (`NsfwMask.Applies(Request.IsNsfw, mode)`) is listed like any other, as `div.job.masked`: the title is
    `NsfwMask.Name(Title)` (its `title` attribute too) and a `chip nsfw` badge; the box icon, never its picture; the meta line
    without `Detail` (it holds the version's name; the request has no field of its own for the base model, and the text is
    never parsed): "from {AskedBy}", a model's "{kind} · from {AskedBy}"; the state words, the bar and the folder
    (`DownloadText.Folder(job, masked: true)`, never the path with the file name) as always, and every button acting on
    its job ("Open folder" opens Explorer at the file, outside Studio).
    - **A masked entry shows no free text** (review round 2 of #65): scrubbing unknown text cannot be made safe, every
      round found another spelling. Its message is `DownloadText.MaskedMessage`, chosen by the job's state and
      `DownloadFailureKind` alone, never taken from `job.Message`: a fixed sentence per kind ("A key is needed for this
      download. Add one in Settings.", "This file is no longer there.", …); where the real sentence holds numbers or a reason,
      "… Switch to NSFW mode to read why." (any kind it does not name: "Something went wrong with this download. Switch
      to NSFW mode to read what.", never "the download failed": a removal that did not finish has that kind too, review
      round 3); a finished job with an open hand-over "The file is saved, but something is left to do. Switch to NSFW mode to
      read what."; any other message "Switch to NSFW mode to read this message.". The buttons are decided as always.
    - A waitlist entry's "Download" answer goes to the row with its kind (`WaitlistRow.SaidKind`); the masked row shows
      `WaitText.MaskedSaid`: still in early access made again from the entry's date (`WaitText.StillEarlyAccess`), the
      fixed sentences of no LoRA folder, not on the list and Civitai not reached, anything else "It could not be downloaded.
      Switch to NSFW mode to read why.".
    A row renders on the mode's change itself, so a switch never leaves a
    name on screen. "Remove it from the list?" names a masked job's folder only; "Cancel this download?" names nothing.
    The footer names one masked job "Mi… NSFW · … left". The queue's line, the drive lines (`DownloadsLive.Jobs`), the tabs'
    numbers and the footer count every job; there is no "N hidden by SFW mode" in the panel. NSFW mode is unchanged.
  - **`DownloadAsk.ShowNsfw`** (#63): Browse's "Download {n}" of a pasted address (never a bare number) sets it (`DownloadPrompt.Ask(offers, askedBy,
    showNsfw)`), because the page shows that NSFW model in SFW mode. The dialog of several then neither leaves out nor
    unticks an NSFW row, also when the mode is switched while it is open; it shows no picture. Without it the dialog of
    several leaves out and unticks what SFW mode hides, as before. The one-model dialog ("▾", a double-click) keeps its
    head's rule: the safe picture or "No preview".
- **The search box:** a Civitai model link is the first group ("Civitai link", `CivitaiLinkSearchSource`, looked up 400 ms
  after the last different link, one lookup at a time, kept five minutes); it never narrows the page; Enter or a click opens
  the dialog. The LoRA Viewer marks a card whose file arrived in this session "New" (`NewLoraMarks`) until it is opened or
  the viewer is left.
- **Models** (#46, plan `docs/superpowers/plans/2026-12-18-models-and-hugging-face.md`): checkpoints, diffusion models, VAEs and
  text encoders go through the same offers, dialog, queue and panel as LoRAs. `DownloadKind` has the four appended (the list
  stores the names).
  - **`ModelKinds` (`Downloads/Models/`) is the one place for the kinds:** names and ComfyUI's subfolders
    (`checkpoints`, `diffusion_models`, `vae`, `text_encoders`, as the Installer SDK's `ExtraModelPathsConfig`), and the
    target: `{DownloadFolders.ForModels}\{subfolder}`, the same below another of the user's model folders chosen in the dialog
    (#71), or a folder picked by hand that is none of them, taken as it is. A LoRA never goes into the
    model folder (the guard is in `RequestsAsync`: a LoRA pick ignores `FileIds` and `Kind`). By the settings a model never
    goes into a LoRA folder; one the user picks by hand is allowed, and the dialog says when it is inside a LoRA folder
    ("This folder is inside one of your LoRA folders. Programs that read it may list the file as a LoRA.", review round 1).
    The LoRA Viewer opens a model's dialog without its "beside" folder.
  - **A model has no library entry.** It is never handed to the LoRA library. A model's file is "installed" when the queue
    holds a finished job with its key (`CivitaiOffers.FinishedKeys`), or when the library, **if it can be read right now**,
    holds its SHA-256, or its version id **for the version's own file only, and only when none of the version's model files
    is held by its hash** (then the id is all that is known; a checkpoint in a LoRA folder; review rounds 1 to 3). **A failed
    library read of any kind** (not open, a locked file, a busy disk; only the caller's cancel goes on)
    is "nothing known" for a model: it is offered and requested while the library opens, is broken or cannot be read
    (Browse's cards too), never refused or held back for it. **For a LoRA** "not open" keeps the library's own sentence
    (only a `LibraryNotOpenException`'s text is shown as one, review round 3; the library throws it from its "unless ready"
    guard), and any other failed read refuses with "Your library could not be read right now. Try again in a moment."
    (`OfferProblem.LibraryNotReady`), never a download on a guess. No exception of an offers call escapes a click: the
    dialog's and Browse's handlers say any failure ("The download(s) could not be added: …"). A model's file asked for again
    is refused "{name} {version} is already downloaded." ("{name} {version} · {file} is already downloaded." when its
    version has several model files; `InstalledVersion.FileId`); the dialog names each once, unticks only the refused files
    and adds the free ones with the same click; the layout's notice then says "{n} downloads added." and the left-out
    sentences (`DownloadsAdded`, review round 3). After "Clear finished" it is offered again, and the queue's hash rule
    finishes it at once; a file deleted on disk stays "Installed" until its row is removed from "Finished".
  - **The proposal is never shown as a fact** (`ModelKindGuess`). **A Civitai file is judged by its own file type first**
    (`CivitaiModelFile.Type`, case and surrounding blanks ignored; review round 1 of #54: a Checkpoint page's UNet alone,
    typed `Other`, was a checkpoint): `Diffusion Model` and `UNet` are diffusion models, `Text Encoder` a text encoder,
    `VAE` a VAE, any other type (`Other`, one nobody knows yet) proposes nothing. Only `Model`, `Pruned Model` or no type
    take the page's rule: Civitai's VAE is a VAE; a Civitai "Checkpoint" is a
    diffusion model when its file is a GGUF, and a checkpoint **only when its version's base model belongs to a family whose
    checkpoints are whole** (the name starts with SD 1, SD 2, SDXL, Pony, Illustrious or NoobAI, but not Pony V7, which is
    AuraFlow-based; review round 4). Any other
    base model, or none, proposes nothing: for Flux, Qwen-Image, Wan, HunyuanVideo, Chroma, Z-Image, HiDream, LTX … a
    "Checkpoint" upload is mostly the diffusion model alone, and an allow-list fails a new family to "you choose", never to
    a wrong folder (Browse's one click then opens the dialog). A file by its folder names first, then its name, whole parts
    only (`clipboard` is not `clip`), and **only a model file** (`ModelKinds.FileEndings`: a config or an ONNX file gets no
    proposal; the user can still choose a kind).
    Review rounds 1 to 4: `clip_vision`, `vae_approx`, `visual`, `vit` and OpenCLIP (`open` right before `clip`) are no kind
    (#54: `ella` too, an adapter; review round 1 of #54: `openvino`, an OpenVINO export); a file that bundles several (`incl`,
    `including`, `with`/`baked`/`no` right before `vae`) proposes nothing unless a folder names its kind; in the file name a
    rule word right after a digit is part of a version (`0.9vae` is no VAE: the SDXL base and refiner are checkpoints); a
    folder is the Checkpoint rule only when its whole name is `checkpoint` or `checkpoints`, and there a file name that
    clearly names a text encoder or a VAE wins (#54: `checkpoints/t5xxl_fp16`; not a bundled file, by the file name's
    narrower rules below); a GGUF with a language model's word (and no `image`) proposes nothing; and a VAE proposal for a
    file known to be above 3.5 GB is dropped (`ModelKindGuess.LargestVae` = 3,500,000,000 bytes, #54: Wan 2.2's VAE is
    2.82 GB, a whole SD 1.5 checkpoint 4,265,146,304 bytes, under 4 GiB; the few VAEs above the limit, about 5.2 GB on
    Civitai, get no proposal; the size is the only other input).
    **A file name's rules are narrower than a folder's** (review round 1 of #54: `A-Zovya_Photoreal-V3-VAE-pruned`, 2.3 GB,
    was a VAE and `Babes_1.1_clip_fixed`, 3.85 GB, a text encoder, also in a checkpoints folder): `clip` names a text encoder
    only as CLIP-L or CLIP-G (`clip_l`, `clip-g`, `clipl`, `long_clip_l`; not `clip_h`, which is mostly the CLIP-ViT-H image
    encoder, review round 2 of #54; a folder named with `clip` still decides),
    `checkpoint` names nothing (in machine learning it only means saved weights), and a VAE by its name alone is dropped
    above `ModelKindGuess.LargestVaeByName` = 1,500,000,000 bytes (pruned SD 1.5 checkpoints start at about 2 GB; in a
    checkpoints folder the folder decides then; Wan 2.2's 2.82 GB `.pth` at a repository's root gets no proposal).
    `ModelKindGuessTests.RealNames`, `RealNamesRoundFour` and `RealNamesRoundFive` hold 46 + 171 + 78 file names with what
    Studio proposes: real ones, and in the last also made-up edge cases (a trailing blank, a `.part`, `big_vae`, a folder only
    named like `checkpoints`); `WholeCheckpointNames` 11 whole SD 1.5 checkpoints named "VAE" or "clip" (8 real, 3 made up).
    **Each version and each file has its own proposal** (#54: a page can hold an SDXL and a Flux version):
    `VersionOffer.ProposedKind` is its own file's, judged with its own base model; `FileOffer.ProposedKind` each file's (a
    GGUF beside a checkpoint is a diffusion model); `ModelOffer.ProposedKind` is the newest version's (the cards, Browse's
    one click, the dialog of several). A request without a chosen kind (`OfferPick.Kind`) takes each asked file's own
    proposal; a file without one refuses the call ("Choose what kind of model this is.").
    The dialog shows it in the "Kind" select: the proposal the ticked files share; when one has none it says "Studio could
    not tell what kind of model this is.", when two or more proposals differ "The ticked files are of different kinds
    ({kinds, in the select's order}). Tick one kind at a time, or choose one kind for all." (a file without a proposal never
    counts as different), and Download stays off until a kind is chosen. It follows the ticks until the user picks a kind;
    the pick holds for every ticked file until a file whose own proposal is another kind, or which has none, is ticked
    (review round 2 of #54: the pick was made before that file was in view), then the ticks decide
    again (review round 1 of #54: the kind chosen for an older Flux version took the SDXL checkpoint ticked after it into
    `diffusion_models`). From Civitai only Checkpoint and VAE (`CivitaiOffers.IsModelType`).
  - A version's files (`VersionOffer.Files`, `FileOffer` with a label from Civitai's file details): a model lists every
    model file (`ModelKinds.FileEndings`: `.safetensors`, `.sft`, `.gguf`, `.ckpt`, `.pt`, `.pth`, `.bin`) with an
    address, the primary first; on no page a file whose Civitai type is no model of the four kinds (`Negative`, `Config`,
    `Training Data`, `Archive`, `Enhancement LoRA`, `CLIPVision`, `Workflow`: `ModelKindGuess.NotAModelFileTypes`, review
    round 1 of #54), and on a Checkpoint page no `VAE` either (#54: ticked, it went into `checkpoints`). The file types
    seen on real Checkpoint pages: `Model`, `Pruned Model`, `VAE`, `Negative`, `Config`, `Training Data`, `Archive`,
    `Other`, `Text Encoder`, `UNet`, `Diffusion Model`, `Enhancement LoRA`, `CLIPVision`, `Workflow`.
    **A model's own file is the first of those** (review round 1): the primary when it is a model file, never a primary ZIP;
    the version's state, size and name, the one click, the proposal and a request without chosen files all use it, and a
    version without a model file is "No file". A file's state is Installed, InQueue, else what the version's access gives
    it (Paid, EarlyAccess), else Free (review round 2): an early-access or paid version's files are never free. In the
    dialog a model's version can be ticked while any of its files is free, so a downloaded or downloading primary never puts
    the others out of reach. A label leaves out a word Civitai sent that
    Studio's enums do not know (`CivitaiFileMetadata.FpIsKnown`, …). A row's meta line names a model's kind; its done text
    is "Saved", never "In your library".
  - **Hugging Face:** one file per link (`HuggingFaceLink.Parse`; a repository or folder link gets "This link points to a
    whole repository. Paste the link of one file."). `HuggingFaceOffers` is the one class that asks Hugging Face (the transfer
    aside): one HEAD on the resolve address when the dialog opens, never while typing, on a client that **does not follow
    redirects**, so the key goes to huggingface.co only; size from `X-Linked-Size` (else a 200's `Content-Length`), hash from
    `X-Linked-ETag` when it is a SHA-256. 401/403 is "needs an account that accepted its terms" with "Open on Hugging Face".
    The search box's `HuggingFaceLinkSearchSource` (group "Hugging Face link", beside the Civitai link) offers "Download
    {file} from Hugging Face"; an HF link never narrows a page. Its dialog has the models'
    "Goes to" (#71). A refusal in the transfer has Hugging Face's own sentence.
    Review round 1: `hf.co` links count (requests still go to huggingface.co); a pull request's revision `refs/pr/{n}` is
    kept encoded in the resolve address; a dataset's or a space's link gets "This link is to a dataset or a space. Studio
    downloads model files."; the dialog finds the file in the queue by `IHuggingFaceOffers.KeyOf` and says "This file is
    already downloaded." or "This file is downloading." with Download off. The key never reaches the host a redirect leads
    to, in the HEAD and in the transfer (`SdkFileTransportRedirectTests`).
- **The LoRA Viewer's versions** (#45, `LoraCivitaiVersions` in the detail panel):
  - The block "On Civitai" asks `ICivitaiOffers.FindAsync(pageId)` only when a card's panel opens (never at start, never for
    the whole library), and judges again on the queue's and the library's events without a call (`RefreshAsync`). The local
    part never waits for it; the panel reads its detail again quietly on `CardsChanged` and keeps the selected version.
  - "Newer" is `NewerVersion.Of` alone: Civitai's own order, per base model, a free or queued version above an installed one
    of the same base model. Nothing is announced when the installed version is no longer listed: then "newer" cannot be known.
  - A version from the viewer goes beside the shown file (`Path.GetDirectoryName(Card.FilePath)`, not sorted), so it joins
    the same card: the banner's one click with `TargetChoice.Exactly(folder)`, a row's "Download…" through
    `DownloadPrompt.Ask(offer, askedBy, folder)` ("Beside the version you have."). Nothing is deleted or replaced.
- **The waitlist** (#47, plan `docs/superpowers/plans/2026-12-18-waitlist.md`): early-access LoRAs the user waits for. **One
  service for the whole app**, `IWaitlist` (`CivitaiWaitlist` in `Downloads/Waitlist/`, a port of the old `CivitaiWaitlist`
  with its comments), a singleton beside the queue, started in `Program.cs` beside `IDownloads.StartAsync`.
  - **Its file** is `waitlist.json` beside the settings (`StudioPaths.WaitlistFile`, `WaitlistFile`): camelCase, `version` 1,
    `oldAppRead`, `entries`; written whole through `AtomicFile` (durable) after every change, before `Changed` is raised. It
    holds no key and no download address (the picture's is the only one). A state it does not know makes the file
    unreadable, never a half list. **A file that cannot be read is never written over:** the list stays empty and nothing is
    written until the user adds or removes something; then it is first **copied** aside as `.unreadable` (`.2`, …), once,
    and the atomic write replaces the original (review round 1: moved aside, a write that then failed left no file, and the
    old app's list came back). When the copy fails nothing is written; when the write fails the original stays where it is.
    A save that fails keeps the change in memory, says so (`Problem`) and is tried with the next.
  - **The clock asks nobody** (`TimeProvider`, a tick a minute): it raises `Ticked` on every tick and `Changed` when a date
    passed or the time left in words changed (`(VersionId, State, WaitText.Left)`; rows render again then, `WaitButton` on
    both: its "Wait 5 hours" is for a version not on the list, which `Changed` never concerns) and saves nothing;
    `Current` applies `WaitlistEntry.At(now)`. **Civitai is asked only by "Check dates"** (at most three at once; a second
    call joins the first) **and before a download from the list**, never at start and never by a timer. Each check drops
    the gateway's cached version (`ICivitaiApiCache.InvalidateVersion`); a failure keeps the date and is `CheckFailed`.
  - **Nothing is downloaded without a click.** "Download" checks the entry; only a version Civitai confirms free is asked of
    `ICivitaiOffers.FindAsync(modelId)` and `RequestsAsync` (with `OfferPick.Sha256`: a LoRA's file is the one with that
    hash when it has its own address, else the primary) and added through `IDownloads.AddAsync`. **The entry leaves when its
    download is queued** (or the library has it: `AlreadyInLibrary`); then the panel's queue shows it. One call per version
    at a time. Still in early access, the entry stays with the new date and the row says so.
  - **A version gone from Civitai is followed by its file's SHA-256** (#617 of the old app, `FindRepublishedAsync`'s
    refusals); the names shown stay, the note says where "Open on Civitai" now goes, NSFW is only ever raised.
  - **The old app's list** (`%LocalAppData%\DiffusionNexus\civitai-waitlist.json`) is read **once and only read**
    (`CivitaiWaitlist.OldAppFile`, review rounds 1 and 2). **A normal run reads it from the old app's usual place,
    `%LocalAppData%\DiffusionNexus`, always**: the old app writes its list there whatever its database's place. **A run with
    its own data folder (`StudioPaths.HasOwnDataFolder`) never reads it from that usual place**, whatever its settings say:
    only from the folder above the old database the library import would read (`legacyDatabasePath`) when that lies in a
    folder named `Data` and is not the usual place (full paths, case and trailing separators ignored), and from nothing for
    a database path that is not plain and local (two separators at its start: a share, `\\?\`, `\\.\`; relative; blank).
    A junction that leads to the usual place is accepted as it is: only someone writing a test run's settings can make
    one. So a test run needs no scratch `legacyDatabasePath` to stay off the owner's list; a scratch `waitlist.json` with
    `"oldAppRead": true` stays as a second guard for checks. An entry the list has is left out; `oldAppRead` is then saved,
    so a removed entry never comes back.
  - **An old entry's picture is kept only when the old list marks it NSFW** (review round 1): the old app stored the
    version's first picture whatever its rating. Any other shows its icon until a check with Civitai succeeds; then a
    missing picture is filled by the rule of a download's picture (`CivitaiOffers.PictureOf`: the safe one for an entry
    that is not NSFW, none when there is none).
  - **In the shell:** the panel's tab "Waitlist" between "Queue" and "Finished" (`DownloadsPanelState.Waitlist`, its count
    and in green "{n} free"; rows are `WaitlistRow`, rendered only when their entry changed), the footer's "{n} now free"
    (on every page; it opens the tab and downloads nothing), and **one button, `WaitButton`** ("Wait 3 days" / "On the
    waitlist", `WaitText.Button`) on a Browse card in early access, in the dialog's early-access row (not in the dialog of
    several) and in the LoRA Viewer block. A paid version and a model that is not a LoRA never get it. **SFW mode masks an
    NSFW entry, never hides it** (#65): the panel passes `WaitlistRow.Masked` (part of the row's change check); the row shows
    `NsfwMask.Name(ModelName)` and the badge, no picture, the base model alone on its meta line (never `VersionName`), and
    its notes through `WaitText.MaskedNote` (`WaitText.Row(entry, now, masked)` for a gone one): a followed file's and an
    "already on your waitlist" note quote the new model's names, so they say the same "under another name"; a note Studio
    did not write (the old app's list) is left out, on a gone row `GoneText` instead. The notes' copy lives in `WaitText`
    beside their masked forms (a masked note is one of Studio's fixed sentences or nothing). A masked row's sentence of a
    "Download" that did not queue is chosen by the answer's kind, never its text (`WaitText.MaskedSaid`, #65 review round 2;
    the panel keeps the kind beside the text and passes `SaidKind`). The tab's numbers, "{n} free", the footer's "{n} now free" and "Download all free ones" include
    the masked entries. **"Download" and "Download all free ones" run in the panel** (review round 1): the latter is each
    free entry the tab shows, one after the other (not the service's `DownloadAllFreeAsync`, so each row shows its own
    "Checking with Civitai…" and its own sentence); a sentence of a "Download" that did not queue shows under the row
    of `WaitlistDownload.VersionId` (a followed file's new id) until that entry changes, none for Gone and Paid (the state
    line says it). Components read "now" from `TimeProvider` (registered in `AddStudioDownloads`), so tests set the clock.

## Browse Civitai

#44 (plan `docs/superpowers/plans/2026-12-18-browse-civitai.md`, design `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`).

- **The searching is plain code** in `Downloads/Civitai/Browse/` (`BrowseSearch`, `BrowseVisibility`, `BrowseFilter`,
  `BrowseSorter`, `CivitaiLinkLookup`), a port of the old `CivitaiBrowserViewModel` with its comments, tested without Blazor.
  The page is thin: no queue, transfer or dialog of its own. **A new text, filter or link is a new `BrowseSearch`**, and a new
  one cancels the running batch, so an older search's answers never land and "busy" is the newest one's.
  - Civitai is always asked with `nsfw=true`; the content mode hides here. Types and base models go as repeated parameters; no
    base model, or every one the catalog knows, is no filter. A chosen name Civitai no longer lists is kept and sent.
  - 100 per page (Civitai's maximum: `query` with `baseModels` keeps only the survivors of each page, see `PageSize`). A
    batch pages until 50 of **its new** cards are visible, the cursor ends or 10 pages were asked: a filter that hides
    everything never pages on for good, "Load more" asks for the next ten.
  - With a text, Civitai answers in relevance order (it still filters each page by base model, see `PageSize`): one `tag=`
    query is merged in once per search, when its first batch has finished (however many tries that took) and is thin;
    everything loaded is sorted here, also after a failure, and the page says so (`BrowseVisibility.TextNote`, plus
    `BaseModelsNote` when base models are ticked).
  - Archived, taken-down and versionless models are skipped; a model is shown once. "Too many requests": "Civitai asks to
    wait a moment." while the one retry waits; no answer "Civitai could not be reached."; anything else "Civitai's answer
    could not be read."; what loaded stays and the cursor still names the failed page ("Try again").
  - **A batch never throws** (review round 1): anything but its own cancellation is a problem with "Try again". A model
    that cannot be added or judged is left out and counted; `BrowseVisibility.Judge` answers null for it, and `View` counts
    it, never a crash of the page. The page's rebuild never throws into the dispatcher (that ends the circuit).
  - **The client hands out whole answers** (`CivitaiWholeAnswers`, every model and version it returns): a null list is an
    empty one, a null entry is left out (in a page: counted), `"items": null` is an empty page. JSON's `null` reads without
    an error, and every caller trusts the declared `[]`.
  - **A page with a model the client cannot read costs that model, not the page:** `CivitaiClient.GetModelsAsync` reads
    item by item when the whole page fails and counts the rest in `CivitaiPagedResponse.Unreadable` with their ids
    (`UnreadableIds`: the search counts one model once, also when the text page and the tag query both send it). Metadata
    that does not read gives its cursor alone; a cursor that cannot be read, or a body that is not JSON, still throws:
    ending there would show part of the results as all of them. **A cursor is text, a number, `null` or absent**
    (`NextCursorJsonConverter`, review round 2): `true`, `false`, an object or a list fails the page ("Civitai's answer could
    not be read." with "Try again"), never "no more pages".
  - Installed, early access and paid are the newest version's, by the offers' rule (`CivitaiOffers.StateOf`): a card, a tick
    and the dialog never disagree. Early access and Paid never stack. Each is hidden only by its own tick; "Show them"
    brings back exactly the number it names (what SFW mode hides is counted there only). **A link ignores the ticks and the
    mode** (#63, the shell's first exception; the mode only for an address, never a bare number, review round 2): its NSFW
    model is shown in SFW mode, never "hidden by SFW mode" (`HiddenBySfw` counts only what is really hidden); the card shows
    the safe picture, else its picture blurred (`BrowseCard.IsBlurredIn`; the tile takes that picture's ratio), and the
    badge "NSFW" first; the notes say "This model is marked NSFW on Civitai. It is shown because you pasted its link; in SFW
    mode its picture is a safe one or blurred." (`.bc-link-nsfw`; one address finds one model at most, so there is no
    plural). The card asks the rule with its `SafeOnly`, so a mode switch renders it as before; its picture box is keyed by
    the address and the blur, so a switch makes a new box (a "no-pic" the browser added stays true). A bare number's
    "Download {n}" does not set `ShowNsfw`.
  - **One badge counts the installed versions** (#63, `BrowseCard.InstalledBadge`): "Installed" when the newest is the only
    installed one, else "1 version installed" / "N versions installed" (the versions whose state is Installed, the dialog's
    "Installed" rows). Never "older": the other version is often for another base model (owner).
- **`BrowseSession`** (scoped, one per window): the filter, the search, the installed snapshot, the catalog's base models.
  Coming back asks Civitai nothing; an empty box gets the results' text back (`PageSearch.Restore`), and `keepScroll`
  puts the list's place back. The saved filter is read once, on the first visit in the circuit; nothing is asked in the
  static prerender and nothing at app start (the catalog, `ICivitaiBaseModelCatalog`, is read when the page first opens;
  its cache is `cache\civitai`). **After every start the page searches the box's text** (`SearchTheBoxText`, review round
  2): on the first visit, after a typed text's wait, and when a page went while the start read; a text still in its wait is
  that path's to search. The box and the results never disagree.
  - **What is installed is one value** (`BrowseSession.Installed`, an `InstalledAnswer`: knowledge, snapshot and sentence,
    replaced in one step; review round 2). Read it once and build from that value; the page keeps the one its cards were
    built with for the notes. Never two fields read apart.
  - **Its four answers** (`InstalledKnowledge`): Known; NotYet while the library opens (every LoRA card's button is off and
    says "Checking your library", "Download {n}" is off, the Installed tick hides nothing and says "Your library is still
    opening: installed LoRAs are not hidden yet.", only then); Unavailable when the library failed (its sentence above the
    cards, no download from them); Unreadable when the library is open but reading it kept failing ("What is installed could
    not be read: {reason}" with "Try again", no download). Never a made-up "nothing installed", never "still opening" when
    nothing opens. The session reads again on `IStudioDatabase.Changed`, without asking Civitai.
  - **A read that fails while the library is open is tried again by itself** (`BrowseSession.RetryWaits`: 250 ms, 500 ms,
    1 s; `RetryWait` is the seam tests replace), then Unreadable. The last answer stands while it tries; the window's going
    ends the tries and publishes nothing.
  - A scroll place belongs to one search (`SearchNumber`, handed to `keepScroll`): a new search starts at its top, "Load
    more" keeps the place.
- **Who renders when:** the page works the cards out on the session's, the mode's, the queue's and the library's events,
  never per render. A card keeps its instance while it shows the same (`BrowseCard.Shows`), so a finished download renders
  its own card only; `CivitaiCard` renders for a new instance or a mode switch, `CivitaiCardBar` renders itself on the
  queue's progress. The selection compares by model id (`BrowseCard.ById`).
- **The box on this page:** the page registers `SearchKind.Civitai` ("Search Civitai, or paste a link…"); on this page only a
  model link passes `PageSearch.SetText` and shows its card ("Your link"). The page waits 200 ms more, so a search goes out
  400 ms after the last key. Elsewhere the last group is Civitai: "Search Civitai for …", or "Show it in Browse Civitai"
  under a link's dialog row; such a row hands its text over (`SearchEntry.HandOver`) and is left out on the page it would
  hand it to (`SearchIndex.Find(…, page)`).
- **"Downloads go to"** (#63, `BrowseTarget`, its own row `.bc-target` between the toolbar and the notes): a select of this
  side's enabled folders with a path (the option's value is the entry's place, the selected one `DownloadFolders.ForLorasAt`
  / `ForModelsAt`) and, on the LoRA side, the ticks "Base model folder" and "Category folder" (the old app's "Create Base
  Model Folder" / "Create Category Folder", on by default). It saves into the very settings the Settings page shows
  (`SaveLoraDownloadFolderAsync`, `SaveLoraSortAsync`; on the Models side the `isDefault` mark through
  `EditBaseModelFoldersAsync`, by place and only when that place still holds that path, raising `ModelFolderChanges`), as
  the Settings sections do: one step after the other, a failed save says "The settings could not be saved: …" and draws
  the control anew, read again on `WindowFocus.Returned`, `LoraFolderChanges`, `ModelFolderChanges` and a new phase of
  the import (`ILegacyImportService.Changed`, compared by phase, review round 1), nothing read in the static prerender.
  Without a usable folder it says "No LoRA folder is set." / "No model folder is set." with "Open Settings". **No example
  path and no preview, on purpose** (owner). The one click and the dialog read the settings when they run, so the row
  needs no link to them.
  - **The select is always a new element with the options that match its value** (review round 1, F1): keyed by the
    side, the generation and every option it shows (`BrowseTarget.KeyOf`), its options keyed by place. A browser applies a
    select's value only until one option matches; options rewritten in place under the same value (a side switch, a
    folder switched off in another window) left it showing another folder than the one downloads go to. bunit reads the
    `value` attribute and cannot see this; the tests pin the key (`SelectKey`), and the check is a headless browser.
- **Downloading:** the one click takes the newest version, free, to the settings' folder, sorted as set ("… is downloading
  to Krea 2\Character", with "Show"); without a LoRA folder the dialog opens instead. "Download {n}" opens the dialog of
  several (`DownloadPrompt.Ask(offers, askedBy)`, each model's newest version, also for one); only its additions clear the
  selection (`DownloadPrompt.Added`, told apart by `DownloadAsk.Several`), never a card's own dialog. The layout empties
  the box only after a link's dialog: on this page the box holds the search.
  - A card built from an older snapshot can still say "Download" for a LoRA installed meanwhile: the one click is refused by
    `RequestsAsync` (its sentence in the toast), and the session reads the library again, which turns the card "Installed".
  - **A model that is not a LoRA** (a link or a bare number can find a checkpoint) offers no download: its button is off and
    says "Not a LoRA", it is never counted in "Download {n}", the dialog of several lists it as a row that cannot be ticked,
    and "▾" opens the dialog that says why.
- **"LoRAs | Models"** (#46): the toolbar's first control (`span.seg.bc-side`). The side is the filter's type
  (`BrowseTypes.AllModels`, `Checkpoint`, `Vae` on the Models side; `BrowseFilter.IsModels`), so a saved filter comes back on
  its side. Switching sets that side's "all" type, keeps the other filters, clears the selection and searches anew. A model
  card's one click takes the newest version's primary file with the proposed kind to the model folder; without a model folder
  or a proposal the dialog opens. "Download {n}" counts only models with a proposal (`BrowseCard.CanDownloadWithOthers`).
  What is installed of a model is the queue's (`BrowseVisibility.Judge(…, finished)`), so a finished download turns its card
  on the queue's event, without the library.
- **The saved filter** is `browseCivitaiFilter` (the enums' names as words, `BrowseFilterSettings`): whole or nothing, an
  unknown word is no saved filter. "Save filter" saves all of it, ticks included; "Reset" goes to the defaults and leaves
  the saved one alone. `BaseModelFilter` without `OnSave` has no save part: one control per job.

## Recipes

#48 (plan `docs/superpowers/plans/2026-12-18-recipe-from-a-picture-link.md`, design `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`).
A Civitai picture link in the search box opens `/recipe/{id}`: the picture's prompt, settings, and the LoRAs and models it used
with their weights and whether they are installed.

- **The recipe code is the old app's, carried over, not rewritten** (`Downloads/Recipes/`, from `DiffusionNexus.UI\Services\
  CivitaiRecipe\`, `PngChunkReader`, `Distiller\ComfyUiPromptTracer`, the static half of `ImageMetadataParser` as
  `A1111Parameters`), with its tests and the example's two fixture files (`TestData/Recipes`, byte for byte, `-text`). Its
  comments hold what Civitai really does (`nsfw=X`, the PNG under a `.jpeg` address, parameters only in `eXIf`, the zeroed
  negative). A reader's rule changes only when a ported test demands it. What differs: the log lines are gone (they get
  Studio's own when the recipes are next touched, #99), the site data and the picture file come through `ICivitaiSiteClient`, the key from `IApiKeys`, `RecipeStatus`
  judges with `InstalledLoras` and the offers' rule, and the store has no default root.
- **`GenerationDataReader.Read` is the one public door to the readers** (#78, for the Gallery); they stay internal. It never throws for
  a file: it says what came of it (`GenerationReadState`), and why without naming a folder. The denoise comes beside `ImageRecipeData`,
  never in it: that record is `recipe.json`, whose layout both apps share. What a gallery needs and a recipe does not is decided
  there, not in the readers:
  - An EXIF comment that by itself gives not one setting (a camera's, "Screenshot", or the user's own words) is taken out before the
    readers get the texts, whatever workflow is beside it.
  - **A settings text that is a JSON object never reaches the readers** (review round 2: a `<lora:…>` tag in the middle made the whole of
    it a prompt), also when it is not quite right: zeros and a byte order mark around it, a comma or a comment too many. In a PNG's
    `parameters` it is generation data of another program and "could not be read"; in an EXIF comment only
    SwarmUI's is (`sui_image_params`), any other is a phone's and counts for nothing.
  - **The time limit is what keeps anyone from waiting for a file, not the limits in front of the readers.** The ported readers walk a
    text again and again, and a new shape beat every set of limits so far (review rounds 1 and 2). `Read(path, limit, late)`
    (`TimedReads`) reads on a thread of its own and stops waiting when the time is over; the thread ends by itself and hands its answer to
    `late`, and while four such are alive none is started.
  - **Never give such a thread another priority** (review round 3). The garbage collector stops every thread of the app and waits until
    each has come to a halt; one of a low priority gets no time while the other cores are busy, and the whole window stood still for
    6 to 21 s. The four places are what limits the cost.
  - The limits (64,000 characters of settings, 1,000,000 of a graph, 1,000 nodes, 512 properties of a node, 64 characters of an id,
    `MaxGraphWalk`, `MaxHashWalk`) keep the known shapes short, also for whoever reads without a time limit. What else the file holds is
    still read, and a text that was left out is never "no generation data".
- **Faults of the ported readers that were fixed for the gallery, which holds any file** (#78; they hold for the recipes too): a chunk
  length that cannot be true ends the reading (it looped for ever); a compressed iTXt chunk is inflated, a plain one with that flag
  is taken as it is (`PngChunkReader.AsText`, asked first: UTF-8 or else Latin-1, without control characters, zeros at the end aside),
  and what is neither a text nor a zlib stream is left out, replaces nothing and is told as "could not be read"; one text is at most 8 MB, also inflated, a compressed one 2 MB as it stands, all of a file 32 MB in 1,024 chunks
  (a picture under 1 MB took 5 GB of memory), and after 1,000,000 chunks of any kind the reading ends; the tracer and the hashes look
  things up instead of walking the list for each LoRA, with the same answers; of a JPEG the first 4 MB are read; "1,5" is no number (it was 15). They open files with `AtomicFile.OpenRead`, which shares
  them: Studio is never why a file cannot be written, renamed or deleted. **Ask such a stream for its `Length` once, never in a loop:** for a
  file shared for writing it is a call to Windows each time (200,000 chunks took 6 s).
- **Never guess:** a value that was not read is null in the data and "unknown" on the page; no default weight, sampler or
  size. A LoRA used twice shows both weights ("weight 1 / 0.8").
- **The sources, in the old app's order:** the original file (ComfyUI graph or the settings text; PNG, JPEG, a PNG's
  `eXIf`), judged by its first bytes; with a Civitai key also Civitai's own data for the picture, which stands in only when
  the file carries none ("the file wins"). LoRAs a workflow switched off are not part of the recipe.
- **The store** is `StudioPaths.RecipesFolder` (`{data folder}\Recipes\{id}\recipe.json` + `original.png|jpg|webp`), the
  old app's layout and JSON unchanged (`SavedRecipe.CurrentFormat` 1), so #49 can bring the old recipes over as they are.
  Every loaded recipe is saved (a re-paste moves its date); a download waits in `.staging` until the save adopts it, and
  nothing is ever deleted by itself. The JSON holds no key.
- **`IRecipes`** (`Recipes`, a singleton) is the one service the shell uses: one load per picture at a time (a second call
  joins the first; the load stops only when every caller gave up), the saved copy with "Could not refresh this recipe from
  Civitai (…). Showing the saved copy." when Civitai fails, "The recipe could not be saved: …" when the save fails.
- **Only `DiffusionNexus.Studio.Civitai` talks to Civitai:** the API through `ICivitaiClient`, the page data
  (`image.getGenerationData`, with the key as Bearer, to `civitai.com` only, on a client that follows no redirect) and the
  picture file through `ICivitaiSiteClient`. Nothing is asked while
  typing: the search box's row only reads the link (`CivitaiLinkSearchSource.PictureIdOf`); the page asks when it opens.
  A picture link never narrows a page and gets no "Search Civitai for …" row; a post link and a bare number get no row.
- **The picture file** (review round 1): only https on Civitai's own domains, `civitai.com` / `civitai.red` and names under
  them, case ignored; never an IP address, a trailing dot, a user part or another port (`IsPictureAddress`). No key, 2
  minutes, at most 200 MB ("the picture is larger than 200 MB": an announced size is refused before a byte is written, a
  longer body is cut off and its staging folder deleted). Civitai answers a picture's address with a 301 to its file store
  (`blobs-b2.civitai.com`): the pictures' handler follows no redirect itself, the client follows them by hand, each hop
  checked by the same rule ("Civitai sent the picture's address on to another site."), at most 5 ("… on too many times.").
- **SFW mode and an NSFW (or unrated) picture** (#66, plan `docs/superpowers/plans/2026-12-21-recipe-in-sfw-mode.md`; the
  owner on 2026-12-21, "Blur, prompt on a click"; one of the two exceptions in "The shell"): the recipe is **shown
  guarded** (`RecipePage.Guarded`, the one question the markup asks). First on the page a line says why (`.rc-guarded`):
  "This picture is rated {label}." (or "is not rated."), then what is guarded, naming only what the page really shows: "In
  SFW mode its picture is blurred and its prompt is closed until you open it." (a video post or a recipe without its file
  leaves the picture part out; one without a prompt text the prompt part). After "Show the prompt" it says "… Its prompt is
  open now." (review round 1).
  - **The picture** is blurred by CSS beyond recognition (`.rc-pic.rc-blur img`, 48 px; no hover, focus or click takes it
    away), never draggable while guarded (`draggable="false"` and, in the same rule, `-webkit-user-drag: none`), and its box
    is keyed by the address and the blur, so a mode switch makes a new element. No button shows it sharp; nothing else
    paints it, and no other rule that reaches it (a bare `img`, or one under `.recipe`, `.rc-left`, `.rc-page`, `.rc-pic`)
    may set a `filter` or `transform` (a test reads the style sheet). Unguarded (NSFW mode, a safe picture) the `img` has no
    `draggable` attribute and is dragged out as before #66 (to the desktop, into ComfyUI: the file carries its workflow).
  - **The prompt and the negative prompt** are closed behind one button "Show the prompt", which opens both: each field
    says "Closed in SFW mode" in place of its text, keeps its "Copy" (it copies the real text, which shows nothing) and has
    no "Show all". **Before the click the page's markup holds neither text**, in no attribute, hidden element or collapsed
    remainder. They close again when the page shows another picture and on every switch of the mode. A field with nothing
    to close ("unknown", "none given", the zeroed negative) shows its word; with nothing to close there is no button.
  - Everything else is shown as in NSFW mode: the settings, creator, rating, size, the source note, "Open on Civitai", the
    star, the notices (under the guard line), the rows; but for the names (#69, next bullet): the masked rows, and while
    one is masked the settings' Checkpoint and VAE and the refusal line. "Show the prompt" opens the names too. NSFW mode
    is unchanged, its picture's drag included.
- **The rows are complete in every mode** (#66; it replaced review round 1 of #48, which left an NSFW model's row out and
  said "{n} hidden by SFW mode"): an NSFW model's row (`CivitaiNsfw.IsCardNsfw`, as Browse judges a card) is listed in SFW
  mode with an "NSFW" badge after its type (`RecipeResourceRow.SafeOnly`), its safe picture or none, and is ticked, counted
  and downloaded as any other. The recipe is what the user asked for by its link, and "Download the missing" downloads
  all that is missing; the same rule for a safe picture's recipe and a guarded one.
  - **Its name is masked until opened** (#69, plan `docs/superpowers/plans/2026-12-21-recipe-masked-names.md`, `NsfwMask`
    as in the Downloads panel). `RecipePage.IsMasked` is the one place that decides: SFW mode, the names closed, and an
    NSFW model's row (`RecipeRow.IsNsfw`), or in a guarded recipe also a row without a rating of its own
    (`!RecipeRow.HasOwnRating`: an unlinked LoRA, a resource that failed to load). A row of a model Civitai rates safe is
    never masked. `RecipeResourceRow.Masked` shows "Mi…" (its `title` too) and the "NSFW" badge; the tick's label
    "Download this LoRA"; the meta line `RecipeRow.MaskedMeta` ("{base model} · {size}", made where `Meta` is made, never
    parsed from it; nothing for an unlinked row); the type chip, the weight, the state, every button; a fixed note as it
    is (`RecipeRow.HasFixedNote`), a load error as "Could not be loaded" with its "Try again". **A masked row shows no free
    text**, as the panel (#65): nothing is cleaned of names by replacing.
  - While a row is masked the settings' "Checkpoint" and "VAE" show `NsfwMask.Name(value)` (no badge, the `title` too;
    "unknown" stays), and the refusal line under the rows is "Some of them could not be added. Show the names to read
    why.". A shown prompt and negative prompt name no LoRA through a tag then: every `<lora:…>`, `<lyco:…>` and
    `<hypernet:…>` tag shows "…" for its name (`RecipeRows.WithoutTagNames`, by the tag's syntax alone, never by a row's
    name; "Copy" copies the real text). "Show the names" (`.rc-show-names`, in the list's head, while a row is masked, and in a guarded recipe while its
    Checkpoint or VAE field is: those two are masked there until the names are opened also when no row is, review
    round 1) never opens the prompt;
    "Show the prompt" opens both; both close again for another picture and on every switch of the mode.
- **The page judges its rows through the offers** (`ICivitaiOffers.OfferFor` with what is installed, read once and again,
  coalesced, on `CardsChanged`, the queue's `Changed` and the library opening). A LoRA's row says "Checking your library"
  until it is known; a model never waits (review round 1): it is judged at once with the queue's finished downloads.
  Only a free LoRA can be ticked; "Download the missing" makes the offers' requests (one pick per model, asked by "Recipe")
  and adds them through `IDownloads`; a model has its own "Download…" (the dialog); early access has the `WaitButton`.
  The picture comes from `GET /recipes/pictures/{id}` (`RecipePictureEndpoint`), which serves only the file `IRecipes`
  names for the id.

- **The Recipes page** (#49, plan `docs/superpowers/plans/2026-12-18-recipes-page.md`, `/recipes`, first under Create): every
  pasted picture, in History until the star keeps it (Kept).
  - **The list is plain code** in `Downloads/Recipes/` (`RecipeList`: card, needs, what a selection misses, the search's
    match; `RecipeDateGrouper`), a port of the old `RecipeCardViewModel` / `RecipesTabViewModel` with their comments,
    tested without Blazor. The page draws it on the shared grid with **one heading per day group** (`HeadingBefore`), one
    selection model across the groups.
  - **`RecipesSession`** (scoped, one per window) keeps the view, the search text, the selection, the cards and what is
    installed, so a recipe opened from the list ("← Back to History" / "← Back to Kept"; from a pasted link "← Recipes")
    comes back to the same view, search, selection and place (`keepScroll`, one place per view). **Who reads the store:**
    only the session, through `IRecipes.ListAsync` (off the thread, unchanged `recipe.json` files are not parsed again), on
    its first visit and on `IRecipes.Changed`: one read at a time, at most one more after it. What is installed is read as
    `BrowseSession` reads it, and a new answer (a LoRA arrived) judges the cards again **from memory**; so does a new day
    (checked when the page is shown, and by one `TimeProvider` timer at local midnight). Typing narrows after 250 ms and
    reads nothing. The recipe page uses the same session for its star (`StartListAsync`: the list only).
  - A card keeps its `RecipeItem` per picture id; its `RecipeCardState` (values and status) is replaced whole, and
    `RecipeCard` renders only for a new state. "Checking your library" until what is installed is known; then the old app's
    status line, "Ready: all LoRAs are here" for ready. Small pictures come from `/recipes/pictures/{id}?size=thumb`
    (`RecipePreviews`, `DatasetPreviews`' way in `cache\recipes`, keyed by the original's path, size and time); a card never
    loads the original.
  - **Nothing is deleted without a click**, and every delete asks first, naming what goes: "Delete…" for the selection,
    "Clear history…" for every readable recipe in History, the ones SFW mode hides named in the question; after Yes each is
    checked again on disk, so one kept meanwhile stays. Unreadable recipes are shown (never hidden by the mode), never part
    of "Clear history…", deletable by selecting them; a newer Studio's recipe is shown and never kept, unkept or written.
  - "Download missing LoRAs ({n})" asks each missing version once across the selection (`RecipeList.Missing`), one pick per
    model through `ICivitaiOffers.RequestsAsync` (asked by "Recipes"), and names in its title what is left out (not on
    Civitai, could not be loaded, early access or paid).
  - **The old app's recipes come over once** (`OldAppRecipes`, `IRecipes.StartAsync` in `Program.cs`): each folder of the
    old app's `Recipes` whose picture id Studio does not have, copied as it is (so "kept" comes with it) through a staging
    folder, never overwriting, and moved into place patiently (`AtomicFile.Patiently`, #102: a virus scanner opens a new file,
    and Windows moves no folder with an open file in it); the old folder is only read (opened sharing read and write). The folder is found by **the
    waitlist's rule, one shared method** (`OldAppFolder.Find`): a normal run reads `%LocalAppData%\DiffusionNexus\Recipes`;
    a run with its own data folder never reads that place, only `{folder above a scratch Data database}\Recipes`. The
    marker `old-app-recipes-read` in Studio's recipes folder names what is still to bring over, one id per line (empty:
    nothing). It is written with every id **before** anything is copied (a first marker that cannot be written copies
    nothing), each id leaves it as soon as it is settled, and a copy that failed for a passing reason stays on it for the
    next start. **`RecipeStore.Delete`, and `Save` of a recipe Studio does not have yet, keep their ids away first**
    (`OldAppRecipes.KeepAway`, review round 2): off the marker, or, while there is no marker yet (a first start that failed
    before it), onto `old-app-recipes-not-wanted` (one id per line), which the first marker leaves out and which goes once
    the marker is written. So a recipe the user deletes never comes back, also after an import that did not finish or one
    that never wrote its marker, and Studio's own copy wins over an owed one. A delete whose ids cannot be kept away keeps
    those recipes ("Studio could not update its list of old recipes right now. Try again in a moment."); a save goes on.
    **A save of a new recipe that fails gives back what it kept away** (`OldAppRecipes.PutBack`, review round 3: onto the
    marker, or off the not-wanted list), so the old app's copy comes over at the next start; the one way an id returns to
    the marker after the first one.
  - **Every read-change-write of the two lists holds `OldAppRecipes.MarkerGate` (this process), then the lock file
    `old-app-recipes.lock` (opened sharing nothing: the stable and a dev build share the folder)**; the store's own lock
    comes before both, and the importer never takes it. The importer's "still on the marker? target there? move in, take
    off" is one step under them; when the lock file cannot be had (five asks, 60 ms apart) the id stays owed. A delete or a
    save first reads the marker under the gate alone (review round 3): a marker that names none of its ids needs no lock
    file at all; otherwise it asks about a second (`KeepAwayLockAttempts`) and decides again under the lock. Both lists are
    written durably. Files are never copied under a lock.
  - **A delete moves each folder aside once, then the held ones again together** (review round 3: at most four rounds,
    60 ms apart, about a quarter of a second whatever the number): Windows renames no folder with an open file in it, also
    one opened sharing delete (the picture served to the page). One that stays open keeps the recipe whole. A folder that
    is not there any more (another Studio deleted it) is no failure and is not counted. The problem is one sentence per
    reason, each with its number, the open files first: "Could not delete {N recipes}: a file of it (them) is open in
    another program. Try again in a moment." and "Could not delete {N recipes}: it (they) could not be removed from disk.
    Try again in a moment." for any other disk error. No sentence of a delete names a path or an error's own text.
  - While the import runs the page says so and grows with each recipe that lands. The page reads only
    `RecipesSession.IsBringingOldRecipesOver` (review round 3), the session's own state: true once it learns that the store
    brings over (`IRecipes.BringingOldRecipesOverChanged`, or `IRecipes.IsBringingOldRecipesOver` at its start), false only
    when a read that began after the import ended has landed (or failed), so "No recipes yet" never flashes before the last
    recipe. In SFW mode the note under the counter names its view ("1 NSFW recipe in History hidden
    by SFW mode"); the counter names the hidden ones of both views. A test run writes the marker into its scratch `Recipes`
    before the first start as a second guard.

## Releasing: the release button

Actions → **Release** → **Run workflow** (`.github/workflows/release.yml`). The form only appears once
that file is on `main`. From a terminal: `gh workflow run release.yml --ref main -f kind=preview [-f version=0.4.0]`.

| Kind | From | Result |
|---|---|---|
| `test` | any branch | A setup `.exe` as a workflow artifact (14 days). No tag. It never updates itself. |
| `preview` | `main` | Tag + GitHub **pre-release**: installs on the Preview channel get it. |
| `stable` | `main`, or a `hotfix/` branch started from the last Stable tag | Tag + full release, marked latest: everyone gets it. |

- The rules live in `Scripts/Resolve-ReleasePlan.ps1` (tests: `Scripts/Tests/Resolve-ReleasePlan.Tests.ps1`).
  - An empty version is the next patch.
  - Versions are **plain X.Y.Z, never a suffix**: a suffix makes electron-updater match releases by
    suffix and turns pre-releases on.
  - A release must be higher than every tag, or than every Stable release for a hotfix.
- **Promote a Preview to Stable:** untick "pre-release" on its GitHub release. Nothing is rebuilt.
- **Hotfix while a Preview is out:**
  1. Branch `hotfix/<name>` from the last Stable tag.
  2. Run `stable` from that branch; the version is e.g. `0.4.1` while Preview `0.5.0` is out.
  3. Merge the fix into `main` by PR.
- **Packaging** is `Scripts/Build-Package.ps1`, following the installer's `New-Release.ps1`: publish
  with the local builder config, then repackage with `Properties/electron-builder.json` and
  "publish never" to get `app-update.yml` and `latest.yml`. The workflow uploads with gh.
- **There is no version in the repository** (`0.0.0-dev` locally). The tag is the only record.

## The stable build on the owner's PC

`Scripts/build.ps1` (`build.cmd`) puts the merged `main` into `E:\StableVersion\DiffusionNexusStudio-<version>`, the
same way the owner's other apps do it. `Scripts/README.md` has the details, `Scripts/Tests/Build.Tests.ps1` the tests.
- The user environment variable `STABLE_VERSION_ROOT` names another folder than `E:\StableVersion`, for all those apps.
- **Never run it without `-InstallDir` yourself:** it changes the owner's daily app and Start Menu. To try it, give it a
  folder outside the repo.
- The version is the next release number plus the commit count of `main`. It is stamped, never committed.
- CodeSwitchX reads the settings at the top of `Scripts/_common.ps1` as text: keep them plain quoted strings. The Start
  Menu entry must not get the installed release's name.
- A packaged build made with it has no `app-update.yml`, so it never updates itself.

## Updater

Copied from the installer on 2026-12-07 (`DiffusionNexus.Installer.Electron/Services/AppUpdateChecker.cs`,
`AppReleaseFeed.cs`, `IAppUpdaterShell.cs`, `UpdaterLog.cs`, and the update part of `Home.razor`).
**A fix to one of these belongs in the other repo too.** Studio's differences:
- the channel comes from `IUpdateChannelService` (`%LocalAppData%\DiffusionNexus.Studio\settings.json`,
  env override `DIFFUSIONNEXUS_CATALOG_CHANNEL`), not from the catalog;
- `autoInstallOnAppQuit` is turned off on every check: an update installs only on "Restart and install", which asks first while something is being installed (#191, `StudioClosing.Restart`);
- a channel switch forgets an update downloaded on the old channel (`UpdaterLog.ForgetDownload`),
  also when its download finishes later. The page forgets it right at the switch (#119), because the check may wait up to
  90 s for its turn, and the check forgets again when its turn comes;
- no check is sent without `app-update.yml` (dotnet run, a test build): the page says "not installed"
  instead of showing electron-updater's ENOENT failure. The installer sends the check anyway; do not
  "restore" that when syncing.

**The order of the updater's events is not kept** (#112): ElectronNET runs each handler in a `Task.Run` of its own, and with the
version on disk already, `update-available` and `update-downloaded` are sent almost at once. `UpdaterLog` therefore changes its
state under one lock and remembers a version reported finished since the last "checking"; found after that, it is `Ready` at once.
Two more late events change nothing any more (#123, the installer's #99): the checker opens and closes a turn in the log around each check, an
answer closes it too, and a "checking" handled after that is only taken to say that the channel was asked. After an error the first progress
tick is only remembered; a second one with another percent brings "Downloading" back.

**After a channel switch an answer counts only once "checking" came since the switch** (#116, the installer's PR #85): a check given up on
after 90 s runs on in electron-updater, which hands it to the next check without a "checking". Its answer is the old channel's; it ends the
waiting check's turn and nothing more. The page then says "Not checked yet.": a switch drops the old channel's result. An
error counts by the same rule (#123): before the first "checking" since the switch it only gets a line, and Studio's log its warning.
Known and left, as in the installer: a download of the old channel that dies after the new channel's "checking" was handled still shows as this
channel's failure until the next check (the event does not say what failed, and refusing it would lose this channel's own failures); offline, right
after a switch, the check's own error can overtake its "checking", and the page then says "Not checked yet." too; two late progress ticks with
different percents after a download's failure bring "Downloading" back.

Rules: no update deadlock (a check never blocks startup or the page), no downgrade.

## Licences

Goal: only open-source software that is free for commercial use. `docs/third-party-licenses.md` has
the details.
- `PACKAGE-INVENTORY.md` lists every package (NuGet of all projects, npm in app.asar, and the
  hand-written entries for Electron, the runtime, the setup program and the build tools).
- `Scripts/Generate-ThirdPartyNotices.ps1 -Check` fails on any licence outside
  `Scripts/license-data/allowed-licenses.json`.
- A licence URL may be mapped in `license-urls.json` when it serves an allowed licence.
- **Any exception (`exceptions.json`) is the owner's decision: stop and ask.**
- **ONNX Runtime** (#82) is allowed as the plain package `Microsoft.ML.OnnxRuntime` alone, with the owner's exception for Eigen, which its notices name.
  There is none for Intel MKL: 1.32.0 names it no more, and a version that names it again is a new question for the owner. DirectML or any other provider is not covered. The gate does not read the package's
  `ThirdPartyNotices.txt`: read what changed in it at every update.
- Dependabot PRs get their inventory regenerated and committed by `dependabot-inventory.yml` (#16);
  an Electron.NET update still needs `-RefreshNpm` and an on-screen check by hand.

## Rules that must not be broken

- `ElectronPackageId` (`diffusion-nexus-studio`) is the NSIS appId. It never changes after the first
  release, or every installed copy loses its update path.
- Versions are plain X.Y.Z; Preview is the GitHub pre-release flag.
- The repo must stay public: installed apps read its releases without signing in.
- `gh` account for this repo: `Into-The-Latent`. This repo's git credential helper is `gh auth git-credential`.
