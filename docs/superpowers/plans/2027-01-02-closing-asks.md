# Closing Studio Asks While Something Is Installed: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans, inline. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Studio asks before its window closes, and before it restarts for an update, while a program or its own engine is being installed (#191).

**Architecture:** Electron's main process holds the closing (Studio's host hook), because only there it can be held. .NET tells it in advance whether something is being installed, so a closing with nothing under way never waits for anybody. The page shows the question with the shared `Dialog`; every doubt ends in the window closing.

**Tech stack:** Electron.NET 0.7.0, Electron 44, electron-updater 6.8, Blazor Server, xUnit, bunit, Node for the hook's tests.

**Spec:** `docs/superpowers/specs/2027-01-02-install-from-studio-design.md` (section 4), issue #191. Branch `feature/closing-asks-while-installing`, cut from `feature/install-from-studio`.

## What Electron.NET can do (read in the package, 2027-01-02)

- `BrowserWindow.OnClose` only reports: its `close` handler in `api/browserWindows.js` never calls `preventDefault`. So .NET cannot hold a closing. The caption button, Alt+F4, the taskbar and the menu's "Exit" all come as that one `close` event.
- `App.BeforeQuit` and `App.WillQuit` always prevent, and need .NET to quit afterwards: when .NET is gone, Studio could not be closed any more. Not used.
- Studio's own hook (`ElectronHostHook/`, #81) runs in the main process and can prevent the event. `HostHook.Call` sends it a message and waits for nothing. Messages may overtake each other, so each state carries a number.
- "Restart and install" is `quitAndInstall` of electron-updater: it **starts the setup program first** and then quits. So the question has to come before the call, and the closing after it must not be held. Right before it quits it emits `before-quit-for-update` on Electron's `autoUpdater`: from then on the hook holds nothing.
- Windows shutting down sends no `close` to the window: Electron says `query-session-end`, then `session-end`, and Windows waits for nobody who does not prevent the first. The hook prevents neither, and lets every closing through after them.

## Decisions

- **What counts:** a program's row that is `Installing` or `Waiting` in this Studio, and the engine at `EngineStage.Installing`, also while it waits for its turn. Not: one that is being stopped already (the user ends it himself), one another Studio installs, an update of a program (it goes on by itself), the change of the engine's model (the old one stays).
- **The closing is held only while the hook was told so.** When nobody told it, the connection ended, the page crashed or Windows ends, it is not held.
- **Ten seconds.** A held closing has to be answered by the page: "the question is on the screen", after a round trip through the browser. Else the window is destroyed and Studio quits. A second press does not start the time anew, or an impatient user would never get out. Every press after an answer has to be answered again, so a page that died with the question open does not keep Studio.
- **The connection ends while a closing is held or the question is open:** the window closes. The user had asked for it, and nobody can answer any more.
- **Something ended between the press and the question:** Studio closes at once, without a question.
- **The question** is the shared `Dialog`, once in `MainLayout`, above everything. "Go on installing" has the focus and is what Esc does; "Close Studio" ("Restart Studio" for an update) is the red one, and takes no click within 400 ms after the question came.
  - It names each one and how it stands ("is being installed", "waits for its turn").
  - It says: "An installation ends when Studio closes. You can try it again the next time, but it begins anew." Of the engine that is only true of its steps 1 to 5. In step 6 (its model) it goes on by itself at the next start, in step 7 (the test) only that is repeated, and the question says so.
  - It follows what happens: one that ends meanwhile stays in the list and says that it is over, so nothing jumps. When all are over it says that nothing is lost any more, and the other button is "Stay". Studio does not close by itself then: nobody may be at the PC, and a click is clear.
- **Closing all the same** is the closing as it was: `window.close()`, and everything behind it is unchanged (`OnClosed` quits, the installation ends with its processes, the next start says so).
- **The window comes to the front** when a closing is held: it may be minimised, and the taskbar can close it there.
- **SFW mode:** the names are shown in both modes, as on the cards.

## Files

