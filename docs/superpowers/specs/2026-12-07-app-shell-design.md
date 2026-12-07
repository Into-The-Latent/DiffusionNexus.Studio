# DiffusionNexus Studio, slice 2: the app shell, with mockup pages

Date: 2026-12-07. Status: draft, for the owner's approval.

## Intent

Slice 1 left Studio with a top bar and two pages (Updates, Licences). Before the old app's data is
migrated (the next slice after this one), the owner wants to **see the new app's look and layout in the
real Electron window**: "I like the current hamburger design. I want to see what Blazor / Electron can do
to keep the style." The owner also asked for the old layout to be improved where it falls short.

The layout was worked out with clickable HTML mockups (the latest is `shell-v4.html`, not committed;
its decisions are written out below). This slice builds that layout as real, tested code.

- **Real and kept:** the frame every later slice builds into. That is the window, the one-row
  header, the hamburger sidebar, the search, the footer and the Updates page in its new place.
- **Mockups:** the module pages. They run on made-up data and are clearly marked as mockups. Later
  slices replace them one at a time with the real thing.

## Goals

- Studio opens to a window that looks and works like the approved mockup (see "The layout").
- Every sidebar entry leads somewhere. Real pages work as before. Mock pages show what the module
  will look like, with enough clicking to judge the flow: dataset steps, the version menu,
  collapsing the sidebar, search.
- The Updates page works exactly as in slice 1, inside the new shell, and the sidebar shows when an
  update is waiting.
- The shell's behaviour is covered by bunit tests, and the build stays green with 0 warnings.

## Non-goals (this slice)

- **No real module features.** Nothing in this slice reads datasets, images, LoRAs, the gallery
  or workflows from disk, and no page writes anything except the settings file.
