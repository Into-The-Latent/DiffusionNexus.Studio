# Slice 4: One Selection Model, One Grid, One Selection Bar, Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build one selection model (Core), one `SelectableGrid<TItem>` with the Grid and Showcase
layouts, and one `SelectionBar` with reusable tools. Use them in the dataset Images step and in a new
mock Gallery.

**Architecture:**
- **Selection:** `SelectionModel<T>` in Core holds the Explorer-style selection over the visible item
  list.
- **Grid:** `SelectableGrid<TItem>` in `Components/Grid/` turns clicks and keys into model calls,
  draws the checkbox and outline around a module-supplied tile template, and lays tiles out.
- **Bar:** `SelectionBar` is a fixed frame; the tools a module puts in it (`DestinationMenu`,
  `RatingBar`, `FavoriteToggle`) live beside it in `Components/Grid/`.

**Tech Stack:** .NET 10, Blazor Server (InteractiveServer + prerender), xUnit 2.9.3, bunit 2.8.6,
FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-07-shared-selection-design.md` (approved 2026-12-07).
Issue `Into-The-Latent/DiffusionNexus.Studio#12`. Branch `feature/shared-selection` (exists, holds the spec).

## Global Constraints

- **Repo and commands:** repo root `E:\Repos\DiffusionNexus.Studio`.
  - Build: `dotnet build DiffusionNexus.Studio.slnx`, 0 warnings.
  - Tests: `dotnet test DiffusionNexus.Studio.slnx --no-build`.
- **No new packages.**
- **No module handles selection clicks or keys itself;** every selectable list uses
  `SelectableGrid` + `SelectionModel` + `SelectionBar`.
- **Items given to a grid are already filtered** through `ContentRules`. Hidden items are never
  selected, counted, sent or rated.
- **The real grid and bar parts** live in `Components/Grid/` (namespace
  `DiffusionNexus.Studio.Electron.Components.Grid`). Mock code stays in `Components/Mockups/` and
  `Mockups/`.
- **Grid CSS:** goes in the shell part of `wwwroot/app.css`, under the class `.sgrid` (`.grid` is a
  mockup class).
- **JavaScript:** `shell.js` gains exactly one rule: Ctrl+A with its target inside `.sgrid` calls
  `preventDefault`. No other JavaScript.
- **Showcase:** rows of 180 px; each tile is `180 * aspect ratio` px wide; never cropped; a ragged
  right edge; CSS only.
- **Clicks:**
  - a click on empty grid space does nothing;
  - Shift+click replaces the selection with the range;
  - Ctrl+Shift+click adds the range.
- **Visible text:**
  - the count: "Nothing selected", "1 selected", "{n} selected";
  - "Select all {n}" (n = visible count), "Clear";
  - the menu buttons "Add To…" and "Send To…";
  - the rating buttons "Ready", "Trash", "Clear rating";
  - the favourite button "★ Favorite" / "★ Unfavorite".
- **Mock notes** use the existing `MockNotes`: "Mockup: this would …".
- **Pushing and UI testing:**
  - Run `gh auth switch --user Into-The-Latent` before every push.
  - UI runs on the BenQ, and captures are of the own window only.
  - Back up and restore `settings.json` around app runs.

## Review Focus

1. **The page re-renders with a new list instance holding the same items** (for example a mode
   toggle that hides nothing). The selection and the anchor must survive. Tested in Task 1.
2. **Shift+click after the anchor became hidden** (an SFW switch) behaves like a plain click, not
   like a range from a ghost. Tested in Task 1.
3. **Ctrl+A while typing in a caption textarea** (outside any grid) must still select the textarea's
   text, not the grid. The `shell.js` rule only fires inside `.sgrid`. Checked by reading in Task 2.
4. **"Send To… → Comparer" with one image selected** is disabled and its tooltip says why. **Image
   Editor with two selected** is disabled likewise. Tested in Task 3.
5. **The Gallery switches to SFW while an NSFW picture is selected.** The count drops, the bar and
   "Select all {n}" update, and Send To acts only on what is left. Tested in Task 5.

---

### Task 1: Core: `SelectionModel<T>` and `ImageRating`

