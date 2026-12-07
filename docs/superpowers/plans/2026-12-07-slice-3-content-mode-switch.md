# Slice 3: One SFW / NSFW Switch, Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build one app-wide content mode (SFW or NSFW). It has a header switch, a start setting and
Ctrl+Shift+N, and one shared visibility rule that the mock dataset pages and the Ctrl K search follow.

**Architecture:**
- **Core:** a `ContentModeService` holds and saves the mode. The static `ContentRules` is the only place
  that decides "visible or not" and counts what was hidden.
- **The app (Electron project):** the header gets a `ContentModeSwitch` component. Pages and the search
  palette inject the service, subscribe to `Changed`, and filter through `ContentRules`.

**Tech Stack:** .NET 10 (SDK 10.0.404), ElectronNET.Core 0.5.2, Blazor Server (InteractiveServer + prerender),
xUnit 2.9.3, bunit 2.8.6, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-07-content-mode-switch-design.md` (approved 2026-12-07).
Issue `Into-The-Latent/DiffusionNexus.Studio#10`. Branch `feature/sfw-nsfw-switch` (exists, pushed, holds the spec).

## Global Constraints

- **Repo and commands:** repo root `E:\Repos\DiffusionNexus.Studio`.
  - Build: `dotnet build DiffusionNexus.Studio.slnx`, 0 warnings.
  - Tests: `dotnet test DiffusionNexus.Studio.slnx --no-build`.
- **No new packages.** FluentAssertions stays 7.2.2.
- **No per-module NSFW toggles, ever.** A page decides only what `isNsfw` is for its items; showing or
  hiding goes through `ContentRules`.
- **SFW hides.** It never blurs.
- **Notes** must give the count:
  - "N hidden by SFW mode" (search);
  - "N datasets hidden by SFW mode";
  - "N versions hidden by SFW mode";
  - singular "1 dataset / 1 version".
- **Visible text:**
  - pill labels: "SFW", "NSFW";
  - menu heading: "When Studio starts";
  - start options: "SFW", "NSFW", "As I left it";
  - tooltip: "SFW hides NSFW content everywhere in Studio".
- **Colours:** SFW pill outline teal `#1fb8a6`; NSFW pill outline red `#c94a4a`.
- **Settings keys:** `contentMode` (`"Sfw"`/`"Nsfw"`) and `startMode` (`"Sfw"`/`"Nsfw"`/`"AsLeft"`).
  Neither save may replace an unusable file; only a channel save may.
- **Mock code** stays in `Components/Mockups/` and `Mockups/`.
- **Pushing and UI testing:**
  - Run `gh auth switch --user Into-The-Latent` before every push.
  - UI runs on the BenQ, and captures are of the own window only (PrintWindow).
  - Back up `%LocalAppData%\DiffusionNexus.Studio\settings.json` before the app runs, and restore it
    after.

## Review Focus

1. **The mode changes while the search palette is open with NSFW results on screen** (Ctrl+Shift+N
   while open). The results must re-filter at once, not stay until the next keystroke. Tested in
   Task 2.
2. **A settings file with a valid `startMode` and a broken `contentMode`**, as in
   `{"startMode":"AsLeft","contentMode":"Nope"}`. It starts in SFW without a reset, and a later
   channel save keeps both keys. Tested in Task 1.
3. **Fresh install.** No file means SFW. After one toggle to NSFW, a new service with `AsLeft` starts
   in NSFW. Tested in Task 1.
4. **Ctrl+Shift+N pressed inside a text box** (a caption textarea). The mode toggles and no "N" is
   typed: `preventDefault`. Checked in Task 3, in `shell.js`; checked on screen in Task 5.
5. **The open dataset version becomes hidden while the version menu is open**, by a switch through
   Ctrl+Shift+N. The menu must not keep listing the hidden version. Tested in Task 4.

---

### Task 1: Core: the mode, the start setting, the rule

**Files:**
- Create in `src/DiffusionNexus.Studio.Core/Content/`:
  - `ContentMode.cs` (both enums);
  - `ContentRules.cs`;
  - `ContentModeService.cs` (interface + class).
- Modify:
  - `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`: the record and two store methods;
  - `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`;
  - `src/DiffusionNexus.Studio.Core/CoreServiceCollectionExtensions.cs`;
  - `tests/DiffusionNexus.Studio.Core.Tests/Settings/UpdateChannelServiceTests.cs`: `FakeStore` gains
    the two methods, which throw like its sidebar method.
