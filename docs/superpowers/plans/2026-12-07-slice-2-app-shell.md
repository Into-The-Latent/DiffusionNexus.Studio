# Slice 2: App Shell with Mockup Pages, Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace slice 1's top bar with the approved shell: one 38 px title-bar header, a hamburger
sidebar, Ctrl K search and a footer. The Updates page moves into the sidebar. The module pages are
marked mockups on in-memory data.

**Architecture:** Blazor Server components in `DiffusionNexus.Studio.Electron`:
- `Components/Layout/` holds the real shell; `Components/Mockups/` and `Mockups/` hold the mock pages
  and data.
- The header's middle part is page-owned through the built-in `SectionOutlet` / `SectionContent`.
- The collapsed state goes into slice 1's settings file. A new read-change-write operation on the
  store keeps the channel and the sidebar fields from overwriting each other.

**Tech Stack:** .NET 10 (SDK 10.0.404), ElectronNET.Core 0.5.2 (Electron 44), Blazor Server
(InteractiveServer), xUnit 2.9.3, bunit 2.8.6, Moq 4.20.72, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-07-app-shell-design.md` (approved 2026-12-07). Issue
`Into-The-Latent/DiffusionNexus.Studio#8`. Branch `feature/app-shell` (already exists, pushed).

## Global Constraints

- **Repo and commands:** repo root `E:\Repos\DiffusionNexus.Studio`. Every command below runs from
  there.
  - Build: `dotnet build DiffusionNexus.Studio.slnx`, with 0 warnings.
  - Tests: `dotnet test DiffusionNexus.Studio.slnx --no-build`.
- **No new NuGet or npm packages.** If one becomes unavoidable, stop and report: the licence gate is
  the owner's.
- **FluentAssertions stays 7.2.2.**
- **Mock code stays in its folders:** everything mock lives in `Components/Mockups/` and `Mockups/`,
  namespace `DiffusionNexus.Studio.Electron.Mockups` (pages: `…Electron.Components.Mockups`).
  - Code outside those folders never references them, with three exceptions: `Program.cs` (calls
    `AddStudioMockups()`), `DependencyInjectionTests`, and the routes themselves.
  - The sidebar links by URL string, not by type.
- **The mockup marker:** every mock page shows the visible marker text **"Mockup: sample data"**.
- **The mock-button note:** a mock button click shows **"Mockup: this would <action>"** for 3 s.
- **Colours:**

  | Token | Value |
  |---|---|
  | pane / header | `#181818` |
  | content | `#232324` |
  | lines | `#333` |
  | text | `#e6e6e6` |
  | muted | `#9a9a9a` |
  | accent | `#1fb8a6` |

- **Sizes:**

  | Part | Size |
  |---|---|
  | Header | 38 px |
  | Footer | 22 px |
  | Sidebar | 220 px open, 56 px collapsed, width transition 0.18 s |
  | Dataset side panel | 230 px |
  | Window | 1280 × 800 default, minimum 1000 × 650 |

- **The look:** the git-ignored mockup
  `E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\2044-1796649258\content\shell-v4.html`
  shows it. Copy its CSS and SVG paths from there. Where it disagrees with the spec, the spec wins.
- **Windows and git:**
  - UI runs on the BenQ monitor (`BNQ7F05`, the non-primary 16:9 screen left of x=0).
  - Capture the window itself with PrintWindow, never a screen region.
  - Before any push, run `gh auth switch --user Into-The-Latent`.
- **Tool use:** scripts over 6,000 characters, or holding `\\`, go into a file first. Read a file
  before you edit it.

## Review Focus

1. **A slice-1 settings file** `{ "channel": "Preview" }` loads with `SidebarCollapsed = false` and
   `WasReset = false`. Saving the sidebar keeps `channel`. A test is in Task 1.
2. **A broken channel next to a valid sidebar value**, as in `{ "channel": "Nope",
   "sidebarCollapsed": true }`, loads Stable + reset **and** keeps `true`. One broken field does not
   wipe the other. A test is in Task 1.
3. **An env-pinned channel** (`DIFFUSIONNEXUS_CATALOG_CHANNEL`) is not written to the file when the
   sidebar is saved. A test is in Task 1.
4. **An unknown dataset id or step** in the URL, as in `/datasets/nope` or `?step=foo`, shows "Dataset
   not found" with a link back, or falls back to Images. It never throws. A test is in Task 6.
5. **An empty or no-match search:** an empty query lists the pages, and no match shows "Nothing
   found". Enter with no results does nothing. A test is in Task 5.

---

### Task 1: Settings, the sidebar field and one write path

**Files:**
- Modify: `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`,
  `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`,
  `src/DiffusionNexus.Studio.Core/Settings/UpdateChannelService.cs`,
  `src/DiffusionNexus.Studio.Core/CoreServiceCollectionExtensions.cs`