**Files:**
- Create in `src/DiffusionNexus.Studio.Core/Selection/`: `SelectionModel.cs`, `ImageRating.cs`.
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Selection/SelectionModelTests.cs`

**Interfaces:**
- Produces, in namespace `DiffusionNexus.Studio.Core.Selection`:
  - `ImageRating`:

    ```csharp
    public enum ImageRating { None, Ready, Trash }
    ```

  - `SelectionModel<T>`:

    ```csharp
    public sealed class SelectionModel<T>(IEqualityComparer<T>? comparer = null) where T : notnull
    {
        public IReadOnlyList<T> Items { get; }            // the visible items, in order
        public IReadOnlyCollection<T> Selected { get; }
        public IReadOnlyList<T> SelectedInOrder { get; }  // in Items order
        public int Count { get; }
        public T? Anchor { get; }
        public event Action? Changed;                     // only on a real change of Selected
        public bool IsSelected(T item);
        public void SetItems(IReadOnlyList<T> items);     // keeps order; drops selected items and the anchor not in items
        public void Click(T item);
        public void CtrlClick(T item);
        public void ShiftClick(T item);
        public void CtrlShiftClick(T item);
        public void Toggle(T item);                       // same as CtrlClick
        public void SelectAll();
        public void Clear();
    }
    ```

  - **Default comparer:** `ReferenceEqualityComparer` when `T` is a reference type; otherwise
    `EqualityComparer<T>.Default`.
  - **Items not in `Items`:** every operation on such an item is ignored, without throwing.

- [ ] **Step 1: Write the failing tests** (strings `a`–`f` as items)
  - `Click_selects_only_that_item_and_sets_the_anchor`.
  - `CtrlClick_toggles_and_moves_the_anchor`.
  - `ShiftClick_replaces_with_the_range_in_list_order`:
    - Click `b`, then ShiftClick `e` → `[b,c,d,e]`.
    - ShiftClick `a` → `[a,b]`. The anchor stays `b`.
  - `CtrlShiftClick_adds_the_range`: Click `a`, CtrlClick `d`, CtrlShiftClick `f` → `[a,d,e,f]`.
  - `ShiftClick_without_an_anchor_is_a_click`.
  - `ShiftClick_after_the_anchor_left_the_list_is_a_click` (Review Focus 2):
    - Click `b`;
    - `SetItems([a,c,d,e])`;
    - ShiftClick `d` → `[d]`, anchor `d`.
  - `SetItems_drops_hidden_items_and_keeps_the_rest`: select `b`, `d`; `SetItems([a,b,c])` gives
    `[b]`, and `Changed` is raised once.
  - `SetItems_with_the_same_items_keeps_selection_and_anchor` (Review Focus 1):
    - select `b`, `c`;
    - `SetItems(new[]{...same strings, new array})`;
    - the selection is unchanged and `Changed` is not raised.
  - `SelectAll_takes_every_visible_item_and_Clear_empties`.
  - `SelectedInOrder_follows_list_order_not_click_order`: CtrlClick `d`, then `a` → `[a,d]`.
  - `Changed_only_on_a_real_change`: Click `a` twice → 1 event; Clear on empty → 0 events.
  - `Items_not_in_the_list_are_ignored`: `Click("zz")` leaves the selection unchanged and does not
    throw.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: `dotnet build DiffusionNexus.Studio.slnx`
  - Expected: compile errors (the types don't exist yet).

- [ ] **Step 3: Implement `SelectionModel<T>` and `ImageRating`**
  - Back `Selected` with a `HashSet<T>` built from the comparer.
  - Compute ranges from the index lookup over `Items`.

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: one selection model for every list -- Explorer clicks, visible items only (#12)`

