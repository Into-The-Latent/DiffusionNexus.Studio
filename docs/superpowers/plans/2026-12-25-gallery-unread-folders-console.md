# Gallery: unreadable folders in the Console, the footer's counts as badges (#107): Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use
> checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Gallery's note about unreadable folders becomes one line with a real button, their paths go to the Console as a
warning that is written once per change, and the footer's warning and error counts become filled badges.

**Architecture:** `GalleryList` (the one singleton that looks at the gallery folders) remembers what it said last and writes a
Warning only when that changes. `GalleryPage` draws the note without paths and a button to Settings. The badges are CSS only: the
markup of `ConsoleFooterCell` stays.

**Tech stack:** .NET 10, Blazor Server in Electron.NET, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2, plain CSS in
`src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (no compiler).

**Spec:** `docs/superpowers/specs/2026-12-25-gallery-unread-folders-console-design.md`. Read it first.

## Global constraints

- Repo `E:\Repos\DiffusionNexus.Studio`, branch `feature/107-gallery-unread-folders-console` (exists, pushed with the spec and this plan).
- The repo's `CLAUDE.md` holds; for this plan read its sections "The log (Unified Console)", the Gallery's part about folders
  that cannot be read, and "The shell".
- **A message is fixed words and numbers; a path is a detail** (the log's rule). No path in any message, and none on the page.
- Log through the helpers of `Core/Logging/LoggerNotes.cs` only (`Warning`, `Info`). Counts in a log line through `LogText.Count`,
  lists through `LogText.List`.
- Texts exactly as given below, with their full stops.
- No new package, no new pattern. FluentAssertions stays 7.2.2.
- `app.css` has no compiler: after a change the number of `{` equals the number of `}`.
- Build with 0 warnings and 0 errors before every commit. One commit per task, pushed. Before every push:
  `gh auth switch --user Into-The-Latent` (the active account flips between calls).
- Never start Studio on the owner's data. A run of the app, if one is needed, gets its own data folder through
  `DIFFUSIONNEXUS_STUDIO_DATA`, and its window goes on the BenQ monitor only.

## Decisions

- **D1. Where the warning is written:** in `GalleryList.LookAsync`, directly after the `step.Done(…)` call, inside the same
  `_turn` section. Reason: that is the one place that knows a look's result, there is one look at a time, and the step's own line
  is already written there.
- **D2. What is remembered:** a private field of `GalleryList` holding what was said last: the set of `state.NotReachable`
  (compared without regard to case and order, `StringComparer.OrdinalIgnoreCase`) and `state.FoldersNotRead`. It starts as
  "nothing said". Only `LookAsync` uses it.
- **D3. When a line is written** (after a look whose `state` is not null):
  - Nothing unreadable now, something was said last: `Info("Every gallery folder could be read again.")`, and nothing is
    remembered. Not when `state.Status == GalleryStatus.NoFolders`: then nothing is written and nothing is remembered.
  - Something unreadable now, and it differs from what was said last: one `Warning`, and it is remembered.
  - Otherwise nothing.
  - A look that failed (`state is null`) writes nothing here and leaves the memory as it is.
- **D4. The warning's text:** the sentences that apply, joined by one blank:
  - `NotReachable.Count > 0`: `$"{LogText.Count(n, "gallery folder", "gallery folders")} could not be read."`
  - `FoldersNotRead > 0`: `$"{LogText.Count(m, "folder", "folders")} inside the gallery folders could not be read."`
  - Detail: `LogText.List(state.NotReachable)` when there is at least one, else null.
- **D5. The step's line stays:** `step.Done(ResultOf(state), …)` with its "Not read: …" details is not changed, and its test
  (`GalleryListTests`, "… 1 folder not read") stays green unchanged.
- **D6. The page's note:** in `GalleryPage.razor`, fragment `Notes`, the `p.ga-missing` becomes
  `@GalleryWords.NotReachableText(n) right now. <button type="button" class="ga-folders" @onclick=…>Gallery folders…</button>`.
  Its condition is unchanged. `p.ga-not-read` is unchanged.
- **D7. Where the button leads:** `Navigation.NavigateTo("settings#gf-heading")`. `gf-heading` is the `id` of the `h2` in
  `Components/Pages/Settings/GalleryFoldersSection.razor`. Put the address into one constant on `GalleryPage`
  (`internal const string GalleryFoldersAddress = "settings#gf-heading";`). Reason for the fragment: "Gallery folders" is the
  fourth section of Settings and can lie below the window's edge.
- **D8. The button's look:** add `.ga-folders` to the two existing selector lists in `app.css` under the comment
  "A real button beside the sentence, not words of it." (`.ga-unblur-all, .ga-blur-again, .ga-open-dataset` and their `:hover`).
  No new rule.
- **D9. The existing "Open Settings" text buttons** (`SettingsButton` in `GalleryPage.razor` and the others) are not touched.
- **D10. The badges are CSS only.** `ConsoleFooterCell.razor` is not changed. In `app.css`, section "The Unified Console (#99)":
  `.footer .con-count` leaves the shared rules with `.footer .con-cell` (base and `:hover`) and gets its own:
  - `display: inline-flex; align-items: center; height: 16px; padding: 0 7px; border: 0; border-radius: 8px; font: inherit;
    font-size: 11px; font-weight: 700; white-space: nowrap; cursor: pointer;`
  - `.wrn`: `background: #ffd68a; color: #3a2a00;` `.err`: `background: #e5484d; color: #fff;`
  - The sign: `.footer .con-count.wrn::before { content: "⚠" / ""; margin-right: 4px; }`, `.err::before` with `"✖"`. The
    `/ ""` gives it an empty spoken text; the button's own text stays "1 warning".
  - Distances: the footer's `gap` is 14 px. First badge 6 px after "Console" (`margin-left: -8px`), a badge after a badge 5 px
    (`.footer .con-count + .con-count { margin-left: -9px; }`).
  - Hover: `filter: brightness(1.1);`. The old hover (`background: #262626; color: #fff`) must no longer reach a count.
  - `.footer .con-cell` looks exactly as before.