- No database and no migration of `Diffusion_Nexus-core.db`. That is the next slice.
- **No community links from the SDK.** The icons are placeholders; the operator-edited list (the
  old app's 4 slots + "More") comes later.
- No Canvas: it is outside the Phase 1 scope and does not appear anywhere.
- No hidden-features toggle (the old app's 0.15-opacity checkbox).
- No light theme, no window size/position memory, no localisation.
- No release: no Preview is cut for this slice unless the owner asks for one.

## Anti-goals (a failure even if it technically works)

- **A mock page that can be mistaken for a working feature.** Every mock page carries a visible
  "Mockup: sample data" marker, and every button on it says what it would do without pretending
  it did it.
- **The update flow broken by the move.** The channel radios, "Check now", "Restart and install"
  and the startup check behave exactly as in slice 1. Slice 1's update tests still pass unchanged,
  apart from the page's route.
- **A window that cannot be moved or closed.** The header is the window's title bar: it must stay
  draggable and the Windows caption buttons (minimise, maximise, close) must stay visible and
  clickable on every page.
- **Mock code that leaks into real code.** Mock data and mock pages live in their own folder and
  namespace, and nothing outside that folder refers to them, apart from the routes and the sidebar
  entries pointing at the pages.

## Approaches considered

- **A. Real shell, mock pages (picked by the owner).** The shell is built once, properly, because
  every later slice needs it. Only the module pages are throwaway.
- **B. A quick throwaway spike of everything.** Faster on screen, but the shell would be built a
  second time. Not picked.
- **C. Put the HTML mockup into the app as is.** Shows nothing the browser doesn't already show: no
  real title bar, no real navigation, no real Updates page. Ruled out.

## Decided

### The window

- **The title bar is the app's header.** `BrowserWindowOptions.TitleBarStyle = hidden` plus
  `TitleBarOverlay { Color = #181818, SymbolColor = #e6e6e6, Height = 38 }`: Windows draws its own
  caption buttons over the right end of the header. Both are in ElectronNET.API 0.5.2.
- The header has `-webkit-app-region: drag`. Everything clickable in it (hamburger, crumb,
  version menu, step switch, search) is `no-drag`. The header keeps the overlay's width free on
  the right: CSS `env(titlebar-area-width)`, with a fixed 138 px fallback.
- The window options move out of `Program.cs` into a static `MainWindowOptions.Create()` in
  `Services/`, so a test can check the overlay settings. `Program.cs` calls it.
- Size: 1280 × 800 default, minimum 1000 × 650. The default grows from 1100 × 800 because the
  sidebar and the dataset page's side panel need the room; the minimum still fits a 1366-wide
  laptop.

### The layout

One header row (38 px), sidebar left, content right, a footer of 22 px.

```
┌───────────────┬────────────────────────────────────────────────────────────┬──────────┐
│ ≡ DiffusionNexus │ Datasets › Anime Girl [V3 ▾] (Images|Captions|Train)  [Search… Ctrl K] │ — ☐ ✕ │
├───────────────┼────────────────────────────────────────────────────────────────────────┤
│ TRAIN          │                                                                        │
│  Datasets      │                     page content                                       │
│  Training  planned                                                                     │
│ LIBRARY        │                                                                        │
│  LoRA Viewer   │                                                                        │
│  Gallery       │                                                                        │
│  Image Comparer│                                                                        │
│ CREATE         │                                                                        │
│  Image Editor  │                                                                        │
│  Workflows     │                                                                        │
│ ───────────    │                                                                        │
│  Installer Manager                                                                      │
│  Updates   (1) │                                                                        │
│  Settings      │                                                                        │
│  ▶ ☕ 💬 ⋯      │                                                                        │
├───────────────┴────────────────────────────────────────────────────────────────────────┤
│ ● Ready   No downloads running                                          v0.2.0          │
└──────────────────────────────────────────────────────────────────────────────────────────┘
```

- **Colours** (from the mockup, close to the old app's #1E1E1E / #252526): pane and header
  `#181818`, content `#232324`, lines `#333`, text `#e6e6e6`, muted `#9a9a9a`, accent teal
  `#1fb8a6` (as the installer and slice 1). Slice 1's `app.css` variables are replaced by these;
  the Updates and Licences pages are restyled to match.
- **Icons:** inline SVG line icons, 18 px, `stroke: currentColor`, as in the mockup. They are
  hand-drawn paths, not an icon library, so no new package and no licence entry.
- **Sidebar:** 220 px open, 56 px collapsed, width animated 0.18 s. The hamburger in the header
  toggles it. Collapsed, only the icons show; each entry keeps its name as a tooltip (`title`).
  - Groups, in this order: **Train** (shown in accent colour: the app's core),
    **Library**, **Create**.
  - Then a bottom block: Installer Manager, Updates, Settings, community icons.
  - Entries: Train → Datasets, Training (dimmed, "planned" tag: the AI Toolkit integration);
    Library → LoRA Viewer, Gallery, Image Comparer; Create → Image Editor, Workflows.
  - The selected entry has a teal tint and a 3 px teal bar on its left.
  - "Training" is shown but not reachable (my call): it is not a link, search does not list it, and
    there is no `/training` page. `NavItems` marks it as planned. The AI Toolkit slice gives it a
    real page.
- **The collapsed state is remembered** in the settings file. `StudioSettings` gets
  `SidebarCollapsed` (default `false`); a settings file from slice 1 without it loads as `false`,
  not as a reset.
- **Updates badge:** the Updates entry shows a teal "1" while `UpdaterLog.UpdateAvailable` is
  true. The sidebar listens to `UpdaterLog.Changed`. Collapsed, the badge becomes a teal dot on
  the Updates icon (my call). The mockup hid it, but with Updates no longer the start page the
  badge is the only sign of a waiting update, and the collapsed state is remembered.
- **Community icons:** four placeholders (video, coffee, chat, more), not clickable, tooltip
  "Community links come in a later slice". Hidden when collapsed.
- **Footer:** a status line. This slice fills in only the left text "Ready" and the app version
  on the right (`AppVersion.Display`). The middle ("No downloads running") is mock text and is
  marked as such in the code.
- **Start page:** `/` redirects to `/datasets`. Train is the first group, so the app opens there.

### The header: page-owned middle part

The header's middle part belongs to the page. The layout has a Blazor `SectionOutlet`
("header-center"), and each page fills it with a `SectionContent`. This uses the built-in
`Microsoft.AspNetCore.Components.Sections`, so no new package is needed.

- A page without its own header content shows just its title as the crumb.
- The dataset page puts the crumb `Datasets › <name>`, the version menu and the step switch
  there.

### Search (Ctrl K)

- The header search box and Ctrl K both open a palette: an overlay under the box with a text field
  and a result list.
- It finds **pages**: every sidebar entry plus Licences. It also finds **mock datasets** by name.
  Matching is case-insensitive "contains".
- ↑ ↓ move, Enter opens, Esc closes, and a click outside closes.
- The result list comes from one `SearchIndex` service. Pages register as real entries; the mock
  datasets register from the mockup folder, so a real dataset source replaces them later without
  changing the palette.
- Ctrl K is caught by a small JS handler in `wwwroot/` that calls into .NET. That is the only
  JavaScript this slice adds.

### Pages

| Route | Page | Real or mock |
|---|---|---|
| `/` | redirect to `/datasets` | real |
| `/datasets` | dataset list: cards with name, version count, image count, "+ New dataset" | mock |
| `/datasets/{id}` | dataset page, steps Images / Captions / Train, version menu | mock |
| `/lora-viewer`, `/gallery`, `/image-comparer`, `/image-editor`, `/workflows`, `/installer-manager`, `/settings` | placeholder: title, two or three lines on what the module will hold, "Mockup: comes in a later slice" | mock |
| `/updates` | slice 1's Updates page, moved from `/` | real |
| `/licenses` | slice 1's Licences page | real |

- **Settings placeholder:** besides its mock text, it has a real link to Licences. The top bar's
  "Licences" link is gone with the top bar.
- **The dataset page** (as `shell-v4.html`):
  - **Version menu** in the header: "V3 ▾" opens a list of versions with image count, a tick on
    the open one and an NSFW tag where set, then "+ New version from V3" and "Mark V3 as NSFW".
    - Picking a version switches all three steps to it.
    - "+ New version" adds a version to the in-memory mock and opens it. It is gone after a
      restart, and the page says so.
    - "Mark as NSFW" toggles the tag in memory.
  - **Step switch** in the header: a segmented control Images / Captions / Train. The chosen step
    is in the URL (`?step=images|captions|train`, default `images`), so the back button works.
  - **Images step:**
    - a grid with an "Add images" tile ("drop · folder · Gallery"), then the thumbnails;
    - some thumbnails carry a "blurry" or "duplicate" mark;
    - a side panel (230 px): **Check** (images, blurry, duplicates, below 1024 px); **Fix all**
      ("Crop / scale to buckets", "Upscale small images"); **Selected image** ("Edit in Image
      Editor", which opens `/image-editor?from=<dataset>/<image>`, where the placeholder names
      that image).
    - The thumbnails are CSS gradient tiles, not image files: no binary assets in this slice.
  - **Captions step:** a list of image rows, each with its caption in a text box (editable in
    memory); a side panel with "Auto-caption all" and "Find and replace", both mock.
  - **Train step:** a summary of the open version (images, captions done, NSFW), "Export for
    training" and "Train in AI Toolkit" (tag "planned"), both mock.
- **Mock buttons:** a click shows a short note at the bottom, "Mockup: this would <action>",
  for 3 s. No button does nothing silently.
- **Image Editor lives under Create**, not as a dataset tab. That is the owner's decision in the
  mockup round: the dataset page reaches it through "Edit in Image Editor".

### Code layout

- **Real shell:** `Components/Layout/` (`MainLayout`, `Sidebar`, `SearchPalette`, `Footer`) and
  `Services/` (`MainWindowOptions`, `SearchIndex`, `NavItems`: the one list of sidebar entries
  that the sidebar and the search both read).
- **Mockups:** everything in `Components/Mockups/` (pages) and `Mockups/` (the in-memory
  `MockDatasetStore`, registered as a singleton). Namespace `DiffusionNexus.Studio.Electron.Mockups`.
  The mock pages share one `MockupBanner` component (the marker) and one `MockAction` helper (the
  note).
- The mock services are registered by one `AddStudioMockups()` call from `Program.cs`, and
  `DependencyInjectionTests` builds the container with it too.
- The mockup HTML is git-ignored; its absolute path is
  `E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\2044-1796649258\content\shell-v4.html`.
  This document is the authority; the mockup only shows the look.
- **Settings:** `StudioSettings` gains `SidebarCollapsed`. `IUpdateChannelService` is not the place
  for it, so a small `IShellSettings` service (Core, beside the channel service) loads and saves
  it through the same `IStudioSettingsStore`. A save failure keeps the in-memory state and is
  ignored, as with the channel.
  - The channel service and the shell settings service write the same file. They must not
    overwrite each other's field: each loads, changes its own field and saves under one shared
    lock.
  - A missing or invalid `sidebarCollapsed` value loads as `false` and does not count as a reset
    (no "settings were reset" message).
  - The collapsed state is read before the first render, so the sidebar does not flash open and
    then collapse.

### Tests

- **bunit:**
  - the sidebar renders the groups and entries in the decided order, with Training dimmed and not
    a link, the Updates badge (a dot when collapsed) following `UpdaterLog`, and collapse toggling
    and saving;
  - the search palette: filtering, keys and navigation, and no Training entry;
  - the dataset page: version switch, new version, NSFW toggle, step switch from the query string;
  - every mock page shows the mockup marker;
  - `/` redirects to `/datasets`.
- **Unit:**
  - `MainWindowOptions.Create()` sets the hidden title bar, the overlay values and the sizes;
  - `SearchIndex` matching;
  - Core: `SidebarCollapsed` round-trips, a slice-1 file loads with `false`, and two services
    saving one after the other keep both fields.
- **Slice 1's tests** keep passing; the Updates page tests only change the route.
- **On screen:** the owner judges the look. I run the app on the BenQ, capture the window with
  PrintWindow (never a screen region) and send the owner screenshots of: the open sidebar, the
  collapsed sidebar, the version menu, the search palette and the Updates page.

### Delivery

- One issue in `Into-The-Latent/DiffusionNexus.Studio` ("App shell with mockup pages") and one PR
  from `feature/app-shell` into `main`, with up to three review rounds before asking to merge.
- Licence gate: no new packages are expected. If one turns out to be needed, it goes through the
  gate and is named in the PR.

## Left to the builder

- Exact SVG paths, spacing and font sizes, within the mockup's look.
- The mock data itself: three datasets, a few versions each, about 20–50 images per version, and
  some marked blurry or duplicate.
- The wording of the module placeholders, in plain language, two or three lines each.
- How the step switch and version menu are split into components.