- Create: `src/DiffusionNexus.Studio.Core/Settings/ShellSettings.cs`
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Settings/JsonStudioSettingsStoreTests.cs`,
  `…/UpdateChannelServiceTests.cs` (its `FakeStore`), new `…/ShellSettingsTests.cs`

**Decisions:**
- **`IStudioSettingsStore.SaveAsync` is replaced, not kept beside the new method.**
  - The new method is `Task UpdateAsync(Func<StudioSettings, StudioSettings> change, CancellationToken ct = default)`.
  - Reason: with two fields, any whole-record save by a service that only knows its own field
    overwrites the other field. One read-change-write path makes that impossible.
- **`JsonStudioSettingsStore` holds the lock:** a `SemaphoreSlim(1,1)` around load, change and write.
  It is registered as a singleton, so both services share one lock.
- **The two fields parse independently on load.**
  - An invalid or missing `channel` gives Stable with `WasReset = true`.
  - A missing or non-boolean `sidebarCollapsed` gives `false` and never sets `WasReset`.
- **`UpdateAsync` saves what `LoadAsync` returns after `change`.** A corrupt file is replaced, and
  unknown keys are kept, as `SaveAsync` did.

**Interfaces:**
- Produces:
  - `public sealed record StudioSettings(UpdateChannel Channel, bool SidebarCollapsed = false);`
  - JSON key `"sidebarCollapsed"` (bool).
  - `public interface IShellSettings { bool SidebarCollapsed { get; } Task LoadAsync(CancellationToken ct = default); Task SetSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default); event Action? Changed; }`
  - `public sealed class ShellSettings(IStudioSettingsStore store) : IShellSettings`.
    - `LoadAsync` reads once; later calls reuse the value.
    - `SetSidebarCollapsedAsync` sets the value in memory first, then saves.
    - A save failure is swallowed, unless it is an `OperationCanceledException`.
    - It raises `Changed` after the value changes.
  - The DI registration is `services.AddSingleton<IShellSettings, ShellSettings>()` in `AddStudioCore`.

- [ ] **Step 1: Convert the existing store tests and add the new ones**
  - In `JsonStudioSettingsStoreTests`, replace every `SaveAsync(x)` with `UpdateAsync(_ => x)`.
  - In `UpdateChannelServiceTests.FakeStore`, implement `UpdateAsync` by applying `change` to its
    held settings, keeping its existing save-failure and save-recording behaviour.
  - Add these tests to `JsonStudioSettingsStoreTests`:
    - `Load_of_a_slice_1_file_gives_sidebar_open_without_reset`: file `{"channel":"Preview"}` →
      `SettingsLoad(new StudioSettings(UpdateChannel.Preview, false), WasReset: false)`.
    - `Sidebar_value_round_trips`: `UpdateAsync(s => s with { SidebarCollapsed = true })`, then
      `LoadAsync().Settings.SidebarCollapsed` is `true`.
    - `Update_of_the_sidebar_keeps_the_channel`: file `{"channel":"Preview"}`, then
      `UpdateAsync(s => s with { SidebarCollapsed = true })` → loads `(Preview, true)`.
    - `Broken_channel_keeps_a_valid_sidebar_value`: file
      `{"channel":"Nope","sidebarCollapsed":true}` → `(Stable, true)` with `WasReset == true`.
    - `Non_boolean_sidebar_value_loads_open_without_reset`: file
      `{"channel":"Stable","sidebarCollapsed":"yes"}` → `(Stable, false)` with `WasReset == false`.
    - `Concurrent_updates_keep_both_fields`: start
      `Task.WhenAll(store.UpdateAsync(s => s with { Channel = UpdateChannel.Preview }), store.UpdateAsync(s => s with { SidebarCollapsed = true }))`
      on one store instance → loads `(Preview, true)`.
  - Add these tests in a new `ShellSettingsTests`, using a real `JsonStudioSettingsStore` on a temp
    file in the same pattern as the store tests:
    - `Loads_the_saved_value`
    - `Set_saves_and_raises_Changed`
    - `Set_keeps_the_value_in_memory_when_the_save_fails`: the store path points at a directory
      that exists, so the write throws `UnauthorizedAccessException` or `IOException`; the
      property is still `true`.
    - `Set_does_not_write_an_env_pinned_channel`: an `UpdateChannelService` with
      `readEnvironment = () => "Preview"` and a saved file of `Stable`; call
      `ResolveAsync`, then `ShellSettings.SetSidebarCollapsedAsync(true)`; the file's `channel` is
      still `"Stable"`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: `dotnet build DiffusionNexus.Studio.slnx`
  - Expected: compile errors (`UpdateAsync`, `SidebarCollapsed` and `ShellSettings` do not exist).
    That counts as the failing state.

- [ ] **Step 3: Implement the change**
  - Implement the record, the store's `UpdateAsync` + lock + two-field load,
    `UpdateChannelService.SwitchAsync` through `UpdateAsync(s => s with { Channel = channel })`,
    `ShellSettings`, and the DI line.
  - Keep the store's class comment about unknown keys and the temp-file move.

- [ ] **Step 4: Run the Core tests and check they pass**
  - Run: `dotnet build DiffusionNexus.Studio.slnx` then
    `dotnet test tests/DiffusionNexus.Studio.Core.Tests --no-build`
  - Expected: all pass (26 old + 10 new), with 0 build warnings.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: settings keep the sidebar state; one read-change-write path for both fields (#8)`
  - Then push.

