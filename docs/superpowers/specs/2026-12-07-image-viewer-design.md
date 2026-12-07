# DiffusionNexus Studio, slice 5: one image viewer, docked or undocked

Date: 2026-12-07. Status: draft, for the owner's approval.

## Intent

The old app already shares one viewer dialog between the Gallery and the dataset grid, with parts switched
on per context. Ratings, for example, show only for datasets. Studio makes that a proper reusable part. Decided
with the owner on 2026-12-07 (drawing `components-v1.html` in the git-ignored brainstorm folder):

- **One viewer** for every picture list: Gallery and dataset images now; LoRA sample pictures and
  workflow results later. **A double-click on a tile opens it.**
- **A frame:**
  - the picture;
  - ← → through the **visible** pictures of the list, with a counter "14 / 48";
  - zoom and close.
- **Panels and tools beside and under the picture:**
  - **from the dataset:** the editable caption, plus Ready / Trash / Clear rating;
  - **from the Gallery:** prompt, model, LoRAs and seed, plus the favourite star;
  - "Send To…" in both.
- **The same reusable tools as in the grid.** In the grid they act on the selection; in the viewer they act on
  the picture on screen.
- **Docked by default:** it opens inside Studio's window, over the page and the sidebar. The header stays, with
  the SFW pill and the Windows buttons. Esc or ✕ closes it.