### Task 2: `SelectableGrid<TItem>` and `TileTool`

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Components/Grid/`:
  - `GridLayout.cs` (`public enum GridLayout { Grid, Showcase }`);
  - `SelectableGrid.razor` (`@typeparam TItem where TItem : notnull`);
  - `TileTool.razor`.
- Modify:
  - `Components/_Imports.razor`: add `@using DiffusionNexus.Studio.Electron.Components.Grid` and
    `@using DiffusionNexus.Studio.Core.Selection`.
  - `wwwroot/shell.js`: in the existing keydown handler, Ctrl/Meta+A whose `e.target.closest('.sgrid')`
    is not null calls `preventDefault()` and nothing else.
  - `wwwroot/app.css`: add a "Selectable grid" section in the shell part.
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Grid/SelectableGridTests.cs`

**Interfaces:**
- Consumes: `SelectionModel<T>` (Task 1).
- Produces the parameters of `SelectableGrid<TItem>`:
  - `[EditorRequired] IReadOnlyList<TItem> Items`
  - `[EditorRequired] SelectionModel<TItem> Selection`
  - `GridLayout Layout = GridLayout.Grid`
  - `[EditorRequired] RenderFragment<TItem> Tile`
  - `[EditorRequired] Func<TItem, string> Title`
  - `Func<TItem, double>? AspectRatio` (Showcase; null means 1.0)
  - `EventCallback<TItem> OnOpen`
  - `EventCallback OnCopy`
  - `RenderFragment? Leading`
- **What it renders:**
  - `div.sgrid.sgrid-grid` or `div.sgrid.sgrid-showcase`, with `role="listbox"`,
    `aria-multiselectable="true"`, `tabindex="0"` and `@onkeydown`;
  - optional `div.sgrid-leading` (no role, never selectable);
  - per item, a `div.sgrid-tile` (`@key=item`, `role="option"`, `aria-selected`, `aria-label=Title(item)`,
    class `sel` when selected, `@onclick`, `@ondblclick`) containing:
    - `span.sgrid-check` (`@onclick` → `Toggle`, `@onclick:stopPropagation`, plus `.on` when
      selected); it shows on hover, and always while `Selection.Count > 0` (CSS class `has-selection`
      on the grid);
    - `div.sgrid-body` with `Tile(item)`.
  - **Showcase:** each tile gets the inline style `width:{180*ratio}px;height:180px`.
- **Behaviour:**
  - `OnParametersSet` calls `Selection.SetItems(Items)`.
  - The grid subscribes to `Selection.Changed` for `StateHasChanged`, and unsubscribes on dispose and
    when the `Selection` parameter changes.
  - **A tile click:**

    | Keys held | Calls |
    |---|---|
    | none | `Click` |
    | `CtrlKey \|\| MetaKey` | `CtrlClick` |
    | `ShiftKey` | `ShiftClick` |
    | Ctrl and Shift | `CtrlShiftClick` |

    After the click, the grid focuses itself (`ElementReference.FocusAsync()`).
  - **Keys:** "a" with Ctrl → `SelectAll()`; "Escape" → `Clear()`; "c" with Ctrl and `Count > 0` →
    `OnCopy`.
  - **`TileTool`:** renders `<span class="tile-tool" @onclick:stopPropagation="true">@ChildContent</span>`.