### Task 2: Window options with the title-bar overlay

**Files:**
- Create: `src/DiffusionNexus.Studio.Electron/Services/MainWindowOptions.cs`
- Modify: `src/DiffusionNexus.Studio.Electron/Program.cs` (the options block)
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Services/MainWindowOptionsTests.cs`

**Interfaces:**
- Produces `public static class MainWindowOptions { public const int HeaderHeight = 38; public static BrowserWindowOptions Create(); }`.

- [ ] **Step 1: Write the test** `Create_hides_the_title_bar_and_overlays_the_caption_buttons`
  - `TitleBarStyle == TitleBarStyle.hidden`.
  - The overlay is not null, with `Color == "#181818"`, `SymbolColor == "#e6e6e6"` and
    `Height == 38`.
  - `Width == 1280`, `Height == 800`, `MinWidth == 1000`, `MinHeight == 650`.
  - `Title == "DiffusionNexus Studio"`.
  - `IsRunningBlazor` is true, and `Show` is false.

- [ ] **Step 2: Run the test and check it fails**
  - Run: `dotnet build DiffusionNexus.Studio.slnx`
  - Expected: a compile error, because `MainWindowOptions` is missing.

- [ ] **Step 3: Implement `Create()`**
  - Move the options from `Program.cs` into `Create()`, with the new sizes and the two title-bar
    properties.
  - Keep the comments and the `OperatingSystem.IsWindows()` guard for `AutoHideMenuBar`.
  - `Program.cs` calls `MainWindowOptions.Create()`.

- [ ] **Step 4: Run the test and check it passes**
  - Run: build, then
    `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~MainWindowOptions"`
  - Expected: PASS.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the window's title bar becomes the app header (overlay caption buttons) (#8)`
  - Then push.

### Task 3: Navigation entries and the search index

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Services/`: `NavItems.cs`, `SearchIndex.cs`
- Modify: `src/DiffusionNexus.Studio.Electron/Services/HostServiceCollectionExtensions.cs`
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Services/NavItemsTests.cs`, `SearchIndexTests.cs`

**Interfaces:**
- Produces, as one list in this exact order:
  - `public enum NavGroup { Train, Library, Create, Bottom }`
  - `public sealed record NavItem(string Title, string Href, NavGroup Group, string IconSvg, bool Planned = false);`
    - `Href` is relative with no leading slash, e.g. `"datasets"`.
    - `IconSvg` is the inner SVG markup, from the mockup.
  - `public static class NavItems { public static IReadOnlyList<NavItem> All { get; } }`, holding:

    | Group | Entries, with `Href` |
    |---|---|
    | Train | Datasets `datasets`; Training `""` (Planned) |
    | Library | LoRA Viewer `lora-viewer`; Gallery `gallery`; Image Comparer `image-comparer` |
    | Create | Image Editor `image-editor`; Workflows `workflows` |
    | Bottom | Installer Manager `installer-manager`; Updates `updates`; Settings `settings` |

  - `public sealed record SearchEntry(string Title, string Href, string Kind);`, where `Kind` is
    `"Page"` or `"Dataset"`.
  - `public interface ISearchSource { IEnumerable<SearchEntry> Entries { get; } }`
  - `public sealed class PageSearchSource : ISearchSource`: every non-planned `NavItems.All` entry,
    plus `("Third-party licences", "licenses", "Page")`.
  - `public sealed class SearchIndex(IEnumerable<ISearchSource> sources) { public const int MaxResults = 8; public IReadOnlyList<SearchEntry> Find(string? query); }`
    - Pages come first, then datasets.
    - Within a kind, the source order is kept.
    - Matching is case-insensitive, by `Title.Contains`.
    - A blank query returns the Page entries only.
    - The results are capped at 8.
  - DI: `AddSingleton<ISearchSource, PageSearchSource>()` and `AddSingleton<SearchIndex>()` in
    `AddStudioHostServices`.