- Test:
  - `tests/DiffusionNexus.Studio.Core.Tests/Content/ContentRulesTests.cs`;
  - `tests/DiffusionNexus.Studio.Core.Tests/Content/ContentModeServiceTests.cs`;
  - additions to `Settings/JsonStudioSettingsStoreTests.cs`.

**Interfaces:**
- Produces, in namespace `DiffusionNexus.Studio.Core.Content`:
  - `public enum ContentMode { Sfw, Nsfw }`
  - `public enum StartMode { Sfw, Nsfw, AsLeft }`
  - `public sealed record VisibleSet<T>(IReadOnlyList<T> Items, int HiddenCount);`
  - `ContentRules`:

    ```csharp
    public static class ContentRules
    {
        public static bool IsVisible(bool isNsfw, ContentMode mode);   // mode == Nsfw || !isNsfw
        public static VisibleSet<T> Filter<T>(IEnumerable<T> items, Func<T, bool> isNsfw, ContentMode mode);
    }
    ```

  - `IContentModeService`:

    ```csharp
    public interface IContentModeService
    {
        ContentMode Mode { get; }            // Sfw until LoadAsync has run
        StartMode StartMode { get; }         // AsLeft until LoadAsync has run
        event Action? Changed;               // after Mode or StartMode changed
        Task LoadAsync(CancellationToken ct = default);   // once; later calls reuse
        Task SetModeAsync(ContentMode mode, CancellationToken ct = default);
        Task SetStartModeAsync(StartMode start, CancellationToken ct = default);
    }
    ```

  - `public sealed class ContentModeService(IStudioSettingsStore store) : IContentModeService`.
    - Both set-methods follow `ShellSettings`: memory first, raise `Changed` only when the value
      changed, then save; a failed save is swallowed, except `OperationCanceledException`.
    - `SetModeAsync` always saves `contentMode`, so "As I left it" works whatever the start setting.
  - `StudioSettings` gains `ContentMode ContentMode = ContentMode.Sfw` and
    `StartMode StartMode = StartMode.AsLeft`, after `SidebarCollapsed`.
  - `IStudioSettingsStore` gains `Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default)`
    and `Task SaveStartModeAsync(StartMode start, CancellationToken ct = default)`. Both use
    `replaceUnusableFile: false`.
  - DI: `services.AddSingleton<IContentModeService, ContentModeService>()` in `AddStudioCore`.

- [ ] **Step 1: Write the failing tests**
  - **`ContentRulesTests`:**
    - `IsVisible_truth_table`: a Theory over `(false, Sfw)` → true, `(true, Sfw)` → false,
      `(false, Nsfw)` → true and `(true, Nsfw)` → true.
    - `Filter_keeps_order_and_counts_hidden`: items `a(nsfw) b c(nsfw) d`.
      - In SFW: `Items == [b, d]` and `HiddenCount == 2`.
      - In NSFW: all four, and `HiddenCount == 0`.
  - **`JsonStudioSettingsStoreTests`:**
    - `Content_and_start_modes_round_trip`: save Nsfw and Sfw, load, assert; the file holds
      `"contentMode": "Nsfw"` and `"startMode": "Sfw"`.
    - `Missing_or_invalid_modes_load_as_sfw_and_as_left_without_reset`: a Theory over
      `{}`, `{"contentMode":"Nope","startMode":7}` and `{"contentMode":null}`. Each loads `ContentMode.Sfw`
      and `StartMode.AsLeft`, with `WasReset == false`.
    - `Mode_saves_never_replace_an_unusable_file`: a Theory over `{"channel":` and `[]`. For both
      saves, the call throws `InvalidDataException` and the file is byte-identical.
    - `Every_save_keeps_the_other_keys`: start from
      `{"channel":"Preview","sidebarCollapsed":true,"contentMode":"Nsfw","startMode":"Sfw"}`, call
      each of the four saves with a new value, and assert all four keys after each call.
  - **`ContentModeServiceTests`** (real store on a temp file, as `ShellSettingsTests` does):
    - `Fresh_install_starts_in_sfw`: no file → after `LoadAsync`, `Mode == Sfw` and `StartMode == AsLeft`.
    - `As_left_starts_in_the_mode_it_was_left_in`: a first service calls `SetModeAsync(Nsfw)`; a new
      service on the same file loads `Mode == Nsfw`.
    - `Start_setting_overrides_the_left_mode`: a Theory. File `contentMode: Nsfw` with `startMode: Sfw`
      gives Sfw; file `contentMode: Sfw` with `startMode: Nsfw` gives Nsfw.
    - `Broken_content_mode_with_as_left_starts_in_sfw`: file `{"startMode":"AsLeft","contentMode":"Nope"}`
      gives Sfw.
    - `Set_mode_raises_changed_once_and_saves`: set Nsfw twice → `Changed` was raised 1 time, and the
      file says Nsfw.
    - `Set_start_mode_saves_and_raises_changed`.
    - `A_failed_save_keeps_the_mode_for_this_run`: the settings path is a directory; `SetModeAsync(Nsfw)`
      does not throw, and `Mode == Nsfw`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: `dotnet build DiffusionNexus.Studio.slnx`
  - Expected: compile errors for the missing types and methods.

