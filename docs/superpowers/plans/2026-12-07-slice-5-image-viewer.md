# Slice 5: One Image Viewer, Docked or Undocked, Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build one image viewer that a double-click on any picture grid opens. It opens docked over the
page, can be undocked into its own Electron window, and follows the grid both ways. Its panels come from
what a picture can do.

**Architecture:**
- **The session:** a `ViewerSession` (plain C#, one lock) holds the visible items and the current one. The
  docked overlay and the undocked window both draw it with one `ImageViewer` component.
- **The link:** a `ViewerLink<TItem>`, owned by the component that owns the grid, keeps the grid's
  `SelectionModel` and the session in step. It also handles dock and undock through `DockedViewerHost`
  (scoped) and `IViewerWindowHost` (Electron).
- **Item changes:** `SelectionModel` gains an `ItemsChanged` event, so the link sees list changes.

**Tech Stack:** .NET 10, Blazor Server, ElectronNET.Core 0.5.2, xUnit 2.9.3, bunit 2.8.6, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-07-image-viewer-design.md` (approved 2026-12-07).
Issue `Into-The-Latent/DiffusionNexus.Studio#14`. Branch `feature/image-viewer` (exists, holds the spec).

## Global Constraints

- **Repo and commands:** repo root `E:\Repos\DiffusionNexus.Studio`.
  - Build: `dotnet build DiffusionNexus.Studio.slnx`, 0 warnings.
  - Tests: `dotnet test DiffusionNexus.Studio.slnx --no-build`.
- **No new packages and no new JavaScript.** `shell.js` only gains "Ctrl K does nothing while a docked viewer
  is open", and that is done in C# (`MainLayout.OpenSearch`), not in JS.
- **Where things live:**
  - the real viewer parts: `Services/Viewer/` (namespace `DiffusionNexus.Studio.Electron.Services.Viewer`)
    and `Components/Viewer/`;
  - mock code stays in the mock folders.
- **Items are compared by reference**, as in `SelectionModel`.
- **Visible text:**
  - "Nothing to show in SFW mode";
  - "{title} is hidden by SFW mode";
  - "This viewer is closed";
  - the buttons "⧉ Undock" and "⧉ Dock";
  - the counter "{i} / {n}";
  - the window title "DiffusionNexus Studio · Viewer".
- **Keys:**

  | Key | Action |
  |---|---|
  | ← → | previous / next (stop at the ends) |
  | Home / End | first / last |
  | Esc | close when docked, dock when undocked |
  | `+` / `-` | one zoom step |
  | `0` | fit |
  | `1` / `2` / `3` | Ready / Trash / None, only for `IRateableItem` |
  | `s` / `S` | favourite, only for `IFavoriteItem` |

  The caption textarea stops key propagation.
- **Zoom:**
  - steps `[1, 1.5, 2, 3, 4]` relative to Fit;
  - Ctrl+wheel steps; a double-click on the picture toggles 1 ↔ 2;
  - zoom resets on a new current item;
  - the stage is a CSS size container; the picture's width is
    `calc({z} * min(100cqw, 100cqh * {ratio}))` with `aspect-ratio: {ratio}`;
  - the stage scrolls (`overflow: auto`).
- **The undocked window:** 1100 × 800, minimum 700 × 500, title-bar overlay as the main window.
- **While a docked viewer is open:**
  - the header's `.center`, `.search-box` and `.burger` take no clicks and look disabled (CSS class
    `viewer-open` on `.app`);
  - `OpenSearch` does nothing;
  - the SFW pill and `ToggleContentMode` work.
- **A different list closes the viewer:** another dataset version or step, which happens because the link
  lives in the keyed `ImagesStep`.
- **Pushing and UI testing:**
  - Run `gh auth switch --user Into-The-Latent` before every push.
  - UI runs on the BenQ, and captures are of the own windows only.
  - Back up and restore `settings.json` around app runs.

## Review Focus

1. **The undocked window's own ✕ while the page is still open:** the session closes, the grid stays
   usable, and a later grid click throws nothing. Tested in Task 5.