- [ ] **Step 1: Write the tests**
  - `NavItems_are_in_the_decided_order`: assert the titles sequence and the groups above.
  - `Only_Training_is_planned`.
  - `Search_is_case_insensitive_contains`: `"lora"` returns `["LoRA Viewer"]`.
  - `Search_never_lists_Training`.
  - `Search_finds_the_licences_page`: `"licen"`.
  - `Blank_query_lists_pages_only`: a fake dataset source is present, and `""` and `"  "` return
    pages only.
  - `Pages_come_before_datasets`: a fake source has `("Gallery Set", "datasets/x", "Dataset")`,
    and `"gallery"` returns `Gallery` first.
  - `Results_are_capped_at_8`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the change**
  - Implement the records, `NavItems`, `PageSearchSource`, `SearchIndex` and the DI lines.
  - Add `typeof(SearchIndex)` and `typeof(IShellSettings)` to
    `DependencyInjectionTests.PageServices`.

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then
    `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~NavItems|FullyQualifiedName~SearchIndex|FullyQualifiedName~DependencyInjection"`
  - Expected: PASS.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: one list of navigation entries and a search index over pages (#8)`
  - Then push.

### Task 4: The shell: header, sidebar, footer, routes

**Files:**
- Rewrite: `Components/Layout/MainLayout.razor` (+ `.razor.css`; keep the `#blazor-error-ui` rules)
- Create in `Components/Layout/`: `Sidebar.razor` (+ `.razor.css`), `ShellFooter.razor`,
  `PageHeader.razor`, `NavIcon.razor`
- Create: `Components/Pages/Index.razor`
- Modify:
  - `Components/Pages/Updates.razor`: `@page "/updates"`, plus `<PageHeader Title="Updates" />`.
  - `Components/Pages/Licenses.razor`: `<PageHeader Title="Third-party licences" />`.
  - `wwwroot/app.css`:
    - delete the `.top-bar*` rules;
    - set the `:root` values to `--bg:#232324; --panel:#181818; --border:#333; --text:#e6e6e6; --muted:#9a9a9a; --accent:#1fb8a6; --accent-hover:#26d4bf`;
    - give `html, body` `height:100%; overflow:hidden`.
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/ShellTests.cs`

All paths are relative to `src/DiffusionNexus.Studio.Electron/`.

**Decisions:**
- **The layout structure:**
  - `div.app` (with class `collapsed` when collapsed) is a full-height flex column of three parts:
  - `header.bar` (38 px, `-webkit-app-region: drag`):
    - `div.lead`: the `button.burger` (`aria-label="Toggle sidebar"`) and `span.name`
      "DiffusionNexus Studio";
    - `div.center`, holding `<SectionOutlet SectionName="header-center" />`;
    - `button.search-box` (the opener; Task 5 wires the palette);
    - `div.caption-space`, of width `calc(100vw - env(titlebar-area-width, calc(100vw - 138px)))`;
    - every interactive child is `-webkit-app-region: no-drag`.
  - `div.body`: `<Sidebar Collapsed=… />`, then `main.content` with `@Body`.
  - `<ShellFooter />`.
- **The name "DiffusionNexus Studio"**, not the mockup's "DiffusionNexus" (ruling: it runs beside the
  old app, which is called DiffusionNexus).
- **`PageHeader`:**
  - It has a `[Parameter] string Title` and renders
    `<SectionContent SectionName="header-center"><span class="crumb"><b>@Title</b></span></SectionContent>`.
  - Every non-dataset page uses it.
  - Its markup is public so that Task 6's `DatasetHeader` can follow the same class names.
- **The collapsed state and the settings:**
  - `MainLayout` injects `IShellSettings` and awaits `LoadAsync()` in `OnInitializedAsync`.
    Prerendering waits for it, so there is no flash.
  - The hamburger flips the state and calls `SetSidebarCollapsedAsync`.
- **`Sidebar`:**
  - It renders the groups Train / Library / Create as `div.grp`, the first one with class `first`.
    The Bottom entries go in `div.bottom`, followed by `div.social`.
  - A non-planned entry is a `NavLink` (`class="mod"`, `ActiveClass="on"`, `title=Title`), with a
    `NavIcon` and `span.lbl`.
  - The planned entry is a `div.mod.planned` with `span.tag` "planned" and no link.
  - Updates shows `span.badge` "1" (open) or `span.badge-dot` (collapsed) while
    `UpdaterLog.UpdateAvailable` is true. It subscribes to `UpdaterLog.Changed` through `InvokeAsync`,
    and implements `IDisposable`.
  - `div.social` has four `span`s with `title="Community links come in a later slice"`. It is
    hidden when collapsed.
- **`ShellFooter`:** "● Ready", then mock text "No downloads running" (with a code comment saying it
  is mock), then on the right `v@(AppVersion.Display)`.
- **`Index.razor`:** `@page "/"`, which calls `NavigateTo("datasets", replace: true)` in
  `OnInitialized`.

**Interfaces:**
- Consumes `IShellSettings` (Task 1), `NavItems` / `NavItem` / `NavGroup` (Task 3) and `UpdaterLog`
  (slice 1).
- Produces:
  - `PageHeader(Title)`.
  - The section name `"header-center"`.
  - The CSS classes `.crumb` and `.app.collapsed`.
  - `MainLayout.OpenSearch()`, a public method for Task 5, which is a no-op until then.

- [ ] **Step 1: Write the tests in `ShellTests`**
  - Setup: `JSInterop.Mode = JSRuntimeMode.Loose`. Register a fake `IShellSettings` (in-memory,
    counting saves, in `Support/FakeShellSettings.cs`), a real `UpdaterLog`, and
    `SearchIndex(new[] { new PageSearchSource() })`.
  - `Sidebar_lists_groups_and_entries_in_order`:
    - render `Sidebar`;
    - the `.grp` texts are `["Train","Library","Create"]`;
    - the `.mod .lbl` texts are the 10 titles in order.
  - `Training_is_dimmed_and_not_a_link`: `.mod.planned` contains "Training"; no `a[href='']` has
    the title Training.
  - `Updates_badge_follows_the_updater_log`:
    - no `.badge` at first;
    - after `log.MarkAvailable("0.2.0")`, `cut.WaitForAssertion` finds `.badge` with text "1".
  - `Collapsed_sidebar_shows_a_dot_not_the_number`:
    - render with `Collapsed = true` and an available update;
    - `.badge-dot` exists and `.badge` does not.
  - `Burger_toggles_collapse_and_saves_it`:
    - render `MainLayout` with an empty `Body`;
    - click `button.burger`;
    - `.app` has the class `collapsed`, the fake's `SidebarCollapsed` is true, and saves is 1;
    - click again, and the class is gone.
  - `Layout_starts_collapsed_when_saved_so`: the fake is preloaded `true`, so the first render has
    `.app.collapsed`.
  - `Root_redirects_to_datasets`: render `Index`; the `NavigationManager.Uri` ends with
    `/datasets`.
  - `Footer_shows_the_version`: `ShellFooter` contains `"v" + AppVersion.Display`.
  - Keep: the `UpdatesPageTests` pass unchanged (they render the component directly).

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors (the components are missing).

- [ ] **Step 3: Implement the components, CSS and route change**
  - Follow the Decisions above.
  - Take the CSS from the mockup's `.bar`, `.lead`, `.pane`, `.grp`, `.mod`, `.bottom`, `.social`
    and `.footer` rules, recast as scoped CSS. Use `::deep` where `NavLink` renders the `a`.
  - The search box shows a magnifier, "Search…" and `span.kbd` "Ctrl K".

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build`
  - Expected: all pass, including the old Updates and Licences tests.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: the shell -- title-bar header, hamburger sidebar, footer; Updates moves to /updates (#8)`
  - Then push.

### Task 5: Search palette and Ctrl K

**Files:**
- Create: `Components/Layout/SearchPalette.razor` (+ `.razor.css`), `wwwroot/shell.js`
- Modify:
  - `Components/App.razor`: add `<script src="@Assets["shell.js"]"></script>` after `blazor.web.js`.
  - `Components/Layout/MainLayout.razor`: host the palette, register Ctrl K.
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/SearchPaletteTests.cs`

**Decisions:**
- **`SearchPalette`:**
  - It has `[Parameter] bool IsOpen` and `[Parameter] EventCallback OnClose`. It injects
    `SearchIndex` and `NavigationManager`.
  - When open, it renders:
    - `div.palette-backdrop` (a click calls `OnClose`);
    - `div.palette`, holding `input.palette-input` (focused after the render that opens it) and
      `ul.palette-results` with `li.result` rows (title + `span.kind`), the selected row having
      class `sel`;
    - or `li.empty` "Nothing found" when there are no results.
- **Its keys,** through `@onkeydown` on the input:
  - ArrowDown and ArrowUp move the selection, clamped and not wrapping;
  - Enter navigates to the selected `Href` and closes, doing nothing when there are no results;
  - Escape closes.
- **The selection resets to 0** whenever the query changes (`@bind:event="oninput"`).
- **A click on a result** navigates and closes.
- **`shell.js`:**
  - `window.dnShell = { registerHotkeys(ref), unregisterHotkeys() }`.
  - One `keydown` listener on `document`: Ctrl+K or Meta+K calls `preventDefault()` and then
    `ref.invokeMethodAsync('OpenSearch')`.
  - `MainLayout` calls `dnShell.registerHotkeys` in its first `OnAfterRenderAsync`, with a
    `DotNetObjectReference<MainLayout>`.
  - `[JSInvokable] public Task OpenSearch()` sets the palette open.
  - `DisposeAsync` calls `unregisterHotkeys` and disposes the reference. A `JSDisconnectedException`
    there is caught.
  - The header's `button.search-box` also opens the palette.

**Interfaces:**
- Consumes `SearchIndex` (Task 3) and `MainLayout.OpenSearch()` (Task 4).

- [ ] **Step 1: Write the tests**
  - In `SearchPaletteTests`, use loose JSInterop and register `SearchIndex` with `PageSearchSource`
    plus a fake dataset source `("Anime Girl", "datasets/anime-girl", "Dataset")`.
  - `Empty_query_lists_pages`: open → exactly 8 rows, all of kind "Page". There are 10 pages
    (9 sidebar pages + licences), capped at `SearchIndex.MaxResults`.
  - `Typing_filters`: input "anime" → 1 row "Anime Girl" with kind "Dataset".
  - `No_match_shows_nothing_found_and_Enter_does_nothing`:
    - input "zzz" shows "Nothing found";
    - after Enter, the `NavigationManager.Uri` is unchanged and `OnClose` was not called.
  - `Arrows_move_the_selection_and_Enter_opens_it`:
    - input "" then ArrowDown twice → the third row is `.sel`;
    - Enter → `Uri` ends with that row's href, and `OnClose` was called.
  - `ArrowUp_at_the_top_stays_at_the_top`.
  - `Escape_closes`.
  - `Backdrop_click_closes`.
  - In `ShellTests`: `OpenSearch_opens_the_palette`. On a rendered `MainLayout`,
    `await cut.InvokeAsync(() => cut.Instance.OpenSearch())`, after which `.palette` exists.
  - In `ShellTests`: `Layout_registers_the_hotkey`.
    `JSInterop.VerifyInvoke("dnShell.registerHotkeys")`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors or FAIL.

- [ ] **Step 3: Implement the palette, `shell.js` and the layout wiring**

- [ ] **Step 4: Run the tests and check they pass**
  - Run: build, then `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build`
  - Expected: all pass.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: Ctrl K search palette over pages and datasets (#8)`
  - Then push.

### Task 6: Mockups, the dataset pages and the module placeholders

**Files:**
- Create in `src/DiffusionNexus.Studio.Electron/Mockups/`:
  - `MockDatasetStore.cs`;
  - `MockDatasetSearchSource.cs`;
  - `MockupServiceCollectionExtensions.cs` (`AddStudioMockups()`, which registers `MockDatasetStore`
    as a singleton and `MockDatasetSearchSource` as an `ISearchSource`).
- Create in `src/DiffusionNexus.Studio.Electron/Components/Mockups/`:
  - shared: `MockupBanner.razor`, `MockNote.razor`, `ModulePlaceholder.razor`;
  - dataset: `DatasetList.razor` (`/datasets`), `DatasetPage.razor` (`/datasets/{Id}`),
    `DatasetHeader.razor`, `ImagesStep.razor`, `CaptionsStep.razor`, `TrainStep.razor`;
  - module placeholders, one per route: `LoraViewerPage`, `GalleryPage`, `ImageComparerPage`,
    `ImageEditorPage`, `WorkflowsPage`, `InstallerManagerPage`, `SettingsPage`.
- Modify:
  - `Program.cs`: call `builder.Services.AddStudioMockups();`.
  - `Components/_Imports.razor`: add `@using` lines for the Mockups namespaces.
  - `DependencyInjectionTests`: `BuildAppContainer` also calls `AddStudioMockups()`;
    `PageServices` gains `typeof(MockDatasetStore)`.
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Mockups/DatasetPageTests.cs`,
  `MockPagesTests.cs`, and `tests/.../Mockups/MockDatasetStoreTests.cs`

**Decisions:**
- **The mock data model:**
  - `MockImageFlag { None, Blurry, Duplicate, Small }`
  - `MockImage(string Name, MockImageFlag Flag, int Hue)` with a mutable `string Caption`.
  - `MockVersion(int Number)` with a mutable `bool Nsfw` and `List<MockImage> Images`.
  - `MockDataset(string Id, string Name)` with `List<MockVersion> Versions`.
- **`MockDatasetStore` API:**
  - `IReadOnlyList<MockDataset> All`
  - `MockDataset? Find(string id)`
  - `MockVersion AddVersion(string id, int fromNumber)`: copies the images (with their captions),
    number = max + 1.
  - `void ToggleNsfw(string id, int number)`
- **The seed values are pinned for the tests:**
  - `anime-girl` "Anime Girl": V1 has 30 images and Nsfw = true; V2 has 41; V3 has 48.
  - In every version, the image at index 1 and index 9 is Blurry and the image at index 4 is a
    Duplicate. Names are `img_001.png` and so on.
  - Two more datasets are the builder's choice (the spec leaves this open). One of them has some
    `Small` images.
- **`MockDatasetSearchSource`:** one `"Dataset"` entry per dataset, with
  `Href = "datasets/" + Id`.
- **`MockupBanner`:** a small strip, `div.mockup-banner`, with the text "Mockup: sample data".
- **`MockNote`:**
  - `public void Show(string action)` renders `div.mock-note` "Mockup: this would {action}" and
    hides it after `[Parameter] TimeSpan Duration` (default 3 s), through `Task.Delay` and
    `InvokeAsync`.
  - A newer note replaces the older one.
- **`ModulePlaceholder`:** `[Parameter] string Title`, `[Parameter] RenderFragment ChildContent`. It
  renders `PageHeader`, `MockupBanner`, an `h1`, the child lines and "Comes in a later slice."
- **The module pages:**
  - **Image Editor:** `[SupplyParameterFromQuery] string? From`. When set, it says
    "Would open {From}".
  - **Settings:** besides its mock lines, it has a real
    `<a href="licenses">Third-party licences</a>`.
  - **The others:** two or three plain lines on what each module will hold.
- **`DatasetList`:**
  - It renders `PageHeader` "Datasets", the banner, and `a.dataset-card` per dataset (name,
    "N versions", latest version's image count), linking to `datasets/{Id}`.
  - A "+ New dataset" card triggers the mock note.
- **`DatasetPage`:**
  - It takes `[Parameter] string Id` and `[SupplyParameterFromQuery] string? Step`. A step that is
    not `images`, `captions` or `train` is treated as `images`.
  - The open version starts at the highest number. It lives in component state, not in the URL.
  - An unknown id renders `PageHeader` "Datasets", the banner, "Dataset not found" and
    `<a href="datasets">Back to datasets</a>`.
  - Otherwise it renders `DatasetHeader` inside `<SectionContent SectionName="header-center">`,
    then the step component for the open version.
- **`DatasetHeader`:** parameters `Dataset`, `Version`, `Step`, `EventCallback<int> OnVersion` and
  `OnNewVersion`, `OnToggleNsfw`.
  - **The crumb:** `span.crumb` "Datasets ›", then `<b>` with the name.
  - **The version button** `button.ver` "V{n} ▾" toggles `div.menu`.
    - The menu has one `div.mi` per version, highest first: "V{n}", `span.cnt` "{count} images",
      `span.chk` "✓" on the open version, and `span.nsfw` "NSFW" where set.
    - Then `div.sep`, then `div.mi.act` "+ New version from V{n}" and `div.mi.act`
      "Mark V{n} as NSFW" (or "Unmark V{n} as NSFW" when set).
    - Picking an entry closes the menu.
  - **The step switch:** `div.seg` with three `a` elements (Images / Captions / Train), linking to
    `datasets/{Id}?step=…`, the open one with class `on`.
- **The new-version note:** after "+ New version", the page shows "V{n} exists until Studio
  closes (mockup)."
- **`ImagesStep`:**
  - `div.grid`: `div.add` "Add images" / "drop · folder · Gallery" (click → note "add images"),
    then `div.thumb` per image, coloured by `Hue`.
    - Classes `warn` / `dup` / `small` carry the marks "blurry" / "duplicate" / "below 1024 px".
    - A click selects a thumbnail (class `sel`).
  - `div.side`:
    - **Check:** rows Images / Blurry / Duplicates / Below 1024 px, counted from the version.
    - **Fix all:** two buttons, each giving a note.
    - **Selected image:** `a.btn.primary` "Edit in Image Editor", linking to
      `image-editor?from={Uri.EscapeDataString(dataset.Name + "/" + image.Name)}`. It is disabled
      (rendered as a `span`) when nothing is selected.
- **`CaptionsStep`:**
  - One row per image: a thumbnail, the name and a `textarea` bound to `Caption`.
  - The side panel has "Auto-caption all" and "Find and replace", both giving notes.
- **`TrainStep`:**
  - A summary: images, "captions done" (non-empty captions), NSFW yes or no.
  - "Export for training" (note), and "Train in AI Toolkit" with `span.tag` "planned" (note).

**Interfaces:**
- Consumes `PageHeader` and the section `"header-center"` (Task 4), `ISearchSource` and
  `SearchEntry` (Task 3).

- [ ] **Step 1: Write the tests**
  - `MockDatasetStoreTests`:
    - `Anime_Girl_seed_matches_the_mockup`: the version counts are 30/41/48, V1 is Nsfw, and V3
      has 2 Blurry and 1 Duplicate.
    - `AddVersion_copies_images_and_numbers_after_the_highest`.
    - `ToggleNsfw_flips_the_flag`.
  - `DatasetPageTests`:
    - Setup: render `DatasetPage` directly, and render `DatasetHeader` directly for the header
      cases (sections need a layout).
    - Register a fresh `MockDatasetStore` per test, and use loose JSInterop.
    - `Opens_the_highest_version_on_the_images_step`: the Check row Images shows "48".
    - `Version_menu_lists_versions_with_counts_tick_and_nsfw`: in `DatasetHeader` for V3, click
      `button.ver`; there are three `.mi` version rows in the order V3, V2, V1; V3 has `.chk`; V1
      has `.nsfw`.
    - `Picking_a_version_switches_the_page`: the `OnVersion(2)` path leads to Check Images "41".
      Drive it through the page's handler by rendering the page inside a minimal test layout with a
      `SectionOutlet`. If bunit does not render sections, call the header's callback through
      `FindComponent<DatasetHeader>()` instead.
    - `New_version_is_added_and_opened`: a V4 with 48 images, and the restart note text is shown.
    - `Nsfw_toggle_flips_the_mark`.
    - `Step_comes_from_the_query`:
      - `?step=captions` gives a `textarea` per image;
      - `?step=train` shows "Export for training";
      - `?step=foo` shows the images grid.
    - `Unknown_dataset_says_not_found`: `Id = "nope"` shows "Dataset not found" and
      `a[href='datasets']`.
    - `Edit_in_Image_Editor_needs_a_selection_and_links_with_the_image`:
      - no `a.btn.primary` at first;
      - click the first `.thumb`;
      - the `href` is `image-editor?from=Anime%20Girl%2Fimg_001.png`.
    - `Mock_button_shows_the_note`: click "Upscale small images"; `.mock-note` says
      "Mockup: this would upscale small images".
  - `MockPagesTests`:
    - `Every_mock_page_shows_the_marker`: a `[Theory]` over the 7 module page types +
      `DatasetList` + `DatasetPage`; `.mockup-banner` text is "Mockup: sample data".
    - `Image_editor_names_the_image_from_the_query`.
    - `Settings_links_to_the_licences`: `a[href='licenses']` exists.
    - `Dataset_list_links_each_dataset`: `a[href='datasets/anime-girl']` exists.
    - `Mock_datasets_are_searchable`: a `SearchIndex` with `PageSearchSource` +
      `MockDatasetSearchSource` finds "Anime Girl".
  - `ShellTests`: `Every_sidebar_entry_has_a_page`:
    - for each non-planned `NavItems.All` href, there is a type in the Electron assembly with a
      `RouteAttribute` whose template is `"/" + href`;
    - plus routes `/licenses` and `/datasets/{Id}`.

- [ ] **Step 2: Run the tests and check they fail**
  - Run: build.
  - Expected: compile errors.

- [ ] **Step 3: Implement the store, the search source, the DI, the shared components and the pages**
  - Implement them as decided.
  - Take the CSS from the mockup's `.grid`, `.add`, `.thumb`, `.side`, `.ver`, `.menu`, `.mi`, `.seg`
    and `.sep` rules.

- [ ] **Step 4: Run all tests and check they pass**
  - Run: build, then `dotnet test DiffusionNexus.Studio.slnx --no-build`
  - Expected: all pass, with 0 warnings.

- [ ] **Step 5: Commit and push**
  - Commit message: `feat: mockup pages -- dataset steps with version menu, module placeholders (#8)`
  - Then push.

### Task 7: On-screen check, docs, PR

**Files:**
- Modify: `CLAUDE.md` (the Studio repo's):
  - a "Shell" section with the layout files, `NavItems` as the one list, the `header-center`
    section, and the mockups folder rule;
  - in the test table, the Electron tests also cover the shell.
- Scratch (not committed): a capture script in the session scratchpad.

- [ ] **Step 1: Run the full verification**
  - Run: `dotnet build DiffusionNexus.Studio.slnx`, `dotnet test DiffusionNexus.Studio.slnx --no-build`,
    `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`, and the script tests loop from `CLAUDE.md`.
  - Expected: 0 warnings, all tests pass, the licence gate passes with no changes (no new packages),
    and the script tests exit 0.

- [ ] **Step 2: Run the app on the BenQ and capture the window**
  - Start `dotnet run --project src/DiffusionNexus.Studio.Electron` in the background.
  - Find the Electron window of **that process** by its exe path, never by name, because the
    owner's own apps may be open.
  - Move it with `SetWindowPos` into the BenQ rectangle that the screen reports in the same process.
  - Capture with `PrintWindow` (flag `PW_RENDERFULLCONTENT` = 2), after
    `SetThreadDpiAwarenessContext(-4)`.
  - If a capture is blank (the window is covered), read the state through the app's local URL
    instead, and tell the owner. Do not bring the window forward without asking.
  - Get these states and save the PNGs in the scratchpad:
    1. the open sidebar on `/datasets/anime-girl`;
    2. the same, collapsed;
    3. the version menu open;
    4. the search palette with "an" typed;
    5. `/updates`.
    - Drive the states by URL and clicks through UIA, or ask the owner to click if UIA cannot
      reach them.
  - Check by eye:
    - the caption buttons sit over the header's right end;
    - the window drags by the header;
    - the burger and search do not drag;
    - the Updates page looks right in the new colours.
  - Expected: five PNGs that match the spec. Fix what does not match, re-run the Task 4–6 tests,
    and commit as `fix: …`.

- [ ] **Step 3: Update `CLAUDE.md`, then commit and push**
  - Commit message: `docs: CLAUDE.md -- the shell, NavItems, the mockups folder rule (#8)`
  - Then push.

- [ ] **Step 4: Open the PR**
  - Run: `gh pr create --base main --head feature/app-shell --title "App shell with mockup pages (#8)"`
  - The body says:
    - what is real and what is mock;
    - `Closes #8`;
    - the test counts;
    - the rulings;
    - that `IStudioSettingsStore.SaveAsync` became `UpdateAsync`.
  - Then send the five screenshots to the owner with SendUserFile.
  - Expected: a PR URL. Do not merge: the owner gives the go after up to 3 review rounds.