- **It can be undocked** into a window of its own (a second monitor).
- **Undocked, it follows the grid** (owner's choice A):
  - a click on a picture in the grid shows that picture in the viewer;
  - ← → in the viewer moves the grid's selection along;
  - grid and viewer always show the same picture.

## Goals

- **One viewer component** used docked and undocked, and by both modules, with no viewer code in the modules
  beyond describing their pictures.
- **Panels appear by what a picture can do,** not by which module opened it. A future module gets the right
  panels by implementing the same small interfaces.
- **The SFW rule holds,** docked and undocked:
  - ← → never lands on a hidden picture;
  - a picture that becomes hidden while shown is replaced, and the viewer says so;
  - a switch in the main window applies to the undocked window at once.
- **Grid and viewer never disagree:** opening, ← → and clicks in the grid keep both on the same picture. After
  the viewer closes, the last picture shown is the grid's selection.

## Non-goals (this slice)

- **No real picture files.** The mock pictures are coloured gradients in their proportions, as in the grid.
- **No LoRA samples, no workflow results** (they come with their modules).
- **No editing beyond** caption, rating and favourite: no crop, no paint.
- **No delete in the viewer** (the grid's 🗑 stays a mock).
- **No remembered undocked window size or position.** It opens at a fixed size next to the main window.
- **No more than one viewer per list.** Opening again shows the same viewer.
- **No viewer for videos.**

## Anti-goals (a failure even if it technically works)

- **A hidden picture on screen** in either window: by ← →, after a mode switch, or through a stale undocked
  window.
- **Grid and viewer showing different pictures** while undocked.
- **A viewer that outlives its list:** an undocked window still showing pictures after the page that opened it
  is gone.
- **Panels or tools chosen by module name.** Capability decides.
- **Keys that fight the window.** Viewer keys only act while the viewer has focus. Electron's own zoom keys
  (Ctrl+= / Ctrl+-) are not reused.

## Approaches considered

- **A. One viewer session object (shared by both windows) plus one `ImageViewer` component that draws a
  session, docked in the layout or undocked on its own route (picked).**
  - A separate window is a separate Blazor session, so the module's markup can't travel there.
  - The session carries **data**: the visible items, the current one, and the destinations.
  - The viewer draws panels from interfaces the items implement.
  - Tools raise requests the owning page handles in its own session.
- **B. Panels as render fragments from the module** (the first drawing's "slots"). That works docked only: a
  fragment belongs to the page's session and can't render in another window. Ruled out once undocking was
  chosen.
- **C. An undocked window that mirrors the main window's screen.** Ruled out: it couldn't run on its own monitor
  at its own size.

## Decided

### What a picture can be (`Services/Viewer/`, real and kept)

- **`IViewerItem`** (every picture), with the members:
  - `string Key` (stable within the list);
  - `string Title` (file name);
  - `double AspectRatio`;
  - `ViewerPicture Picture`: a record `(string? Url, int? PlaceholderHue)`. Exactly one of the two is set; the
    mocks use the hue.
- **Optional capabilities**, each switching on one panel or tool:

  | Interface | Member | Switches on |
  |---|---|---|
  | `ICaptionedItem` | `string Caption { get; set; }` | the caption panel (editable, saved on blur) |
  | `IGenerationInfoItem` | `GenerationInfo Info { get; }` | the generation panel (read-only) |
  | `IRateableItem` | `ImageRating Rating { get; set; }` | the `RatingBar` (the grid's component) |
  | `IFavoriteItem` | `bool Favorite { get; set; }` | the `FavoriteToggle` (the grid's component) |

  - `GenerationInfo` is a record: `(string Prompt, string? NegativePrompt, string? Model,
    IReadOnlyList<string> Loras, long? Seed, int? Width, int? Height)`.
- **"Send To…"** appears when the session has destinations. It uses the grid's `DestinationMenu`, with a count
  of 1.
- **The mock items:**
  - `MockImage` implements `ICaptionedItem` and `IRateableItem`;
  - `MockGalleryImage` implements `IGenerationInfoItem` and `IFavoriteItem`;
  - the gallery store fills `GenerationInfo` with a mock model, LoRAs and a seed.

### The viewer session

- **`ViewerSession`**, one per open viewer:
  - `Guid Id`;
  - `IReadOnlyList<IViewerItem> Items`, the visible list in grid order;
  - `int Index`, and `IViewerItem? Current`;
  - `IReadOnlyList<Destination> Destinations`;
  - `ViewerPlacement Placement` (`Docked`, `Undocked`);
  - `string? HiddenNote`, e.g. "img_014.png is hidden by SFW mode".
- **Operations:**
  - `Show(item)`;
  - `Next()` and `Previous()`, which stop at the ends and do not wrap;
  - `SetItems(items)`:
    - when the current item is gone, it moves to the item that took its place (the same index, or the last)
      and sets `HiddenNote`;
    - when the list is empty, `Current` is null and the viewer says "Nothing to show in SFW mode";
  - `RequestSend(destination)`, `RequestUndock()`, `RequestDock()`, `Close()`.
- **Events:**
  - `Changed`: the current item, the list or the note changed. Both windows re-render.
  - `SendRequested(Destination, IViewerItem)`, `DockRequested`, `UndockRequested`, `Closed`. The owning page
    handles these in its own Blazor session (`InvokeAsync`).
  - Edits made through a panel (caption, rating, favourite) change the item itself, and the session raises
    `ItemEdited(item)` so the page's grid re-renders its badges.
- **`ViewerSessions`** (singleton registry):
  - `Create(items, current, destinations)`, `Find(id)`, `Remove(id)`;
  - a session is removed on `Close()`;
  - an unknown id on the undocked route shows "This viewer is closed" and closes its window.
- **Thread safety:** two Blazor sessions touch one session object. Every mutation and every event raise goes
  through one lock in the session. Subscribers marshal with `InvokeAsync`.

### `ImageViewer` (`Components/Viewer/`, real and kept)

- **It draws one session.** Parameters: `ViewerSession Session` and `bool Undocked`.
- **Layout:**
  - a top line: ✕, the title, the counter "14 / 48", "⧉ Undock" (docked) or "⧉ Dock" (undocked), and the
    `HiddenNote` when there is one;
  - the stage: the picture fitted, with zoom;
  - ‹ › at the stage's edges;
  - a right panel of 300 px with the info panels;
  - a bottom bar with the tools (rating, favourite, Send To…).
- **Zoom** (my call; there is no JavaScript and no pixel size yet):
  - steps relative to "Fit": 1×, 1.5×, 2×, 3×, 4×;
  - the picture's CSS width and height are set to that multiple of the fitted size, inside a stage with
    `overflow: auto`, so a zoomed picture gets ordinary scrollbars and the plain wheel pans;
  - **Ctrl+wheel** zooms, and a double-click on the picture toggles Fit ↔ 2×;
  - a true 100 % needs the picture's pixel size: `ViewerPicture` gains a pixel size when real files arrive;
  - zoom resets on every new picture.
- **Keys** (`tabindex="0"`, focused on open; they act only while the viewer has focus):

  | Key | Action |
  |---|---|
  | ← → | previous / next |
  | Home / End | first / last |
  | Esc | close (docked) or dock (undocked) |
  | `+` / `-` | zoom in / out (one step) |
  | `0` | fit |
  | `1` / `2` / `3` | Ready / Trash / Clear rating, when the item is rateable |
  | `S` | favourite, when the item can be a favourite |

  None of these are Electron's own zoom keys. While the caption box has focus, the viewer does not act on keys.
- **Panels:**
  - `CaptionPanel` (textarea; saved on change, as in the Captions step);
  - `GenerationPanel` (prompt, negative prompt, model, LoRAs, seed, size; read-only, each with a copy button).

### Docked

- **`DockedViewerHost`** (scoped, one per Blazor session) has `Open(ViewerSession)` and `Close()`.
- **`MainLayout`** renders `ImageViewer` in an overlay that covers the sidebar and the content (below the
  38 px header) while a session is open, with `role="dialog"` and `aria-modal="true"`.
- **While the docked viewer is open, only the app-wide controls in the header stay usable** (my call):
  - the SFW pill and the Windows buttons stay usable;
  - the page's own header controls (version menu, step switch, layout switch), the sidebar button and the
    search box are greyed out and take no clicks;
  - Ctrl K does nothing while the viewer is open;
  - the page's list can then change behind the viewer only through the SFW switch, which `SetItems`
    handles.
- **Closing** (✕ or Esc) ends the session.
- **The grid's selection** already follows; see "Following the grid".

### Undocked

- **"⧉ Undock":**
  - `IViewerWindowHost.OpenAsync(sessionId)` opens an Electron window on the route `/viewer/{id}`;
  - the session's `Placement` becomes `Undocked`;
  - the docked overlay closes.
- **The window:**
  - 1100 × 800, minimum 700 × 500;
  - title "DiffusionNexus Studio · Viewer";
  - the same title-bar overlay as the main window (`MainWindowOptions` gets a `ForViewer()` variant);
  - the route uses a minimal `ViewerLayout`: a 38 px draggable header with the title and the SFW pill, the
    viewer below; no sidebar.
- **"⧉ Dock" or Esc in the window** raises `DockRequested`. The owning page reopens the docked viewer on the same
  session, and the window closes.
- **Closing the window with its ✕** ends the session.
- **When the owning page goes away** (navigation, or the main window closes), the page's `Dispose` closes its
  session, and the window closes with it.
- **`IViewerWindowHost`** is the seam for tests:
  - `ElectronViewerWindowHost` uses `Electron.WindowManager.CreateWindowAsync(options, url)`;
  - the URL is the app's own local address plus `/viewer/{id}`;
  - outside Electron (`dotnet run` in a browser, tests) the host does nothing, and "⧉ Undock" is hidden
    (`IsAvailable == false`).

### Following the grid

- **The page owns the link** between its `SelectionModel` and its viewer session:
  - **open:** a double-click opens a session on the grid's visible list, at that item;
  - **viewer → grid:** when the session's current item changes, the page calls `Selection.Click(item)`, so the
    grid selects just that picture;
  - **grid → viewer:** when the grid's selection changes to exactly one item while a session is open, the page
    calls `Session.Show(item)`. With several selected, the viewer stays where it is.
  - **the same list re-filtered** (SFW in the Gallery, a filter): the page calls `Session.SetItems(visible)`
    whenever it gives the grid a new list.
  - **a different list** (another dataset version or step, and in the dataset an SFW switch that hides the
    open *version*): **the viewer closes** (my call). The link lives in the component that owns the grid
    (`ImagesStep`, which is keyed by version), so its `Dispose` ends the session, and an undocked window
    closes with it.
    - This keeps the anti-goal "a viewer never outlives its list" without carrying a viewer across
      versions.
- **One reusable piece does this, not each page:** a `ViewerLink<TItem>` helper (`Services/Viewer/`) wired
  once per page with the page's `SelectionModel` and a `ViewerSessions` / `DockedViewerHost` pair. Both
  mock pages use it.

### The SFW rule in the viewer

- **Pages already filter what they give the grid;** the link passes the same list to the session, so the
  session never holds a hidden item.
- **When a mode switch hides the current picture:**
  - the session moves to the item that took its place and shows "{title} is hidden by SFW mode";
  - the note clears when the user moves on;
  - an undocked window receives the change through the session's `Changed`.
- **The undocked window's header shows the SFW pill too.** It is the same switch (one app-wide mode); switching
  there hides pictures in the main window as well.

### Tests

- **Unit tests:**
  - `ViewerSession`: navigation stops at the ends, `Show`, `SetItems` replacing a hidden current (with the
    note), an empty list, the events, thread safety (parallel `Next` and `SetItems` without an exception);
  - `ViewerSessions`: create, find, remove on close.
- **bunit tests:**
  - `ImageViewer`:
    - panels by capability (a captioned item has a caption panel and no generation panel, and the other way
      round);
    - the keys, including that 1/2/3 are ignored for a non-rateable item;
    - zoom resets on a new picture;
    - the counter;
    - Undock shown only when the host is available;
    - "Nothing to show in SFW mode".
  - `DockedViewerHost` + `MainLayout`: the overlay appears and closes.
  - The `/viewer/{id}` route with an unknown id says "This viewer is closed".
  - `ViewerLink` through the mock pages:
    - a double-click opens at that picture;
    - → selects the next tile in the grid;
    - a grid click while open shows that picture;
    - an SFW switch with an NSFW picture open moves on and shows the note;
    - rating in the viewer puts the badge on the tile;
    - Send To from the viewer is handled by the page (mock note or Image Editor);
    - undock with a fake host opens `/viewer/{id}` and closes the overlay;
    - dock brings it back;
    - leaving the page closes the session.
- **On screen** (BenQ, own window only):
  - the docked viewer from the Gallery and from the dataset;
  - an undocked window next to the main window (both captured, each with PrintWindow), following a grid click.

### Delivery

- One issue and one PR from `feature/image-viewer`; up to three review rounds; no new packages.
- `CLAUDE.md` gets the rule: **every `SelectableGrid` of pictures opens `ImageViewer` through `ViewerLink`;
  panels come from `IViewerItem` capabilities; no module draws its own viewer.**
  - The Captions step's rows are not a grid and open no viewer in this slice (my call).

## Left to the builder

- **The exact look** of the viewer within the shell's colours, as in the drawing.
- **How the local address for `/viewer/{id}` is found.**
  - Use the server's own address feature, or Electron.NET's way of resolving a relative load URL.
  - Verify it in the running app.
- **Where the undocked window opens,** as long as it is not on top of the main window when there is room
  beside it.
- **The mock generation data** (model names, LoRAs, seeds).