2. **← → in the undocked window** (another Blazor session's thread) changes the grid's selection only
   through the page's dispatcher, never directly on a foreign thread. Tested in Task 5 with a recording
   dispatcher.
3. **The Gallery switches to SFW while the docked viewer shows an NSFW picture:** the viewer moves on and
   shows "{title} is hidden by SFW mode", and the grid selects the new picture. Tested in Task 5.
4. **Ctrl K while the docked viewer is open** opens nothing. Tested in Task 3.
5. **Another dataset version picked while the viewer is open** closes the viewer and its window. Tested in
   Task 5.

---

### Task 1: Viewer items, `ViewerSession`, `ViewerSessions`, `SelectionModel.ItemsChanged`

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Services/Viewer/`:
  - `ViewerItems.cs`: `IViewerItem`, `ViewerPicture`, `ICaptionedItem`, `IGenerationInfoItem`,
    `GenerationInfo`, `IRateableItem`, `IFavoriteItem`;
  - `ViewerSession.cs`;
  - `ViewerSessions.cs`.
- Modify: `src/DiffusionNexus.Studio.Core/Selection/SelectionModel.cs` (`ItemsChanged`).
- Modify: `Services/HostServiceCollectionExtensions.cs` (`AddSingleton<ViewerSessions>()`).
- Test:
  - `tests/DiffusionNexus.Studio.Electron.Tests/Services/Viewer/ViewerSessionTests.cs`;
  - additions to `tests/DiffusionNexus.Studio.Core.Tests/Selection/SelectionModelTests.cs`.

**Interfaces:**
- Produces the item types (as in the spec):
  - `IViewerItem { string Key; string Title; double AspectRatio; ViewerPicture Picture; }`
  - `record ViewerPicture(string? Url, int? PlaceholderHue)`
  - `ICaptionedItem { string Caption { get; set; } }`
  - `IGenerationInfoItem { GenerationInfo Info { get; } }`
  - `record GenerationInfo(string Prompt, string? NegativePrompt, string? Model, IReadOnlyList<string> Loras, long? Seed, int? Width, int? Height)`
  - `IRateableItem { ImageRating Rating { get; set; } }`
  - `IFavoriteItem { bool Favorite { get; set; } }`
  - `enum ViewerPlacement { Docked, Undocked }`
- Produces `ViewerSession`:
  - **Constructor:** `ViewerSession(IReadOnlyList<IViewerItem> items, IViewerItem current, IReadOnlyList<Destination> destinations)`.
  - **Members:**
    - `Guid Id`, `IReadOnlyList<IViewerItem> Items`;
    - `int Index` (-1 when empty), `IViewerItem? Current`;
    - `IReadOnlyList<Destination> Destinations`;
    - `ViewerPlacement Placement { get; set; }`;
    - `string? HiddenNote`, `bool IsClosed`.
  - **Methods:**
    - `bool Show(IViewerItem item)`: false when the item is not in `Items`; clears the note;
    - `void Next()`, `void Previous()`, `void First()`, `void Last()`;
    - `void SetItems(IReadOnlyList<IViewerItem> items)`: when `Current` is gone, the new current is
      `items[Math.Min(oldIndex, items.Count - 1)]` and the note reads "{old title} is hidden by SFW mode";
      an empty list gives `Current = null`; the list is copied;
    - `void RequestSend(Destination d)` raises `SendRequested(d, Current!)` when there is a current item;
    - `void RequestDock()`, `void RequestUndock()`, `void NotifyEdited(IViewerItem item)`;
    - `void Close()`: idempotent; raises `Closed` once.
  - **Events:** `Action? Changed`, `Action<Destination, IViewerItem>? SendRequested`, `Action? DockRequested`,
    `Action? UndockRequested`, `Action<IViewerItem>? ItemEdited`, `Action? Closed`.
  - **Locking and no-ops:** every mutation runs under one `lock`, and events are raised after the lock is
    released. After `Close()`, every mutation is ignored.
- Produces `ViewerSessions` (singleton):
  - `ViewerSession Create(IReadOnlyList<IViewerItem> items, IViewerItem current, IReadOnlyList<Destination> destinations)`
    registers the session and removes it on its `Closed`;
  - `ViewerSession? Find(Guid id)`.
- Produces `SelectionModel<T>.ItemsChanged` (`event Action?`), raised by `SetItems` when the item sequence
  differs from the previous one (different length, or any position not equal under the comparer).

- [ ] **Step 1: Write the failing tests**
  - **`ViewerSessionTests`** (items `a`–`e`, a small test record implementing `IViewerItem`):
    - `Starts_on_the_given_item`.
    - `Next_and_previous_stop_at_the_ends`.
    - `First_and_last`.
    - `Show_moves_and_clears_the_note`: false for a foreign item.
    - `SetItems_keeps_the_current_when_still_visible`: the index is recomputed and there is no note.
    - `SetItems_replaces_a_hidden_current_and_says_so`: current `c` (index 2), then `SetItems([a,b,d,e])`
      → current `d`, note "c is hidden by SFW mode".
    - `SetItems_at_the_end_takes_the_last`: current `e`, `SetItems([a,b])` → `b`.
    - `SetItems_empty_leaves_nothing_current`: `Current` is null and `Index` is -1.
    - `Changed_on_every_move_and_not_on_a_no_op`: `Next` at the end raises nothing.
    - `RequestSend_raises_with_the_current_item`.
    - `Close_raises_closed_once_and_ignores_later_calls`: `Next` after `Close` changes nothing and raises
      nothing.
    - `Parallel_moves_and_set_items_do_not_throw`: 2 tasks × 1000 iterations of
      `Next`/`Previous`/`SetItems`.
  - **`ViewerSessionsTests`:** `Create_registers_and_close_removes`; `Find_unknown_is_null`.
  - **Core:**
    - `ItemsChanged_only_when_the_sequence_changes`: same instances in a new array → no event; one item
      removed → the event; the order changed → the event.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the types, the session, the registry, `ItemsChanged`, and the DI line**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then the full test run.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the viewer session -- visible items, current picture, requests; SelectionModel.ItemsChanged (#14)`

### Task 2: `ImageViewer` and its panels

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Components/Viewer/`:
  - `ImageViewer.razor`;
  - `CaptionPanel.razor`;
  - `GenerationPanel.razor`.
- Modify:
  - `Components/_Imports.razor`: add `@using DiffusionNexus.Studio.Electron.Components.Viewer` and
    `@using DiffusionNexus.Studio.Electron.Services.Viewer`;
  - `wwwroot/app.css`: an "Image viewer" section in the shell part.
- Test: `tests/.../Components/Viewer/ImageViewerTests.cs`

**Interfaces:**
- Consumes:
  - `ViewerSession`, the capability interfaces (Task 1);
  - `RatingBar`, `FavoriteToggle`, `DestinationMenu` (slice 4).
- Produces:
  - **`ImageViewer` parameters:**
    - `[EditorRequired] ViewerSession Session`;
    - `bool Undocked`;
    - `bool CanUndock` (false hides "⧉ Undock").
  - **What it renders:**
    - `div.viewer` (`tabindex="0"`, `@onkeydown`, focused after the first render and after each item
      change);
    - `div.viewer-top`, holding:
      - `button.viewer-close` "✕", which calls `Session.Close()`;
      - `span.viewer-title`;
      - `span.viewer-count` "{Index+1} / {Items.Count}";
      - `button.viewer-undock` "⧉ Undock", or `button.viewer-dock` "⧉ Dock" when `Undocked`;
      - `span.viewer-note` (the `HiddenNote`);
    - `div.viewer-stage` (container, scrollable), holding `div.viewer-pic` (inline style with the zoom width,
      the aspect ratio and the hue gradient), `button.viewer-prev` ‹ and `button.viewer-next` ›;
    - `div.viewer-side`: `CaptionPanel` when the item is an `ICaptionedItem`; `GenerationPanel` when it is an
      `IGenerationInfoItem`;
    - `div.viewer-bar`: `RatingBar` when it is an `IRateableItem`; `FavoriteToggle` when it is an
      `IFavoriteItem`; `DestinationMenu` "Send To…" over `Session.Destinations` with `Count = 1`.
  - **Rating, favourite and caption edits** set the item's property and call `Session.NotifyEdited(item)`.
  - **When `Current` is null:** `p.viewer-empty` "Nothing to show in SFW mode".
  - **`CaptionPanel`:** a textarea `.viewer-caption` (`@onchange` saves; `@onkeydown:stopPropagation`).
  - **`GenerationPanel`:**
    - rows `[data-gen='prompt']`, `negative`, `model`, `loras`, `seed`, `size`; a row with no value is left
      out;
    - prompt, negative prompt and seed get a `button.copy`, which calls `IClipboard.SetTextAsync(text)`.
  - **`IClipboard`** (`Services/Viewer/IClipboard.cs`):
    - `ElectronClipboard` uses `Electron.Clipboard.WriteText` when `HybridSupport.IsElectronActive`;
      otherwise `NullClipboard` does nothing;
    - no JavaScript; registered as a singleton in `AddStudioHostServices`, and its type is added to
      `DependencyInjectionTests.PageServices`.

- [ ] **Step 1: Write the failing tests** (sessions built from small test items with chosen capabilities)
  - **Panels by capability:**
    - `Captioned_item_shows_caption_and_rating_not_generation`: an item implementing `ICaptionedItem` and
      `IRateableItem` gives `.viewer-caption` and `.rate-ready`, and no `[data-gen]`.
    - `Generation_item_shows_info_and_favourite_not_caption`: `[data-gen='prompt']` holds the prompt,
      `.fav-toggle` is there, and there is no `.viewer-caption`.
  - **Counter and keys:**
    - `Counter_and_arrows`: "3 / 5"; ArrowRight → "4 / 5"; End → "5 / 5"; ArrowRight at the end stays
      "5 / 5".
    - `Rating_keys_only_for_rateable_items`:
      - "1" on a rateable item sets `Ready`, and `ItemEdited` was raised;
      - on a non-rateable item, "1" does nothing.
    - `S_toggles_favourite`.
    - `Escape_closes_when_docked_and_docks_when_undocked`: `Closed`, respectively `DockRequested`, raised.
  - **Zoom:**
    - `Zoom_steps_and_resets_on_a_new_picture`: "+" makes the style contain `calc(1.5 *`; "0" gives
      `calc(1 *`; after "+" then ArrowRight, `calc(1 *`.
    - `Ctrl_wheel_zooms_plain_wheel_does_not`: `WheelEventArgs { DeltaY = -100, CtrlKey = true }` → 1.5;
      without Ctrl → still 1.
    - `Double_click_toggles_fit_and_2x`.
  - **The rest:**
    - `Undock_button_only_when_available`.
    - `Empty_session_says_nothing_to_show`.
    - `Note_is_shown`.
    - `Send_to_raises_the_request_with_the_current_item`.
    - `Caption_edit_saves_and_reports_it`.
    - `Copy_puts_the_prompt_on_the_clipboard`: a fake `IClipboard` records the prompt.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the component, the panels and the CSS**
  - The component subscribes to `Session.Changed` with `InvokeAsync(StateHasChanged)` and disposes.

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then the Electron tests.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: ImageViewer -- picture, zoom, keys, panels by capability (#14)`

### Task 3: Docked: `DockedViewerHost` and the overlay in `MainLayout`

**Files:**
- Create: `Services/Viewer/DockedViewerHost.cs` (scoped).
- Modify:
  - `Components/Layout/MainLayout.razor`:
    - inject the host;
    - render `<div class="viewer-overlay" role="dialog" aria-modal="true"><ImageViewer Session=… CanUndock=… /></div>`
      after `div.body` while a docked session is open;
    - add class `viewer-open` on `.app`;
    - `OpenSearch` returns without opening while it is open;
    - subscribe to `Changed`;
  - `Services/HostServiceCollectionExtensions.cs`: `AddScoped<DockedViewerHost>()`;
  - `wwwroot/app.css`: the overlay (fixed, `top: 38px`, left 0, right 0, bottom 22px, `z-index: 35`) and the
    `.app.viewer-open` rules.
  - Tests: `ShellTests` registers `DockedViewerHost`; `DependencyInjectionTests` adds
    `typeof(DockedViewerHost)` to `PageServices` and resolves it in a scope.
- Test: additions to `tests/.../Components/ShellTests.cs`.

**Interfaces:**
- Consumes: `ViewerSession`, `ImageViewer`.
- Produces `DockedViewerHost`:
  - `ViewerSession? Session`, `void Open(ViewerSession s)`, `void Close()`, `event Action? Changed`;
  - `Open` sets `Placement = Docked`, and replaces and closes a different open session;
  - the host closes itself when its session raises `Closed`.

- [ ] **Step 1: Write the failing tests** (`ShellTests`)
  - `Docked_viewer_covers_the_page_and_closes`:
    - `host.Open(session)` → `.viewer-overlay [role]` and `.app.viewer-open`;
    - click `.viewer-close` → the overlay is gone and `session.IsClosed` is true.
  - `Ctrl_K_does_nothing_while_the_viewer_is_open` (Review Focus 4): with a session open, `OpenSearch()` → no
    `.palette`.
  - `Content_mode_still_toggles_while_the_viewer_is_open`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the host, the overlay, the CSS and the DI line**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then the tests.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the docked viewer -- an overlay over page and sidebar, header app controls only (#14)`

### Task 4: Undocked: the window host, `/viewer/{id}`, `ViewerLayout`

**Files:**
- Create in `Services/Viewer/`:
  - `IViewerWindowHost.cs`: the interface plus `NullViewerWindowHost`;
  - `ElectronViewerWindowHost.cs`.
- Create in `Components/Viewer/`: `ViewerLayout.razor`, `ViewerPage.razor` (`@page "/viewer/{Id:guid}"`,
  `@layout ViewerLayout`).
- Modify:
  - `Services/MainWindowOptions.cs`: `public static BrowserWindowOptions ForViewer()` (1100 × 800, minimum
    700 × 500, the title, the same overlay, `Show = false`);
  - `Services/HostServiceCollectionExtensions.cs`: register `IViewerWindowHost` as a singleton;
    `ElectronViewerWindowHost` when `HybridSupport.IsElectronActive`, otherwise `NullViewerWindowHost`;
  - `tests/.../DependencyInjectionTests.cs`: add `typeof(IViewerWindowHost)`.
- Test: `tests/.../Components/Viewer/ViewerPageTests.cs`; `MainWindowOptionsTests` gains a `ForViewer` test.

**Interfaces:**
- Produces the window host:

  ```csharp
  public interface IViewerWindowHost
  {
      bool IsAvailable { get; }
      Task OpenAsync(ViewerSession session);    // the window shows /viewer/{session.Id}
      Task CloseAsync(ViewerSession session);   // closes the window without closing the session (docking)
  }
  ```

- **`ElectronViewerWindowHost`:**
  - keeps one window per session id;
  - **window ✕:** on the window's `OnClosed`, unless `CloseAsync` closed it, calls `session.Close()`;
  - **session closed:** on the session's `Closed`, closes its window;
  - **the URL:** the app's own address (`IServer`'s `IServerAddressesFeature`, the first `http` address)
    plus `/viewer/{id}`;
  - **verify on screen:** that Electron loads it; if Electron.NET prefixes relative URLs itself, use the
    relative path instead and ledger it.
- **`ViewerLayout`:**
  - `header.bar` (38 px, drag), holding `span.name` "DiffusionNexus Studio · Viewer", `ContentModeSwitch`
    and the caption space;
  - `main.viewer-window` with `@Body`.
- **`ViewerPage`:**
  - finds the session in `ViewerSessions`;
  - renders `<ImageViewer Session=… Undocked="true" />`, or `p.viewer-gone` "This viewer is closed" when
    the session is unknown or closed;
  - subscribes to `Closed`.

- [ ] **Step 1: Write the failing tests**
  - `Viewer_page_shows_the_session_undocked`: the session is registered in `ViewerSessions` →
    `button.viewer-dock` is there.
  - `Unknown_viewer_says_it_is_closed`.
  - `Viewer_page_follows_a_closed_session`: close the session → "This viewer is closed".
  - `ForViewer_window_options`: the title, the size, the minimum size, the overlay height 38.
  - `Null_host_is_unavailable_and_does_nothing`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the host, the layout, the page and the window options**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then the tests.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the undocked viewer -- its own Electron window on /viewer/{id} (#14)`

### Task 5: `ViewerLink<TItem>` and the two pages

**Files:**
- Create: `Services/Viewer/ViewerLink.cs`.
- Modify:
  - `Mockups/MockDatasetStore.cs`: `MockImage : IViewerItem, ICaptionedItem, IRateableItem` (`Key`/`Title` =
    `Name`, `AspectRatio` 1.0, `Picture` = `new(null, Hue)`);
  - `Mockups/MockGalleryStore.cs`: `MockGalleryImage : IViewerItem, IGenerationInfoItem, IFavoriteItem`, with a
    seeded `GenerationInfo` (prompt from the image; model `"Qwen-Image 2512"` or `"Flux.2 Dev"` alternating;
    LoRAs `["CyberCity v2 (0.8)"]` on every third image; seed `48213 + i`; size from the aspect ratio at
    1328 px long side);
  - `Components/Mockups/ImagesStep.razor` and `GalleryPage.razor`:
    - create a `ViewerLink` in `OnInitialized` (the page's `InvokeAsync` as the dispatcher);
    - `OnOpen` → `link.Open(item)`;
    - handle `SendRequested` like the bar's Send To;
    - `Edited` re-renders;
    - dispose the link.
- Test: `tests/.../Services/Viewer/ViewerLinkTests.cs` and additions to `DatasetPageTests`/`GalleryPageTests`.

**Interfaces:**
- Consumes: Tasks 1–4.
- Produces:

  ```csharp
  public sealed class ViewerLink<TItem> : IDisposable where TItem : class, IViewerItem
  {
      public ViewerLink(SelectionModel<TItem> selection, ViewerSessions sessions, DockedViewerHost docked,
                        IViewerWindowHost windows, IReadOnlyList<Destination> destinations,
                        Func<Action, Task> dispatch);
      public ViewerSession? Session { get; }
      public void Open(TItem item);                       // a session on selection.Items at item, docked; selects item
      public event Action<Destination, TItem>? SendRequested;
      public event Action<TItem>? Edited;
      public void Dispose();                              // closes the session
  }
  ```

- **Rules:**
  - **viewer → grid:** `Session.Changed` → through `dispatch`: when `Current` is not the sole selected item,
    `selection.Click(current)`.
  - **grid → viewer:** `selection.Changed` with `Count == 1` while open → `Session.Show(selected)`.
  - **list changes:** `selection.ItemsChanged` → `Session.SetItems(selection.Items)`.
  - **undock:** `UndockRequested` → `windows.OpenAsync`, `Placement = Undocked`, `docked.Close()` *without*
    closing the session.
  - **dock:** `DockRequested` → `windows.CloseAsync`, `docked.Open(session)`.
  - **close:** `Closed` → drop the session and unsubscribe.
  - **thread marshalling:** every handler that touches the selection or the docked host runs through
    `dispatch`.
  - **opening while a session is open** shows the item in that session (one viewer per list).

- [ ] **Step 1: Write the failing tests**
  - **`ViewerLinkTests`** (real `SelectionModel<TestItem>`, `DockedViewerHost`, `ViewerSessions`, a fake
    `IViewerWindowHost`, and a dispatcher that records calls and runs them):
    - `Open_shows_the_item_docked_and_selects_it`.
    - `Next_in_the_viewer_selects_the_next_tile`.
    - `Grid_click_while_open_shows_that_picture`.
    - `Several_selected_keep_the_viewer_where_it_is`.
    - `Hidden_items_follow_into_the_viewer`: `selection.SetItems` without the current item → the session
      moves on with the note, and the selection now holds the new current item.
    - `Undock_opens_a_window_and_frees_the_main_window`: the fake host recorded `OpenAsync`,
      `docked.Session` is null, `session.IsClosed` is false.
    - `Dock_closes_the_window_and_reopens_docked`.
    - `Window_close_ends_the_session_and_the_grid_stays_usable` (Review Focus 1): the fake host simulates
      the window ✕ (`session.Close()`); a grid click after that throws nothing and `link.Session` is null.
    - `Viewer_moves_go_through_the_dispatcher` (Review Focus 2): `session.Next()` → the recording dispatcher
      saw the call before the selection changed.
    - `Dispose_closes_the_session`.
    - `Opening_twice_reuses_the_session`.
  - **`GalleryPageTests`:**
    - `Double_click_opens_the_docked_viewer_with_generation_info`: render the gallery inside a host with
      `DockedViewerHost` + an overlay test host (`ImageViewer` for `docked.Session`) → `[data-gen='prompt']`
      present. Update the old `Double_click_says_the_viewer_comes_later` into this.
    - `Sfw_switch_moves_the_open_viewer_off_an_nsfw_picture` (Review Focus 3).
  - **`DatasetPageTests`:**
    - `Rating_in_the_viewer_marks_the_tile`.
    - `Another_version_closes_the_viewer` (Review Focus 5): the session is closed and `docked.Session` is null.
  - **Shared fixture:** `DockedViewerHost`, `ViewerSessions` and a fake `IViewerWindowHost` are registered in
    `DatasetPageTests`, `GalleryPageTests` and `MockPagesTests`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors or FAIL.

- [ ] **Step 3: Implement the link, the mock item interfaces, the gallery generation data, and the page
  wiring**

- [ ] **Step 4: Run the full suite and check it passes**
  - Run: build, then the full test run.
  - Expected: all pass, with 0 warnings.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: ViewerLink -- grid and viewer follow each other; the dataset and Gallery open the viewer (#14)`

### Task 6: Docs, on-screen check, review, PR

- [ ] **Step 1: Update `CLAUDE.md`**
  - Add a "Viewer" bullet under "The shell":
    - every `SelectableGrid` of pictures opens `ImageViewer` through `ViewerLink`;
    - panels come from the `IViewerItem` capabilities;
    - docked by default, undocked through `IViewerWindowHost`;
    - a different list closes it.
  - Commit and push.

- [ ] **Step 2: Run the full verification**
  - Run: build, tests, the licence gate, and the script tests.
  - Expected: all green.

- [ ] **Step 3: On screen** (BenQ, own windows only)
  - Back up `settings.json` and start the app.
  - **Gallery: open the viewer.** UI Automation cannot double-click, so post `WM_LBUTTONDOWN`,
    `WM_LBUTTONUP`, `WM_LBUTTONDBLCLK` and `WM_LBUTTONUP` with `PostMessage` to the test window's
    `Chrome_RenderWidgetHostHWND` child.
    - Use the tile's centre in that child's client coordinates, from the UIA `BoundingRectangle`.
    - This targets only the test window and moves no cursor.
    - If the viewer does not open, ledger it and capture the rest.
  - Capture the docked viewer.
  - **Undock:** capture both windows (find the viewer window by the same exe path and its title), click a
    grid tile in the main window through UIA, and capture the viewer following it.
  - **Dataset:** capture the docked viewer with caption and rating.
  - Close both windows with WM_CLOSE and restore `settings.json`.

- [ ] **Step 4: Run the final review, fix, open the PR**
  - The final review is a fresh Opus reviewer at high effort; fix confirmed findings test-first.
  - Open the PR:

    ```bash
    gh pr create --base main --head feature/image-viewer --title "One image viewer, docked or undocked (#14)"
    ```

  - Send the screenshots; run up to two more review rounds; do not merge without the owner's go.