| File | What |
|---|---|
| `ElectronHostHook/index.js`, `index.ts` | `ClosingGuard`: holds the closing, the time limit, everything that lets it through |
| `Services/Closing/IWindowDoor.cs` | The four messages to the hook; `ElectronWindowDoor` sends them |
| `Services/Closing/StudioClosing.cs` | One for the app: what is under way, the question, the answers |
| `Services/Closing/ClosingWords.cs` | Every sentence |
| `Components/Layout/ClosingQuestionDialog.razor` | The dialog in `MainLayout`, and the answer "it is on the screen" |
| `Components/Shared/Dialog.razor` | Tooltips for its two buttons |
| `Components/Pages/Updates.razor`, `Updates/IAppUpdaterShell.cs` | "Restart and install" goes through `StudioClosing`; `QuitAndInstall` in the seam, so that a test can see it |
| `Program.cs`, `HostServiceCollectionExtensions.cs` | Wiring |
| Tests | `Services/HostHookTests.cs` with `TestData/HostHook/run-closing.js`, `Services/Closing/StudioClosingTests.cs`, `Components/Layout/ClosingQuestionDialogTests.cs`, `UpdatesPageTests.cs`, `ShellTests.cs` |

The messages, all from .NET to the hook: `dnx-closing-hold` [window id, on or off, number], `dnx-closing-shown`, `dnx-closing-answered` [closes]. Back comes Electron.NET's own `OnClose`.

## Tasks

Each one test first, and green with `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~<class>"`.

- [x] **1. The hook.** `HostHookTests`: not held when off; held and in front when on; closes after ten seconds without an answer, also with a second press in between; stays open after "shown" and after "go on"; a further press needs a further answer; closes on "close"; not held after `before-quit-for-update`, `query-session-end`, `session-end`, a crashed page, a lost connection; an older number changes nothing; an error inside never holds.
- [x] **2. `StudioClosing`.** What counts and what does not; the hook is told on a change only; a press with nothing under way closes; go on, close, restart; rows that end meanwhile; the log's lines without names in the message.
- [x] **3. The dialog and the update's button.** Words, tooltips, focus, the round trip before "shown", 400 ms; "Restart and install" asks or runs at once.
- [x] **4. Wiring** in `Program.cs`, the container, `MainLayout`; `dotnet build` with 0 warnings.
- [x] **5. A real window once,** with a scratch data folder and a made-up installation, where it disturbs nobody: caption button, Alt+F4, minimised and closed from the taskbar, go on, close all the same.
- [x] **6. `CLAUDE.md`,** the whole test run, the pull request, three reviews.

## Out of scope

Asking for running captions, downloads, updates of programs or trainings; going on with an installation after a restart; the install pages and cards.

## As built (2027-01-02)

Tried once in the real app, with a scratch data folder and a stand-in for the installer that installs nothing. The app ran on a Windows desktop of its own that nobody sees (`CreateDesktop`), so it took no focus; the window got the messages Windows sends (`SC_CLOSE` as from the caption button and the taskbar, Alt+F4).

| Tried | What came of it |
|---|---|
| Closing without an installation | The window is gone within 0.2 s, as before |
| Closing with two installations, one waiting | The question after 0.13 s; it stays for longer than the 10 seconds |
| Go on, Esc | Everything goes on |
| Minimised, then closed | The window comes back with the question |
| One ends, then both, while it is open | The rows stay, the height of the dialog does not change |
| Close all the same | The window is gone after 0.12 s; the next start says "Studio was closed while it was installed" |
| The page hangs, closed twice | Closed 10 s after the first time |
| The page crashes with the question open | Closed after 1 s |
| The .NET part is gone with the question open | Closed after 0.2 s |
| A video in full screen | It leaves full screen, and the question is on top with the focus |
| Windows ends (`WM_QUERYENDSESSION`, `WM_ENDSESSION`) with the question open | Answered with yes at once, and Studio has ended |

Not tried: the real "Restart and install", because it needs an installed Studio and a newer release; a real shutdown of Windows.