- [ ] **Step 3: Implement the change**
  - Implement the enums, `ContentRules`, the record fields, both store methods with their load parsing,
    `ContentModeService`, the `FakeStore` methods and the DI line.
  - **Load parsing:** `contentMode` and `startMode` are read like `channel`, with
    `Enum.TryParse(ignoreCase: false)` plus `Enum.IsDefined`. Anything unusable gives the default and
    never a reset.
  - **The mode at start:** `StartMode switch { Sfw => Sfw, Nsfw => Nsfw, AsLeft => saved ContentMode }`.

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build`
  - Expected: all pass, with 0 warnings.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: one content mode (SFW / NSFW) with a start setting and one visibility rule (#10)`

### Task 2: Search follows the mode

**Files:**
- Modify:
  - `src/DiffusionNexus.Studio.Electron/Services/SearchIndex.cs`;
  - `Components/Layout/SearchPalette.razor`;
  - `src/DiffusionNexus.Studio.Electron/Mockups/MockDatasetSearchSource.cs`;
  - `wwwroot/app.css`: the `.palette-results .hidden-note` style.
- Modify tests:
  - `tests/.../Services/SearchIndexTests.cs` and `tests/.../Components/SearchPaletteTests.cs`;
  - `tests/.../Components/Mockups/MockPagesTests.cs`
    (`Mock_datasets_are_searchable`);
  - `tests/.../DependencyInjectionTests.cs` (`The_mock_datasets_feed_the_search`);
  - all of them call `Find(query, ContentMode.Nsfw).Entries` where they used `Find(query)`.
- Create: `tests/.../Support/FakeContentModeService.cs`.
  - Settable `Mode` and `StartMode`.
  - `SetModeAsync` and `SetStartModeAsync` set the value and raise `Changed`.
  - It counts loads.

**Interfaces:**
- Consumes: `ContentMode`, `ContentRules`, `IContentModeService` (Task 1).
- Produces:
  - `public sealed record SearchEntry(string Title, string Href, string Kind, bool IsNsfw = false);`
  - `public sealed record SearchResults(IReadOnlyList<SearchEntry> Entries, int HiddenCount);`
  - `public SearchResults Find(string? query, ContentMode mode)`.
    - It replaces `Find(string?)`.
    - It filters the matches through `ContentRules.Filter(…, e => e.IsNsfw, mode)` before the
      kind ordering and `Take(MaxResults)`.
    - `HiddenCount` counts hidden **matches**.
    - The blank-query rule is unchanged: all pages, and pages are never NSFW.
  - `MockDatasetSearchSource` sets `IsNsfw = dataset.Versions.All(v => v.Nsfw)`.
  - `SearchPalette` injects `IContentModeService`. It passes `Mode` to `Find`, and re-runs the search
    when `Changed` fires (through `InvokeAsync`, unsubscribed on dispose).
    - When `HiddenCount > 0` it renders `li.hidden-note` "N hidden by SFW mode" after the results, or
      after "Nothing found".

