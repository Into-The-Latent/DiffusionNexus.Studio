# Gallery: drag pictures out into other programs (#81)

Plan for issue #81 of `Into-The-Latent/DiffusionNexus.Studio`, milestone "Gallery". One issue, one PR, branch
`feature/81-gallery-drag-out` from `origin/main`.

## Goal

The user presses the mouse on a tile of the Gallery's grid and drags it out of Studio: into an Explorer folder, onto the desktop,
into ComfyUI, into any program that takes files. What arrives there is the file itself (the same bytes, the same name), so a
picture dragged into ComfyUI loads its workflow. A drag that starts on a selected tile takes the whole selection.

## What exists today (read before you start)

- `src/DiffusionNexus.Studio.Electron/Components/Grid/SelectableGrid.razor`: the shared grid. `RenderTile` (about line 190) draws
  one tile as `div.sgrid-tile` with `@onclick` and `@ondblclick`. It has no drag of any kind.
- `src/DiffusionNexus.Studio.Electron/Components/Pages/Datasets/DatasetThumb.razor`: the tile's picture is an `img` with
  `draggable="false"`. That stays: the browser's own picture drag would hand over the small preview, not the file.
- `src/DiffusionNexus.Studio.Electron/Components/Pages/Gallery/GalleryPage.razor`: `CopyAsync` (#79) is the pattern for "the
  selected files go to another program": `Session.Selection.SelectedInOrder`, `item.Key` is the file's full path.
- `src/DiffusionNexus.Studio.Electron/Services/Gallery/GallerySession.cs`: `OnlyShown(items)` leaves what the content mode, the
  filters and the search still show; `IsListed`; `GalleryItem.IsBlurred`.
- `src/DiffusionNexus.Studio.Electron/Services/Viewer/IClipboard.cs`: `ElectronClipboard` is the pattern for a service that reaches
  the desktop: an interface, an Electron class with a "Studio has a window" guard and injectable seams, a Null class, and the
  registration in `Services/HostServiceCollectionExtensions.cs` by `ElectronDetection.IsActive`.
- `src/DiffusionNexus.Studio.Electron/Services/Datasets/DatasetPreviews.cs`: `GetAsync(media)` gives the path of the small preview
  picture of a file (null: none).
- `src/DiffusionNexus.Studio.Electron/wwwroot/shell.js` lines 19-20: `dragover` and `drop` on the window are prevented, so a file
  dropped onto Studio never makes it navigate. That stays as it is.
- Electron.NET 0.7.0 (`ElectronNET.Core`) has no call for a file drag. It has the **host hook**: own JavaScript that runs in
  Electron's main process and is called from .NET with `ElectronNET.API.Electron.HostHook.Call(name, args…)`. Studio has no host
  hook yet. How the package builds one: `%USERPROFILE%\.nuget\packages\electronnet.core\0.7.0\build\ElectronNET.LateImport.targets`
  (lines 14-40, 183-330, 378-400) and `ElectronNET.MigrationChecks.targets` (check 6); the default hook that a custom one replaces:
  `…\electronnet.core\0.7.0\.electron\ElectronHostHook\index.js` and `connector.js`; how it is loaded: `…\.electron\main.js`
  (search `electron-host-hook`).
- `CLAUDE.md` of the repo, parts "The shell", "Gallery" and the rules for SFW mode.

## Decisions (all decided; do not reopen)

1. **The drag is Electron's own file drag**, `webContents.startDrag({ file, files, icon })`, called in Electron's main process.
   Reason: it is the only way that hands over several real files to every program. Ruled out: the browser's picture drag (one
   file, and it is the preview), a `DownloadURL` drag (one file only), a drag started by the .NET process through Windows
   (another process than the window that has the mouse).

2. **Studio gets a host hook, in "committed JavaScript" mode.** Folder `src/DiffusionNexus.Studio.Electron/ElectronHostHook/`
   with `index.ts`, `connector.ts`, `index.js`, `connector.js`, `package.json` (and `tsconfig.json` only if the package's check 6
   warns without it). `TypeScriptCompileBlocked` is `true` in the project file, so the build compiles nothing and packs the
   committed `.js` files. Reason: no new package, no npm step, no TypeScript compiler in the build or on GitHub. Ruled out:
   compiling the hook during the build (needs `Microsoft.TypeScript.MSBuild` and npm packages; a new library is the owner's
   decision and is not asked for here).
   - The package counts `.ts` files to see a custom hook, so they must exist. **Each `.ts` file is byte for byte the same as
     its `.js` twin**: plain CommonJS JavaScript (`require`, `exports`), first line `// @ts-nocheck`, no type annotations. A
     unit test compares the pairs, so they cannot drift.
   - `connector.js` is the package's default connector, kept as it is. `index.js` exports `HookService` as the default does and
     registers exactly one event in `onHostReady`.
   - `package.json` names `electron-host-hook`, `main: index.js`, and declares only what the default hook needs at run time
     (`socket.io`, which the host installs already). No dev dependency.
   - The build must stay at 0 warnings (no `ELECTRON010`/`ELECTRON011`), and the licence gate must stay green. The gate reads
     Node packages from a committed inventory: do not refresh or edit that inventory. If the gate now counts a package it did
     not count before, or asks for the inventory to be refreshed, stop and report: do not add an exception.