- [ ] **Step 1: Write the failing tests**
  - Setup: render the grid with items `["a","b","c","d"]`, a tile template `@<span class="t">@x</span>`,
    and loose JSInterop.
  - **Clicks:**
    - `Click_selects_one_and_marks_it`: click tile 1 → `aria-selected="true"` and class `sel` only
      there.
    - `Ctrl_and_shift_clicks_follow_the_model`:
      - click 0;
      - Shift-click 2 (`new MouseEventArgs { ShiftKey = true }`) → 0–2 selected;
      - Ctrl-click 1 → 0 and 2 selected.
    - `Checkbox_toggles_without_clearing_others`: click 0, then click `.sgrid-check` of tile 2 → both
      selected.
    - `A_tile_tool_does_not_select`:
      - the template wraps a `<button class="tool">` in `TileTool`;
      - clicking `.tool` leaves the selection empty.
      - Note: bunit honours `stopPropagation` when the event bubbles. If it does not, assert that the
        handler on `.tool` ran and the tile's did not, through a counter on the model's `Changed`.
  - **Keys:**
    - `Ctrl_A_selects_all_and_Escape_clears`: KeyDown on `.sgrid` with
      `new KeyboardEventArgs { Key = "a", CtrlKey = true }`, then `Key = "Escape"`.
    - `Ctrl_C_with_a_selection_raises_OnCopy`: once with a selection; not raised when empty.
  - **Opening and the leading tile:**
    - `Double_click_opens_the_item`: `OnOpen` receives `"c"`.
    - `Leading_tile_is_not_selectable`: `.sgrid-leading` exists; clicking it changes nothing; the
      number of `.sgrid-tile` elements is 4.
  - **Layouts:**
    - `Switching_layout_keeps_the_selection`: select `b`, re-render with `Layout = Showcase` → `b` is
      still `.sel`, and the grid has `.sgrid-showcase`.
    - `Showcase_sizes_tiles_by_aspect_ratio`: with ratio 1.5, the tile style contains `width:270px` and
      `height:180px`.
  - **Visible items:** `New_items_drop_hidden_selection`: select `d`, re-render with
    `Items = ["a","b","c"]` → `Selection.Count == 0`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the grid, `TileTool`, the CSS and the `shell.js` rule**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: SelectableGrid -- one grid for every list, Grid and Showcase layouts (#12)`

### Task 3: `SelectionBar`, `DestinationMenu`, `RatingBar`, `FavoriteToggle`

**Files:**
- Create in `Components/Grid/`:
  - `SelectionBar.razor`, `DestinationMenu.razor`, `RatingBar.razor`, `FavoriteToggle.razor`;
  - `Destination.cs`, which holds both the record and the catalogue.
- Modify: `wwwroot/app.css` (bar styles beside the grid section).
- Test: `tests/.../Components/Grid/SelectionBarTests.cs`

**Interfaces:**
- Consumes: `ImageRating` (Task 1).
- Produces:
  - `Destination` (record):

    ```csharp
    public sealed record Destination(string Id, string Label, int MinItems = 1, int? MaxItems = null)
    {
        public bool Fits(int count);   // count >= MinItems && (MaxItems is null || count <= MaxItems)
        public string? WhyNot(int count, string noun);
        // count < MinItems:
        //   "Needs exactly 1 {noun}"       when Min == Max == 1
        //   "Needs at least {Min} {noun}s" otherwise
        // count > MaxItems:
        //   "Works on 1 {noun} at a time"  when Max == 1
        //   "Works on up to {Max} {noun}s" otherwise
        // null when it fits.
    }
    ```

  - The catalogue, `public static class Destinations`:

    | Member | Id | Label | Items |
    |---|---|---|---|
    | `Dataset` | `dataset` | Dataset | 1 or more |
    | `TrainingRun` | `training-run` | Training run | 1 or more |
    | `ImageEditor` | `image-editor` | Image Editor | exactly 1 (`1, 1`) |
    | `Comparer` | `comparer` | Comparer | 2 or more |
    | `BatchUpscale` | `batch-upscale` | Batch Upscale | 1 or more |
    | `BatchCrop` | `batch-crop` | Batch Crop | 1 or more |
    | `Captioning` | `captioning` | Captioning | 1 or more |

    Plus `public static IReadOnlyList<Destination> AddTo = [Dataset, TrainingRun]` and
    `SendTo = [ImageEditor, Comparer, BatchUpscale, BatchCrop, Captioning]`.
  - `SelectionBar`:
    - parameters: `int Count`, `int Total`, `EventCallback OnSelectAll`, `EventCallback OnClear`,
      `RenderFragment? ChildContent`;
    - renders `div.sbar` holding:
      - `span.sbar-count`, with class `muted` when 0;
      - `button.sbar-all` "Select all {Total}" (disabled when `Total == 0` or `Count == Total`);
      - `button.sbar-clear` "Clear" (disabled when 0);
      - `span.sbar-sep`;
      - `div.sbar-tools`.
  - `DestinationMenu`:
    - parameters: `string Label`, `IReadOnlyList<Destination> Destinations`, `int Count`,
      `string Noun = "image"`, `EventCallback<Destination> OnPick`;
    - renders `div.dest-wrap` holding:
      - `button.dest-btn` "{Label} ▾" (disabled when `Count == 0`);
      - when open: `div.dest-backdrop` and `div.dest-menu`, with one `button.dest-item` per
        destination (disabled when it doesn't fit, `title` = `WhyNot`);
    - picking closes the menu and raises `OnPick`.
  - `RatingBar`:
    - parameters: `bool Disabled`, `EventCallback<ImageRating> OnRate`;
    - buttons `button.rate-ready` "Ready" (`Ready`), `button.rate-trash` "Trash" (`Trash`) and
      `button.rate-clear` "Clear rating" (`None`).
  - `FavoriteToggle`:
    - parameters: `bool AllFavorite`, `bool Disabled`, `EventCallback OnToggle`;
    - renders `button.fav-toggle`, "★ Favorite" or "★ Unfavorite".

- [ ] **Step 1: Write the failing tests**
  - **`SelectionBar`:**
    - `Bar_frame_when_nothing_is_selected`: the count reads "Nothing selected" with class `muted`;
      "Select all 48" is enabled; "Clear" is disabled.
    - `Bar_counts_and_enables_clear`: Count 3 → "3 selected"; Count 1 → "1 selected".
    - `Select_all_disabled_when_everything_is_selected`.
  - **`DestinationMenu`:**
    - `Destination_menu_disables_what_does_not_fit` (Review Focus 4):
      - with Count 1, the Comparer item is disabled, titled "Needs at least 2 images";
      - with Count 2, the Image Editor item is disabled, titled "Works on 1 image at a time".
    - `Destination_menu_is_disabled_without_a_selection`.
    - `Picking_a_destination_raises_OnPick_and_closes`.
  - **`RatingBar`:** `Rating_buttons_raise_their_rating` → Ready, Trash, None.
  - **`FavoriteToggle`:** `Favorite_toggle_text_and_callback`.
  - **`Destination`:** `Destination_Fits_and_WhyNot_table`, a Theory over the min/max cases above.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the components, the catalogue and the CSS**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then the Electron tests.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the selection bar and its reusable tools -- Add/Send To, rating, favourite (#12)`

### Task 4: The dataset Images step on the shared parts

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Mockups/MockDatasetStore.cs`:
  - `MockImage` gains `ImageRating Rating { get; set; }`;
  - `Copy()` copies `Rating`;
  - the seed rates the images at index 0, 2 and 3 Ready and index 5 Trash, in every version.
- Rewrite: `Components/Mockups/ImagesStep.razor`.
  - **Grid:** `SelectableGrid<MockImage>`:
    - Layout Grid;
    - `Leading` = the existing "Add images" tile;
    - `Title` = image name;
    - `OnOpen` → note "open the image viewer";
    - `OnCopy` → note "copy {n} images".
  - **Tile template:** `div.thumb` with the mark classes, plus `span.rating-badge.ready` "ready" or
    `.trash` "trash".
  - **Above the grid:** `SelectionBar`, whose tools are:
    - `RatingBar` (sets `Rating` on `SelectedInOrder`);
    - `DestinationMenu` "Send To…" over `Destinations.SendTo`;
    - `button.delete-selected` "🗑" → note "delete {n} images".
  - **Image Editor:** navigates with `NavigationManager` to the existing
    `image-editor?from={Dataset}/{image}` (with `&nsfw=1` for an NSFW version). Every other
    destination shows the note "send {n} images to {Label}".
  - **Side panel:** "Check" and "Fix all" are unchanged; "Selected image" becomes "Selection" with
    `[data-sel='summary']`:
    - "Nothing selected", or the one image's name, or "{n} images";
    - then `[data-sel='ready']` and `[data-sel='trash']` counts.
  - **The selection model:** one `SelectionModel<MockImage>` per step instance. The page re-creates it
    when the version changes, by keeping it keyed: `@key` on `ImagesStep` = the version.
- Update tests: `tests/.../Components/Mockups/DatasetPageTests.cs`:
  - selectors move from `.grid .thumb` to `.sgrid-tile`; the marks are found under `.sgrid-tile .thumb`;
  - `Edit_in_Image_Editor_needs_a_selection_and_links_with_the_image` and
    `Edit_in_Image_Editor_marks_an_image_from_an_nsfw_version` are rewritten for "Send To… → Image
    Editor";
  - `Opens_the_highest_version_on_the_images_step` counts 48 `.sgrid-tile`;
  - `Mock_button_shows_the_note` is unchanged ("Upscale small images" is a Fix-all button).
- Test: new tests in `DatasetPageTests.cs`.

**Interfaces:**
- Consumes: Tasks 1–3, and the existing `MockNotes` and `NavigationManager`.

- [ ] **Step 1: Update the existing tests and write the new ones**
  - `Rating_the_selection_marks_the_tiles`:
    - click tile 6, then Shift-click tile 8;
    - click `.rate-trash`;
    - tiles 6–8 show `.rating-badge.trash`, and the side panel trash count is 4 (5, 6, 7, 8).
  - `Send_to_image_editor_with_one_image_navigates`:
    - click tile 0;
    - open "Send To…" and pick Image Editor;
    - the `NavigationManager.Uri` ends with `image-editor?from=Anime%20Girl%2Fimg_001.png`.
  - `Send_to_image_editor_from_an_nsfw_version_marks_it`: on `studio-portraits` (in NSFW mode), the
    URI ends with `&nsfw=1`.
  - `Image_editor_is_disabled_for_two_images`.
  - `Side_panel_summarises_the_selection`:
    - nothing selected → "Nothing selected";
    - tile 0 → "img_001.png";
    - tiles 0–2 → "3 images", with ready 2.
  - `Switching_version_empties_the_selection`: select tile 0 on V3, pick V2 → the count reads
    "Nothing selected".
  - `New_version_copies_the_ratings`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build, then the Electron tests.
  - Expected: the new and the rewritten tests FAIL.

- [ ] **Step 3: Implement the store change and the new `ImagesStep`**

- [ ] **Step 4: Run the full suite and check it passes**
  - Run: build, then `dotnet test DiffusionNexus.Studio.slnx --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the dataset Images step uses the shared grid, bar and rating (#12)`

### Task 5: The mock Gallery

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Mockups/`: `MockGalleryStore.cs`.
  - `MockGalleryImage(string Name, DateOnly Date, string Prompt, double AspectRatio, int Hue)` with
    mutable `bool Favorite` and `bool Nsfw`.
  - The store holds 60 images, seeded deterministically:
    - names `ComfyUI_{i:00000}_.png`;
    - aspect ratios cycling `[1.0, 0.75, 1.5, 0.667, 1.333, 1.778]`;
    - `Favorite` on every 7th image (`i % 7 == 0`);
    - `Nsfw` on every 12th image (`i % 12 == 5`, so 5 images);
    - neutral prompts, the builder's choice.
- Modify:
  - `Mockups/MockupServiceCollectionExtensions.cs`: register `MockGalleryStore` as a singleton;
  - `tests/.../DependencyInjectionTests.cs`: `PageServices` gains `typeof(MockGalleryStore)`.
- Rewrite: `Components/Mockups/GalleryPage.razor` (route `/gallery`). It injects `MockGalleryStore`,
  `IContentModeService` and `NavigationManager`, owns a `MockNotes` (like the other mock pages), and
  renders:
  - **Header, via `SectionContent`:**
    - `span.crumb` "Gallery";
    - `div.seg` with `button` "Showcase" and `button` "Grid", the current one with class `on`;
    - the default is Showcase.
  - **The page:** `MockupBanner`, then the `SelectionBar`, then `SelectableGrid<MockGalleryImage>`.
    - **Items:** `ContentRules.Filter(store.All, i => i.Nsfw, mode)`.
    - **When images are hidden:** `p.hidden-note` "{n} hidden by SFW mode".
    - **The grid:** `Title` is the name; `AspectRatio` is the image's; `OnOpen` → note "open the image
      viewer"; `OnCopy` → note "copy {n} images".
  - **Tile template:** `div.gthumb`, a gradient by hue filling the tile, with `span.fav-badge` "★" when
    the image is a favourite, and `span.gname` (the name, shown on hover).
  - **Bar tools:**
    - `FavoriteToggle`, which sets or unsets `Favorite` on all selected;
    - `DestinationMenu` "Add To…" over `Destinations.AddTo`;
    - `DestinationMenu` "Send To…" over `Destinations.SendTo`;
    - 🗑 (a note).
  - **Image Editor:** navigates to `image-editor?from={Uri.EscapeDataString(name)}`, plus `&nsfw=1`
    for an NSFW image.
  - **Mode changes:** the page subscribes to `IContentModeService.Changed` and disposes.
- Modify: `wwwroot/app.css`: the gallery tile, in the MOCKUP block. The `.seg button` style lives
  beside `.seg a`.
- Tests:
  - `tests/.../Components/Mockups/GalleryPageTests.cs` (new);
  - `MockPagesTests.cs`: register `MockGalleryStore`; drop `Placeholder_says_it_comes_later`'s use of
    Gallery and use `LoraViewerPage` instead.

**Interfaces:**
- Consumes: Tasks 1–3, `ContentRules`, `IContentModeService`, `FakeContentModeService`.

- [ ] **Step 1: Write the failing tests** (`GalleryPageTests`, fake mode in Nsfw unless stated)
  - `Gallery_shows_every_image_in_showcase_by_default`: 60 `.sgrid-tile`, `.sgrid-showcase`, and
    the "Showcase" seg button is `.on`.
  - `Switching_to_grid_keeps_the_selection`: select tiles 3–5, click "Grid" → `.sgrid-grid`, with
    3 still selected.
  - `Sfw_hides_nsfw_images_and_says_so`: in Sfw, 55 tiles, and the note reads
    "5 hidden by SFW mode".
  - `Switching_to_sfw_drops_a_selected_nsfw_image` (Review Focus 5):
    - in Nsfw, select tile 5 (NSFW) and tile 6;
    - switch to Sfw;
    - the count reads "1 selected", and "Select all 55" is shown.
  - `Favorite_toggle_marks_the_selection`: select two non-favourites, click `.fav-toggle` → both show
    `.fav-badge`, and the button now reads "★ Unfavorite".
  - `Add_to_dataset_shows_the_mock_note`: pick "Dataset" → the note reads
    "Mockup: this would add 2 images to Dataset".
  - `Send_to_image_editor_navigates_with_the_file_name`.
  - `Double_click_says_the_viewer_comes_later`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors or FAIL.

- [ ] **Step 3: Implement the store, the page and the CSS**

- [ ] **Step 4: Run the full suite and check it passes**
  - Run: build, then the full test run.
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: a mock Gallery on the shared grid -- Showcase and Grid, favourites, SFW (#12)`

### Task 6: Docs, on-screen check, review, PR

- [ ] **Step 1: Update `CLAUDE.md`**
  - Under "The shell", add a "Selection" bullet:
    - every selectable list uses `SelectableGrid` + `SelectionModel` + `SelectionBar`;
    - modules never handle selection clicks or keys;
    - tile tools are wrapped in `TileTool`;
    - destinations come from `Destinations`.
  - Add the Ctrl+A rule to the `shell.js` line.
  - Commit and push.

- [ ] **Step 2: Run the full verification**
  - Run: build, tests, the licence gate, and the script tests.
  - Expected: all green, and no new packages.

- [ ] **Step 3: On screen**
  - Back up `settings.json`, start the app from source, move it to the BenQ, and capture the own
    window only.
  - Capture:
    1. the Gallery in Showcase with 3 selected (UIA: tiles are `ListItem` / `option`; if UIA cannot
       select them, capture the unselected state and say so);
    2. the Gallery in Grid;
    3. the dataset Images step with rating badges;
    4. the Send To menu open.
  - Close with WM_CLOSE and restore `settings.json`.

- [ ] **Step 4: Run the final review, fix, and open the PR**
  - The final review is a fresh Opus reviewer at high effort. Fix confirmed findings test-first.
  - Open the PR:

    ```bash
    gh pr create --base main --head feature/shared-selection --title "One selection model, one grid, one selection bar (#12)"
    ```

  - Send the screenshots with SendUserFile (display `attach`).
  - Run up to two more review rounds; do not merge without the owner's go.
