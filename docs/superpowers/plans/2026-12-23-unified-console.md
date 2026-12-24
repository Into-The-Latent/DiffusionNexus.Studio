# Studio: the Unified Console, a log you can read and export (#99)

Plan for issue #99 of `Into-The-Latent/DiffusionNexus.Studio` (no milestone). One issue, one PR, branch
`feature/99-unified-console` from `origin/main`.

## Goal

Studio's own code writes no log today. When something hangs or fails without an error on the screen, nothing says which
step worked last. After this, every feature writes its working steps with timings into one log; the user reads it in a
drawer above the status bar on any page, copies or exports it, and it is also kept in a file that survives a crash. The
next feature ("Check my pictures", #82) is the first that is built with it from its first line.

## Decided by the owner (2026-12-23)

- **Where it sits:** a drawer above the status bar, as in the old app, opened by a button "Console" in the status bar with
  the number of warnings and errors beside it.
- **SFW mode:** every line has a plain message that holds no name, and apart from it details (names, paths, error texts).
  While SFW mode is on, the screen shows only the messages. The details stay in the log file and in an export.

## What exists today (read before you start)

- **Old app, read-only reference** (`E:\Repos\DiffusionNexus`): `DiffusionNexus.Domain/Services/UnifiedLogging/`
  (`IUnifiedLogger`, `LogEntry`, `LogLevel`, `LogCategory`), `DiffusionNexus.Infrastructure/Services/UnifiedLogger.cs`,
  `DiffusionNexus.UI/ViewModels/UnifiedConsoleViewModel.cs` (export format at about :502-536),
  `DiffusionNexus.UI/Views/Controls/UnifiedConsoleView.axaml`, `StatusBarControl.axaml`. It is the model for the look and the
  export, not for the code.
- **Logging in Studio:** nothing but two filters in `src/DiffusionNexus.Studio.Electron/Services/
  HostServiceCollectionExtensions.cs` (EF Core and ASP.NET Core at Warning; `DependencyInjectionTests` wants exactly these
  two rules and none for `Microsoft.Hosting.Lifetime`) and `Updates/UpdaterLog.cs` (its own list for the Updates page;
  leave it). `Program.cs` uses `WebApplication.CreateBuilder`, so the framework's default providers are there. In the
  installed app nobody reads the .NET part's console.
- **The shell:** `Components/Layout/MainLayout.razor` (`.app` column: `header.bar`, `.body` with `Sidebar`, `main.content`
  and the `DownloadsPanel`; the docked viewer overlay; `ShellFooter`), `ShellFooter.razor` with `DownloadsFooterCell.razor`,
  `Services/Downloads/DownloadsPanelState.cs` (scoped: one per window; the pattern for a panel's state),
  `Components/Downloads/DownloadsPanel.razor` (subscribe, `InvokeAsync(StateHasChanged)`, unsubscribe). `wwwroot/app.css`:
  footer 22 px, header 38 px, the docked viewer covers `top: 38px; bottom: 22px`. There is no bottom drawer yet.
- **Paths:** `StudioPaths` in `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs` (static properties; none creates a
  folder; a test run sets `DIFFUSIONNEXUS_STUDIO_DATA`). `DependencyInjectionTests` build the real container with the real
  `StudioPaths`: constructing a service must never create a file or folder.
- **Keys:** `IApiKeys.GetAsync` (`Core/Settings/ApiKeys.cs`) is the only way to a plain key; keys are always sent as a
  header. `CLAUDE.md`: "A plain key never reaches HTML, a log line, a URL, an exception message or a `ToString()`."
  Electron.NET passes `/electronAuthToken=…` on the .NET part's command line.
- **SFW mode:** `IContentModeService`, `ContentRules`, `NsfwMask`.
- **Desktop:** `IClipboard.SetTextAsync`, `IDesktopShell.PickSaveFileAsync(title, fileName, extension)`, `OpenFolderAsync`,
  `ShowItemInFolderAsync`; `Components/Pages/Datasets/ExportDialog.razor` shows how a page writes a file the user chose.
- **The long jobs that get lines first** (decision 9): `Data/Store/StudioDatabase.cs`, `Data/Legacy/LegacyImportService.cs`
  and `LegacyImporter.cs`, `Downloads/DownloadQueue.cs`, `Electron/Services/Gallery/GalleryList.cs` and `GallerySession.cs`,
  `Core/Datasets/DatasetImport.cs`, `Electron/Services/Gallery/IFileDrag.cs`, `Electron/Services/DesktopShell.cs`,
  `Electron/Services/RecycleBin.cs`, `Electron/Services/Library/LibraryImageEndpoint.cs`, `LibraryStartup.cs`. Several
  comments there say "there is no log yet".
- `CLAUDE.md`: "The shell", the rules for keys, for SFW mode and for tests. It says in two places that Studio has no log;
  both go.

## Decisions (all decided)

1. **Features log through .NET's own logging** (`ILogger<T>` from `Microsoft.Extensions.Logging`), and Studio adds one
   provider that feeds the console and the file. Reason: it is the framework's way, the framework's own warnings and errors
   (a page that crashed, a database warning) arrive in the same log without extra work, and tests pass a stand-in. No
   Serilog and no other logging library. Projects that do not have it yet reference
   `Microsoft.Extensions.Logging.Abstractions` in the version family of the `Microsoft.Extensions.*` packages already used
   there (it is part of .NET and already ships with Studio through ASP.NET Core and EF Core); nothing else new. The licence
   gate must pass by itself (MIT); regenerate the notices and the inventory.

2. **A line is a message and, apart from it, details.**
   - **Message:** fixed words and numbers only ("3 pictures could not be read", "The library opened in 0.4 s"). Never a
     file name, a path, a title, a URL, a search text, a server's answer or an exception's text.
   - **Detail:** everything that comes from outside: names, paths, URLs, exception type, message and stack.
   - Studio's code logs through a small set of helpers in Core (extension methods on `ILogger`; names as the code base
     names things), which keep the two apart: info, warning, error (with an optional exception and optional detail), debug,
     and a **step** helper that measures: it writes "X: done in 2.1 s" (with an optional result such as "5,300 files"),
     "X: failed after 2.1 s" with the exception as detail, or "X: stopped after 2.1 s". The clock is injectable
     (`TimeProvider`) for tests.
   - A line that does **not** come through these helpers (the framework's own, or a library's) is treated as all detail:
     its message is only its source and level in fixed words (for example "ASP.NET Core reported an error."), its text and
     exception are the detail.
   - A durations format in one place: under 10 s one decimal ("2.1 s"), then whole seconds, then "3 min 20 s".

3. **Secrets never get in.** One redactor (Core), applied by the provider to message, detail and exception text before a
   line is kept or written:
   - every value registered as a secret is replaced by `***` wherever it appears (the plain keys: whoever hands one out
     through `IApiKeys.GetAsync` registers it first);
   - by pattern, whatever its value: `token=`, `key=`, `api_key=`, `apikey=`, `access_token=` in a URL or text,
     `Authorization: …`, `Bearer …`, `ApiKey …`, and `electronAuthToken=…`.
   - Tests for each, also inside an exception's text and inside a longer URL.

4. **The store** (singleton, Core): the last 5,000 lines in memory (oldest dropped), thread-safe, with an event that says
   "something was added" and the numbers of warnings and errors since the start or since the user's last "Clear". Each line:
   time (kept as UTC, shown local), level (Debug, Info, Warning, Error), source (the short name of the logging class),
   message, detail. Adding a line never throws and never blocks on the file.

5. **The file.**
   - Folder `StudioPaths.LogsFolder` (`<data>\logs`), one file per local day, `studio-YYYY-MM-DD.log`, appended to. When a
     day's file passes 20 MB the day goes on in `studio-YYYY-MM-DD_2.log`, and so on. At start, files older than 7 days are
     deleted, and the oldest beyond 200 MB in all.
   - **Written only after the host said so.** `Program.cs` starts the file writer once, before the library is opened;
     merely resolving the services (the tests' container) writes nothing and creates no folder. A test run of the app
     writes into its own data folder.
   - The process is ended at once when the window closes, so nothing relies on a flush at exit: a background writer
     drains a queue, flushes every second, and flushes at once after an Error.
   - Each start writes a header line: Studio's version, the local date and time with its offset, the Windows version. No
     user name, no machine name, no path in the header.
   - Line format: `2026-12-23 14:02:11.123 INF [Source] Message`, details on the following lines, indented four spaces.
   - Opened so that others can read it while Studio runs. A file or folder that cannot be written gives one line in the
     console ("The log file cannot be written." with the reason as detail) and the app goes on in memory.

6. **What is logged at which level.** Studio's own code (`DiffusionNexus.*`): Debug and up. Everything else: Warning and up,
   plus `Microsoft.Hosting.Lifetime` at Information as today. The two existing filter rules stay exactly as they are (the
   test that counts them stays green).

7. **Errors nobody catches** are written too: `AppDomain.CurrentDomain.UnhandledException` and
   `TaskScheduler.UnobservedTaskException` (set up in `Program.cs`), each as an Error with the exception as detail, flushed
   at once. They change nothing else about what happens then.

8. **The drawer.**
   - `Components/Console/ConsoleDrawer.razor`, drawn by `MainLayout` between `.body` and the footer, 250 px high, on every
     page of the main window (not in the undocked viewer's window). The page above it gets lower; nothing is covered. The
     docked viewer ends above the open drawer.
   - State per window (`ConsolePanelState`, scoped, like `DownloadsPanelState`): open or not, and which levels show. Not
     saved: a new window starts closed with Info, Warnings and Errors on and Debug off.
   - **Footer:** a real button "Console" that opens and closes it, and beside it "N warnings" and "N errors" when there are
     any (since the start or the last "Clear"); a click on one of them opens the drawer showing that level and worse.
   - **Toolbar:** four toggle buttons (Debug, Info, Warnings, Errors), "Clear" (empties what is shown and the counts; the
     file keeps everything), "Copy" (the lines as shown), "Export…" (below), "Open log folder".
   - **Rows:** local time `HH:mm:ss`, level (INF, WRN, ERR, DBG; warnings and errors in the app's warning and error
     colours), source, message. A row with details has a small button that opens them under the row. Newest at the bottom;
     the list follows new lines only while it is scrolled to its end. At most the newest 1,000 matching lines are drawn,
     with a sentence above them when there are more ("4,000 older lines are not shown here. An export holds them.").
   - **SFW mode:** no details on screen: no button to open them, open ones close when the mode is switched, "Copy" takes
     messages only, and one sentence in the toolbar says so ("Details are hidden in SFW mode. They are in the log file and
     in an export."). In NSFW mode details can be opened and "Copy" takes them along.
   - **Export…:** the save dialog with `DiffusionNexusStudio_Log_{yyyy-MM-dd_HHmmss}.txt`; the file holds a header
     (version, local date and time) and every line in memory that matches the level toggles, **with** details, in the
     file's line format; then Explorer shows it. The same in both modes: an export is made on purpose. Outside Electron
     (no dialog) the button says that it cannot save here.
   - It redraws at most four times a second, however fast lines come.
   - No text filter in this issue (the shell's rule about search boxes; its own follow-up if wanted), no list of running
     tasks with a cancel button (each feature shows its own progress on its page).

9. **The first lines.** Each with its timing where it is a step, counts in the message, names only in the detail:
   - **Start:** Studio's version; the data folder as detail; each start-up part of `Program.cs` that runs in the background.
   - **Library:** opening, pending migrations (how many), the backup before a migration, the migration, a restore; a
     failure with its reason; the two places that swallow an exception today.
   - **Import from the old app:** start, each phase with its counts and time, the end with the summary, cancelled, failed.
   - **Downloads:** a job added, started, paused, resumed, done (size, time), failed (which kind of failure in the message,
     the queue's sentence and the URL without its query as detail), removed; the queue's file could not be saved.
   - **Gallery:** a look at the folders (start; end with pictures, videos, folders not read, time; which folders as
     detail); delete to the Recycle Bin and moving originals into a dataset (how many asked, taken, refused; **the reason
     of each refusal, which is thrown away today, as detail**); a drag out (how many files, started or why not).
   - **Datasets:** an import of pictures (planned, added, replaced, ignored, failed, time; the failed files as detail).
   - **Desktop:** every place in `DesktopShell.cs`, `RecycleBin.cs`, `LibraryImageEndpoint.cs` and `LibraryStartup.cs`
     whose comment says there is no log.
   - Services that are built by hand get the logger as a constructor argument with a null logger as default, so no
     existing test has to change for it.

10. **Never slower, never broken.** A logging call does no I/O on the caller's thread and cannot throw into a feature. In a
    loop over many files, lines are written per batch or per failure, never per file at Info.

11. **The rule for every feature from now on** goes into `CLAUDE.md`: how to log (the helpers, message versus detail, the
    levels, steps with timings, nothing per file at Info), that keys never get in, what SFW mode does with details; and
    the two sentences that say Studio has no log are replaced.

## Out of scope

- A text filter, a filter by source, pausing, the old app's task list.
- Saving the drawer's open state or height; a drawer the user can resize.
- Log lines for features not named in decision 9 (they get theirs when they are next touched).
- Sending a log anywhere.

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings), the tests named, commit, push.

1. **The core** (Core): the line, the store, the redactor, the helpers with the step, the duration text. Tests for each;
   mutations for the redactor's rules and for "a foreign line is all detail".
2. **The provider and the file** (where the host can reach them; the file writer testable on a temp folder): levels,
   rolling by day and size, what is deleted at start, the header, flush after an error, a folder that cannot be written,
   **nothing written before the host started it**. `StudioPaths.LogsFolder` with its test. Registration; the DI tests stay
   green; the licence gate.
3. **The drawer and the footer** (Electron): state, layout, toolbar, rows, SFW mode, copy, export, open folder; the docked
   viewer above the open drawer. bunit tests for every rule of decision 8; mutations.
4. **The first lines** (all projects), feature by feature as in decision 9, each with a test on a collecting logger that
   holds: the line is there, its message holds no name, the name is in the detail. Uncaught errors (decision 7).
5. **Headless check and documents.** The built exe from a copy of the output with `DIFFUSIONNEXUS_STUDIO_DATA` on a scratch
   folder (`…\scratchpad\g99`), generated files only: the drawer on several pages and with the docked viewer; lines that
   arrive live (the start, the library, a look at a generated gallery, a delete that the Recycle Bin refuses, a dataset
   import); the footer's counts; the level toggles; SFW mode hiding details and closing open ones; the 1,000 line cap with
   a flood of lines; the log file in the scratch data folder (header, lines, details, no key: type a made-up key into the
   Settings page of the scratch app and show that neither the file nor the page holds it); how long 10,000 log calls take
   on the caller's side. Screenshots into `…\scratchpad\g99\shots`. `CLAUDE.md`, and a design note with "As built" in
   `docs/superpowers/specs/2026-12-23-unified-console-design.md`.
   **No Ctrl+C, no drag, nothing that reaches the real clipboard, Recycle Bin or mouse; never the owner's data folder.**

## Done means

All five tasks committed and pushed, build 0 warnings, all tests green, licence gate green. No pull request.