3. **The hook's one event: `dnx-start-drag`**, arguments `(files, iconDataUrl)`.
   - It takes the window that has the focus (`BrowserWindow.getFocusedWindow()`); none: it does nothing.
   - It checks its input itself: `files` is an array of 1 to 5,000 strings, each an absolute path of a file that exists
     (`path.isAbsolute`, `fs.statSync(...).isFile()`); files that do not pass are left out; none left: nothing happens.
   - `icon` is `nativeImage.createFromDataURL(iconDataUrl)`; if that is empty, a 1×1 transparent picture made in the hook.
   - `webContents.startDrag({ file: files[0], files, icon })` in `try/catch`; an error is written with `console.error` and
     nothing else happens. The hook answers nothing: .NET calls it with `HostHook.Call`, never `CallAsync` (a call without an
     answer cannot hang).
   - The page never names a path: only .NET decides which files go.

4. **The .NET side: `IFileDrag`** in `Services/Gallery/` (interface, `ElectronFileDrag`, `NullFileDrag`), built like
   `IClipboard`/`ElectronClipboard`: `bool Start(IReadOnlyList<string> paths, byte[] picturePng)`; `ElectronFileDrag` asks
   "Studio has a window" first (the same check as `ElectronClipboard.HasWindow`; move it to one shared place instead of copying
   it) and has internal seams for the window check and the call, so tests never reach Electron. Registered in
   `HostServiceCollectionExtensions` by `ElectronDetection.IsActive`. It never throws; false: no drag was started.

5. **Which files a drag takes.**
   - The tile under the mouse is selected: the whole selection, in the grid's order (`Session.Selection.SelectedInOrder`),
     through `Session.OnlyShown`. The dragged tile's file comes first in the list handed over, the others keep their order.
   - It is not selected: only that file. The selection does not change.
   - What SFW mode hides, a filter hides or the search hides is never part of a drag (`OnlyShown`), and a file that is not
     listed any more is not either.
   - A file that SFW mode blurs (nobody has checked it) **is** dragged: it is shown, it is the user's file, and Ctrl+C and
     "Show in Explorer" reach it as well. Only its picture must not appear (decision 6).
   - Nothing is copied, moved or changed in the gallery by a drag. What the target program does with the files is its business:
     Explorer copies or moves by its own rules; a file that Explorer moved away shows as gone at the Gallery's next look, as
     any file that left.
     **Corrected after review round 1 (2026-12-23):** Explorer cannot move them. Electron's file drag allows only a copy or a link, by its source,
     so the files stay in the gallery, also with Shift.

6. **The drag picture** is made in .NET with SkiaSharp (already a package of the project), new class
   `Services/Gallery/DragPicture.cs`: a PNG of 96×96 px.
   - It shows the dragged tile's small preview (`DatasetPreviews.GetAsync`), cropped to the square, with a 1 px light edge.
   - More than one file: a round badge bottom right with the number (`LibraryText.Number`; over 999: "999+").
   - A plain dark square with a white picture sign (drawn with Skia, no asset file) instead of the preview when: the file is
     blurred, it is a video without a preview picture, there is no preview, or the preview is not there within 150 ms.
     **A blurred file's picture is never in the drag picture.**
   - Making it may take at most 150 ms in all: the mouse is down while it is made.

7. **The grid.** `SelectableGrid` gets one optional parameter `OnDragOut` (`EventCallback<TItem>`). Only when it is set, a tile
   carries `draggable="true"`, `@ondragstart` and `@ondragstart:preventDefault` (the browser's own drag is cancelled; Electron's
   takes over). Without it the grid's markup is exactly as before, for every other page. A drag does not select, open or
   deselect anything: check that the click that the browser may still send after a cancelled drag does not change the selection
   (`IgnoresClick` is the existing door for such a rule).
   - Tools on a tile (star, "Show", checkbox) do not start a drag: a drag that starts on one of them is ignored.
   - The Gallery's Showcase layout uses the same grid and gets the same drag.

8. **The page.** `GalleryPage.DragOutAsync(GalleryItem item)`: works out the files (decision 5), makes the picture (decision
   6), calls `IFileDrag.Start`. No note on success. When nothing could be started although Studio has a window, nothing is said
   either (a drag that does not start is its own message).
   - Double start: while one `DragOutAsync` runs, a second one is ignored.

9. **No logging.** Studio's own code writes no log anywhere today (only the framework's lines go to the console), and a log
   for Studio is not part of this issue. Do not add an `ILogger` use for the drag. The hook's `console.error` on a failed
   `startDrag` stays: it lands in Electron's own output. Say in "As built" that a drag that does not start leaves no trace.

## Out of scope