- [ ] **Step 1: Write the failing tests**
  - **`SearchIndexTests`:**
    - `Sfw_hides_nsfw_matches_and_counts_them`: a fake source has `("Night Set", "datasets/n", "Dataset",
      IsNsfw: true)` and `("Night Walk", "datasets/w", "Dataset")`.
      - `Find("night", Sfw)` gives entries `["Night Walk"]` with `HiddenCount == 1`.
      - `Find("night", Nsfw)` gives both, with `HiddenCount == 0`.
    - `Hidden_matches_do_not_take_a_result_slot`: 8 NSFW and 2 SFW entries match → in SFW, 2 entries
      and `HiddenCount == 8`.
  - **`SearchPaletteTests`** (register `FakeContentModeService`, `Mode = Sfw`, and add one NSFW dataset
    `("Studio Portraits", "datasets/studio-portraits", "Dataset", IsNsfw: true)` to the fake source):
    - `Sfw_hides_and_says_how_many`: input "portraits" shows "Nothing found" plus `li.hidden-note`
      "1 hidden by SFW mode".
    - `Switching_mode_while_open_refilters`: with input "portraits", call
      `await cut.InvokeAsync(() => fake.SetModeAsync(Nsfw))`. Wait for 1 `li.result` "Studio Portraits",
      with no `li.hidden-note`.
  - **`MockPagesTests.Mock_datasets_are_searchable`:** extend it with `Find("portraits", Sfw)` → empty
    entries and `HiddenCount == 1`. This needs Task 4's fourth dataset. Until Task 4 exists, assert on
    `anime` in both modes only, and add the portraits assertion in Task 4.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors (`IsNsfw`, the `Find` overload, `SearchResults`).