## Review focus

Each has its test in the task named.

1. The same folders in another order or another case on the next look: no second warning (Task 1).
2. A look that fails between two looks with the same unreadable folders: no second warning afterwards (Task 1).
3. No folder set any more after a warning: no "could be read again" line; a folder that is unreadable later is warned afresh (Task 1).
4. More unreadable folders than `LogText.List` shows (over 50): the message still holds the full number and no path (Task 1).
5. The page's note for 1 and for 13 folders is the same single sentence and holds no path, also in NSFW mode (Task 2).

---

### Task 1: The warning in the Console

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Services/Gallery/GalleryList.cs` (`LookAsync`, one new field, one or two private helpers)
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Services/Gallery/GalleryListTests.cs`

**Pattern to follow:** the existing log tests at the top of `GalleryListTests.cs` (`TestLog`, `_log.Line("pattern with *")`,
`_log.NoMessageHolds(…)`, `_log.Log.Lines`), and the internal constructor of `GalleryList` that takes `read` for looks whose
result the test decides (a `GalleryRead` with any `NotReachable` and `FoldersNotRead`) or that throw.

- [ ] **Step 1: Write the failing tests.** Names and what each asserts:
  - `FoldersThatCannotBeRead_AreAWarning_WithTheirPathsAsDetail`: two unreadable folders → one line at `LineLevel.Warning` with
    the message `"2 gallery folders could not be read."`, its detail contains both paths, `NoMessageHolds` the folders' names.
  - `OneFolder_IsSaidInTheSingular`: `"1 gallery folder could not be read."`
  - `FoldersInside_AreTheSecondSentence`: `NotReachable` one, `FoldersNotRead` 2 →
    `"1 gallery folder could not be read. 2 folders inside the gallery folders could not be read."`; with `NotReachable` empty
    and `FoldersNotRead` 1 → `"1 folder inside the gallery folders could not be read."` and a null detail.
  - `TheSameFolders_AreSaidOnce`: three looks with the same result → exactly one Warning line among `_log.Log.Lines`.
  - `AnotherOrderOrCase_IsTheSame` (review focus 1): second look gives the paths reversed and upper-cased → still one Warning.
  - `AChange_IsSaidAgain`: {A} then {A, B} → two Warnings, the second `"2 gallery folders …"`; then `FoldersNotRead` 0 → 1 with
    the same folders → a third.
  - `AFailedLook_SaysNothingAndForgetsNothing` (review focus 2): {A}, a look that throws, {A} → one Warning.
  - `WhenAllCanBeReadAgain_OneInfoSaysSo`: {A} then none → one Info `"Every gallery folder could be read again."`; a further
    look with none → still one. A first look with none → no such line.
  - `WithNoFolderSet_NothingIsSaid_AndTheNextOneIsWarnedAfresh` (review focus 3): {A}, then settings without any folder
    (`GalleryStatus.NoFolders`), then {A} again → two Warnings and no "again" line.
  - `ManyFolders_KeepTheirNumber_AndNoPathInTheMessage` (review focus 4): 60 unreadable folders →
    `"60 gallery folders could not be read."`, `NoMessageHolds` a part of their paths.
- [ ] **Step 2: Run them, see them fail.**
  `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~GalleryListTests"` → the new ones fail
  (no such line), the old ones pass.
- [ ] **Step 3: Implement D1 to D4** in `GalleryList.cs`. The existing `step.Done(…)` line is not changed (D5).
- [ ] **Step 4: Run them, see them pass.** Same command → all of `GalleryListTests` pass.
- [ ] **Step 5: Build and commit.** `dotnet build DiffusionNexus.Studio.slnx` → 0 warnings, 0 errors.
  Commit `feat: #107: gallery folders that cannot be read are a warning in the console, once per change`, push.

### Task 2: The page's note and its button