- The viewer. Its picture is drawn as a background and a drag on it is for panning; no drag out there.
- Dropping onto Studio's own pages (for example onto a dataset). "Add to dataset…" (#80) is the way.
- Preview pictures for videos (#93).
- Anything but Windows.

## Tasks

Each task: build with `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), run the tests named, commit, push.

### Task 1: the host hook, proven in the build output

Depends on: nothing. Do this first, alone: everything else is worthless if the hook does not reach the app.

- Add `ElectronHostHook/` as decided in 2 and 3, and `TypeScriptCompileBlocked` in
  `DiffusionNexus.Studio.Electron.csproj`, with a comment that says why (the style of the comments there).
- Test (xUnit, `tests/DiffusionNexus.Studio.Electron.Tests`): every `.ts` in the hook folder has a `.js` twin with the same
  bytes; `index.js` registers `dnx-start-drag` and nothing else.
- **Check:** after `dotnet build -c Debug` and `-c Release` of the Electron project, the file
  `bin/<cfg>/net10.0/win-x64/.electron/ElectronHostHook/index.js` contains `dnx-start-drag`, and so does the copy the host
  loads (`.electron/node_modules/electron-host-hook/index.js`; read `main.js` and the targets to see which one it is). Show
  both paths and a `grep -c` in the report.
- **Check:** the hook's logic runs in plain Node without Electron: a script in the scratch folder loads `index.js` with a fake
  `electron` module (use `Module._load` or `require.cache`) and a fake socket, fires `dnx-start-drag` and shows that (a) with a
  focused fake window `startDrag` gets exactly the existing files, (b) a relative path, a folder and a missing file are left
  out, (c) no focused window: nothing, (d) `startDrag` throwing does not escape. Node is on this PC (`node --version`); if it
  is not, say so and skip this check, do not install anything.
- **Check, only if it has no side effect:** read `Scripts/` and `CLAUDE.md` to find how the packaged app is made. If there is
  a way to pack into a scratch folder that changes no version, commits nothing, publishes nothing, touches no shortcut and no
  folder outside the scratch folder and the worktree's `bin`/`obj`, do it once and show that the packed `app.asar` contains
  `dnx-start-drag` (a `grep -c` on the file is enough). **Never run `Scripts/build.ps1`.** If you are not sure it is free of
  side effects, do not run it and say so.
- If the hook cannot be brought into the build output this way (the package wants a compile step after all, warnings cannot
  be avoided, the licence gate counts new packages): **stop and report**, with what you saw. Do not switch to another way.

### Task 2: `IFileDrag` and the drag picture

Depends on: 1.

- `IFileDrag`, `ElectronFileDrag`, `NullFileDrag`, registration (decision 4). `DragPicture` (decision 6).
- Tests: no window, no call; the call gets the paths in order and the picture as a `data:image/png;base64,` URL; an exception
  from the call gives false. `DragPicture`: 96×96 PNG; badge only over one file; the plain picture for blurred, for no preview
  and for a preview that takes longer than the limit (prove "never the blurred file's picture" by pixels: a preview of one
  solid colour must not be found in the result).

### Task 3: the grid and the page

Depends on: 2.

- `SelectableGrid.OnDragOut` (decision 7), `GalleryPage.DragOutAsync` (decisions 5, 8, 9).
- Tests (bunit; follow `GalleryPageTests` and its helpers `Press`/`Do`, and `SelectableGridTests`): a grid without `OnDragOut`
  has no `draggable` attribute anywhere; a drag on a selected tile hands over the whole selection with the dragged file first;
  on an unselected tile only that file, and the selection is as before; a file SFW mode hides is never handed over (select in
  NSFW mode, switch, drag); a blurred file is handed over with the plain picture; a drag changes nothing in the list, the
  selection or the favorites; a second drag while one runs is ignored; a drag that starts on the star or on "Show" starts
  nothing.
- For each rule of decision 5 and 6, one mutation (break the product code, see the test fail, take it back). Table in the
  report.

### Task 4: headless check, documents

Depends on: 3.

- Headless check as for #79 and #80 (the scripts and the way are described in `CLAUDE.md` and the milestone design's "As
  built" parts): the built exe from a copy of the build output, `DIFFUSIONNEXUS_STUDIO_DATA` set for that process only to a
  scratch folder `…\scratchpad\g81`, generated pictures only. Show: tiles are `draggable` in Grid and Showcase; a
  `dragstart` sent to a tile leaves the page as it was (no navigation, no console error, selection unchanged); the toolbar and the other pages' grids have no `draggable`. Screenshots of the page into
  `…\scratchpad\g81\shots`.
- `CLAUDE.md` ("Gallery") and the "As built" part for #81 in
  `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`: the rules above, and plainly **what was never exercised**:
  the drag itself in Studio's real window, into Explorer and into ComfyUI.

## Done means

All four tasks committed and pushed, build 0 warnings, all tests green, licence gate green, the checks of task 1 shown. No
pull request: the session that handed this over opens it.