- [ ] **Step 3: Implement the change**
  - Implement the records and `Find`.
  - Update the palette and the mock search source.
  - Update every existing caller (tests included) to `Find(q, ContentMode.Nsfw).Entries`. The
    palette passes the real mode.

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the Ctrl K search follows the content mode and says what it hid (#10)`

### Task 3: The header switch and Ctrl+Shift+N

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Components/Layout/ContentModeSwitch.razor`.
- Modify:
  - `Components/Layout/MainLayout.razor`:
    - await `ContentModes.LoadAsync()` in `OnInitializedAsync`, beside the shell settings;
    - place `<ContentModeSwitch />` between `div.center` and `button.search-box`;
    - add `[JSInvokable] public Task ToggleContentMode()`.
  - `wwwroot/shell.js`: Ctrl+Shift+N (also Meta+Shift+N) calls `preventDefault()` and then
    `ref.invokeMethodAsync('ToggleContentMode')`. Ctrl K stays as is.
  - `wwwroot/app.css`: the pill and its menu. The menu reuses the `.menu` / `.mi` / `.sep` /
    `.menu-backdrop` look. The pill is `-webkit-app-region: no-drag`.
  - `Program.cs` needs no change: Task 1's DI line registers the service.
  - `tests/.../DependencyInjectionTests.cs`: `PageServices` gains `typeof(IContentModeService)`.
- Test: `tests/.../Components/ContentModeSwitchTests.cs`; additions to `ShellTests.cs`.
  - Every bunit fixture that renders `MainLayout` or `SearchPalette` registers `FakeContentModeService`.

**Interfaces:**
- Consumes: `IContentModeService`, `ContentMode`, `StartMode` (Task 1).
- Produces the markup and behaviour of `ContentModeSwitch`:
  - **The pill:** `button.content-pill.sfw` or `button.content-pill.nsfw`, with text "SFW" / "NSFW",
    the title tooltip from the Global Constraints, and `aria-haspopup="menu"`.
  - **A click** toggles `div.mode-menu`, plus a `div.menu-backdrop` that closes it. The menu holds:
    - `div.mi.mode` "SFW" and "NSFW", each with `span.chk` "✓" on the current one; a click calls
      `SetModeAsync` and closes the menu;
    - `div.sep`, then `div.mi-head` "When Studio starts";
    - `div.mi.start` "SFW", "NSFW" and "As I left it", each with `span.chk` on the current one; a click
      calls `SetStartModeAsync` and keeps the menu open.
  - It subscribes to `Changed` (`InvokeAsync`) and unsubscribes on dispose.

- [ ] **Step 1: Write the failing tests**
  - **`ContentModeSwitchTests`** (fake service):
    - `Pill_shows_the_mode`: Sfw gives `.content-pill.sfw` with text "SFW"; Nsfw gives `.nsfw` "NSFW".
    - `Menu_switches_the_mode_and_closes`: click the pill, then click `.mi.mode` "NSFW". The fake's
      `Mode` is Nsfw, `.mode-menu` is gone, and the pill says "NSFW".
    - `Menu_ticks_the_current_mode_and_start_setting`: with Mode Nsfw and StartMode Sfw, the "NSFW"
      `.mi.mode` has `.chk`, and the "SFW" `.mi.start` has `.chk`.
    - `Start_setting_saves_and_keeps_the_menu_open`: click `.mi.start` "As I left it". The fake's
      `StartMode` is AsLeft and `.mode-menu` is still there.
    - `A_change_made_elsewhere_updates_the_pill`: `await InvokeAsync(() => fake.SetModeAsync(Nsfw))` →
      the pill says "NSFW".
  - **`ShellTests`:**
    - `ToggleContentMode_flips_the_mode`: calling it twice gives Nsfw, then Sfw.
    - `Layout_loads_the_content_mode`: the fake's load count is 1.
    - `Header_has_the_content_switch_before_the_search_box`: in `header.bar`, the
      `button.content-pill` index is lower than the `button.search-box` index.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors or FAIL.

- [ ] **Step 3: Implement the component, the layout wiring, `shell.js` and the CSS**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the SFW / NSFW switch in the header, with its start setting and Ctrl+Shift+N (#10)`

### Task 4: The mock dataset pages follow the mode

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Mockups/MockDatasetStore.cs`:
  - a fourth dataset `studio-portraits` "Studio Portraits", hue 20, with one version V1 of 30 images
    and `Nsfw = true`;
  - `AddVersion` copies the source version's `Nsfw`.
- Modify in `src/DiffusionNexus.Studio.Electron/Components/Mockups/`:
  - `DatasetList.razor`, `DatasetPage.razor` and `DatasetHeader.razor`;
  - all three inject or receive the mode. The two pages subscribe to `Changed` through `InvokeAsync`
    and dispose.
- Modify: `wwwroot/app.css`: `.hidden-note` (muted, small) and the hidden-page button.
- Tests:
  - `tests/.../Mockups/MockDatasetStoreTests.cs`: 4 datasets now, and the NSFW copy;
  - `tests/.../Components/Mockups/DatasetPageTests.cs` and `MockPagesTests.cs`: register
    `FakeContentModeService`. The existing tests run with `Mode = Nsfw`, so their counts stay valid,
    and the new tests set `Sfw`.

**Decisions:**
- **`DatasetHeader`** takes the visible versions from the page instead of reading `Dataset.Versions`:
  - new parameters `IReadOnlyList<MockVersion> Versions` and `int HiddenVersions`;
  - the menu lists `Versions` (highest first);
  - under the version rows, before `div.sep`, `div.hidden-note` "N versions hidden by SFW mode" when
    N > 0.
- **`DatasetPage`:**
  - It computes `ContentRules.Filter(dataset.Versions, v => v.Nsfw, mode)` on every render.
  - **The open version is hidden** (by a mode change, by "Mark as NSFW" in SFW, or by a deep link):
    open the highest visible version and set `_hiddenNote = "V{n} is hidden by SFW mode"`, shown as
    `p.hidden-note` under the banner.
    - The note clears when the user picks a version.
    - It also clears when the mode goes back to NSFW.
  - **No visible version:** render `PageHeader` "Datasets", `MockupBanner`, an `h1` "This dataset is
    hidden by SFW mode", `<a href="datasets">Back to datasets</a>`, and `button.switch-nsfw`
    "Switch to NSFW", which calls `ContentModes.SetModeAsync(Nsfw)`.
    - After the switch, the page opens the highest version.
- **`DatasetList`:**
  - It shows datasets with at least one visible version.
  - Card meta is "{visible} version(s) · {images of the highest visible version} images", plus
    " · {n} hidden" when versions are hidden.
  - Under the cards, `p.hidden-note` "N dataset(s) hidden by SFW mode" when whole datasets are hidden.

**Interfaces:**
- Consumes: `ContentRules`, `IContentModeService` (Task 1); `FakeContentModeService` (Task 2).

- [ ] **Step 1: Write the failing tests**
  - **`MockDatasetStoreTests`:**
    - `There_are_four_datasets_and_one_is_nsfw_only`: four datasets; `studio-portraits` has 1 version,
      and it is NSFW.
    - `AddVersion_copies_the_nsfw_flag`: `AddVersion("anime-girl", 1)`, where V1 is NSFW → the new
      version is NSFW.
    - Update `There_are_three_datasets…` to four.
  - **`MockPagesTests`** (Sfw):
    - `Sfw_hides_the_nsfw_only_dataset_and_says_so`: no `a.dataset-card[href='datasets/studio-portraits']`;
      `p.hidden-note` reads "1 dataset hidden by SFW mode".
    - `Sfw_card_says_how_many_versions_it_hides`: the Anime Girl card contains
      "2 versions · 48 images · 1 hidden".
    - `Nsfw_shows_every_dataset`: 4 cards and no `.hidden-note`.
    - Add the Task 2 portraits search assertion: in SFW, no entries and `HiddenCount == 1`; in NSFW,
      found.
    - Every existing test in this file sets `Mode = Nsfw`, except where SFW is the point.
  - **`DatasetPageTests`** (the existing tests use Nsfw; the new tests below use Sfw):
    - `Sfw_menu_lists_only_visible_versions_and_says_so`: the menu rows are V3 and V2, with
      `.hidden-note` "1 version hidden by SFW mode".
    - `Switching_to_sfw_on_a_hidden_version_moves_to_a_visible_one`:
      - in Nsfw, open V1 (pick it in the menu);
      - `await InvokeAsync(() => fake.SetModeAsync(Sfw))`;
      - the version button says V3, and `p.hidden-note` reads "V1 is hidden by SFW mode".
    - `Marking_the_open_version_nsfw_in_sfw_moves_away`: in Sfw on V3, "Mark V3 as NSFW" → the button
      says V2, and the note reads "V3 is hidden by SFW mode".
    - `Switching_while_the_menu_is_open_refilters_it`: in Nsfw, open the menu, then switch to Sfw → the
      menu rows no longer contain V1.
    - `Deep_link_to_a_hidden_dataset_says_so`: `Id = "studio-portraits"` in Sfw →
      - `h1` reads "This dataset is hidden by SFW mode";
      - `a[href='datasets']` is there;
      - clicking `button.switch-nsfw` makes the fake's `Mode` Nsfw, and the page then shows
        `button.ver` "V1".
    - `New_version_from_an_nsfw_version_is_nsfw`: in Nsfw on V1, "+ New version" → V4, and the menu
      shows V4 with `.nsfw`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build, then the Electron tests.
  - Expected: the new tests FAIL; compile errors are possible for the new `DatasetHeader` parameters.

- [ ] **Step 3: Implement the store change, the three components and the CSS**

- [ ] **Step 4: Run the full suite and check it passes**
  - Run: build, then `dotnet test DiffusionNexus.Studio.slnx --no-build`
  - Expected: all pass, with 0 warnings.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the mock dataset pages follow the content mode; derived versions inherit NSFW (#10)`

### Task 5: Docs, on-screen check, review, PR

**Files:**
- Modify: `CLAUDE.md`. Under "The shell", add a "Content mode" bullet:
  - every list filters through `ContentRules`;
  - modules only define `isNsfw`;
  - no module toggles;
  - content derived from NSFW content is NSFW;
  - the "N hidden by SFW mode" note is required.

- [ ] **Step 1: Run the full verification**
  - Run: build, tests, `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`, and the script tests loop.
  - Expected: 0 warnings, all green, the licence gate unchanged.

- [ ] **Step 2: On screen**
  - Back up `settings.json`, then start the app from source.
  - Find the window by its exe path under `E:\Repos\DiffusionNexus.Studio\`, move it to the BenQ, and
    capture with PrintWindow. Use the scratchpad scripts `shell\capture.ps1`, `find-window.ps1` and
    `ui.ps1`.
  - Capture:
    1. the pill in SFW and its menu open;
    2. the dataset list in SFW (hidden note, "1 hidden" card) and in NSFW;
    3. `studio-portraits` in SFW (the hidden page);
    4. the Anime Girl version menu in SFW.
  - Check by eye:
    - the pill is clickable and does not drag;
    - Ctrl+Shift+N in the caption textarea toggles the mode without typing "N". Send that key through
      UIA only if possible; otherwise say it was not checked on screen.
  - Close the app with WM_CLOSE to its own window, and restore `settings.json`.

- [ ] **Step 3: Commit and push `CLAUDE.md`, then run the final review**
  - The final review is a fresh Opus reviewer at high effort, given the diff, the spec and the plan.
  - Fix confirmed findings test-first.
  - Then open the PR:

    ```bash
    gh pr create --base main --head feature/sfw-nsfw-switch --title "One SFW / NSFW switch for the whole app (#10)"
    ```

  - The body says what changed, that it `Closes #10`, the rulings, and the test counts.
  - Send the screenshots to the owner with SendUserFile (display `attach`).
  - Run up to two more review rounds; do not merge without the owner's go.