**Depends on:** nothing of Task 1.

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Components/Pages/Gallery/GalleryPage.razor` (fragment `Notes`, one constant)
- Modify: `src/DiffusionNexus.Studio.Electron/Services/Gallery/GalleryWords.cs` (only the doc comment of `NotReachableText`:
  the page's note no longer goes on with the names)
- Modify: `src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (D8)
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Gallery/GalleryPageTests.cs`
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Settings/GalleryFoldersSectionTests.cs`

**Pattern to follow:** `Press(cut, ".ga-settings")` followed by
`Eventually(cut, () => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings"))` in the same test file.

- [ ] **Step 1: Change the tests that pin the old text, and add the new ones.**
  - `AMissingFolder_IsNamedAboveTheOthersPictures` → rename to `MissingFolders_AreCountedAboveTheOthersPictures_NeverNamed`:
    the note's text is `"1 of your gallery folders could not be read right now. Gallery folders…"` (the button's text is part of
    `TextContent`), after the refresh `"2 of your gallery folders … right now. Gallery folders…"`, and `cut.Markup` holds neither
    path (review focus 5). Run it once in NSFW mode too, if the fixture has a switch for the mode; if it has none, say so in the report.
  - The two other assertions on `.ga-missing` (`… .Should().EndWith(gone)` and the one in
    `FoldersThatMayNotBeRead_AreSaid_NeverEmpty`) → the new sentence.
  - New `TheNotesButton_OpensTheGalleryFoldersInSettings`: `Press(cut, ".ga-folders")` → the address ends with
    `"/settings#gf-heading"`; the button is a `button` with `type="button"`.
  - New, in `tests/DiffusionNexus.Studio.Electron.Tests/Components/Settings/GalleryFoldersSectionTests.cs`,
    `TheHeading_HasTheIdTheGalleryLeadsTo`: the section's `h2` has the id that stands after `#` in
    `GalleryPage.GalleryFoldersAddress`. So a rename of either breaks a test.
- [ ] **Step 2: Run, see the changed and new ones fail.**
  `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~GalleryPageTests"`.
- [ ] **Step 3: Implement D6, D7, D8.**
- [ ] **Step 4: Run, see them pass,** and count the braces of `app.css` (equal).
- [ ] **Step 5: Build and commit.**
  `feat: #107: the gallery's note counts the folders that cannot be read and leads to Settings`, push.

### Task 3: The footer's badges

**Depends on:** nothing.

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (D10)
- Not modified: `Components/Console/ConsoleFooterCell.razor`

- [ ] **Step 1: Implement D10.**
- [ ] **Step 2: Check.** Braces equal. `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~ConsoleDrawerTests"`
  → all pass unchanged (the texts "1 warning", "1,200 errors" and the classes are as before).
- [ ] **Step 3: A picture without a window.** Write a small HTML file in the scratch folder given in the handoff that inlines
  the changed `app.css` and holds three footers with the real markup (`footer.footer` with `button.con-cell`,
  `button.con-count.wrn`, `button.con-count.err`): no count, "1 warning" alone, "1 warning" with "1,200 errors". Render it with
  headless Edge (`msedge --headless=new --screenshot=…`), look at the picture: the footer is 22 px high in all three, the badges
  are filled and centred, the signs show, nothing wraps. Report the picture's path.
- [ ] **Step 4: Build and commit.** `feat: #107: the footer's warning and error counts are filled badges`, push.

### Task 4: The repo's notes, and the whole check

**Depends on:** Tasks 1 to 3.

**Files:**
- Modify: `CLAUDE.md`: the Gallery bullet "A folder that cannot be read is never "empty"" ("… and the page says both": the page
  counts them, the Console has the names as a warning once per change, the button leads to Settings); "The console in the
  shell" (the counts are filled badges, drawn by CSS, the markup's text is unchanged); one bullet under "The log" for the rule
  this change uses: what a repeated look finds again and again is said when it changes, not per look.
- Modify: the spec: add a short "As built" part if anything differs from it.

- [ ] **Step 1: Write them.**
- [ ] **Step 2: The whole check.**
  - `dotnet build DiffusionNexus.Studio.slnx` → 0 warnings, 0 errors.
  - `dotnet test DiffusionNexus.Studio.slnx --no-build` → 0 failed. Report the numbers per project.
  - `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` → exit 0.
  - `git diff --stat main...HEAD` against `git diff -w --stat main...HEAD`: the same files and about the same line counts (no
    file changed its line ends).
- [ ] **Step 3: Commit.** `docs: #107: what the gallery says about folders it cannot read, and the footer's badges`, push.

## Out of scope

- Any other note of the Gallery, any other "Open Settings" button, the Console's drawer, SFW mode's rule for details.
- Names of the folders *inside* a gallery folder that could not be read: `GalleryList` only gets their number.
- A pull request: the session that planned this opens it after its own check and the review.

## Not proven by tests

Whether the window really scrolls to "Gallery folders" after the button (D7) can only be seen in the running app. Do not start
the app for it; say in the report that it is open.
