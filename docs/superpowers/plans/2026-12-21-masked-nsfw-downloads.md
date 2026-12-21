# Downloads panel in SFW mode: an NSFW entry is shown masked (#65) — Implementation Plan

**Goal:** In SFW mode the Downloads panel, its footer cell and its questions no longer hide an NSFW download or waitlist
entry: they show it masked ("Mi… NSFW"), with every button working.

**Issue:** #65 (milestone "Downloads: LoRAs and models"). One issue, one pull request, branch
`feature/65-masked-nsfw-downloads`. Follow-up of #63.

**Design it extends:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md` (add a section "#65: masked NSFW
entries in the Downloads panel (2026-12-21)" with the decisions below) and the repo's `CLAUDE.md` ("The shell", "Downloads",
the waitlist's part). Correct every sentence of `CLAUDE.md` this plan makes untrue. Editing both is part of the task.

## Why

Since #63 an NSFW model can be downloaded in SFW mode (the card of a pasted address). The card then says "Downloading…",
the notice's "Show" opens the panel, and the panel lists nothing but "1 hidden by SFW mode": the download cannot be
watched, paused or cancelled. The owner on 2026-12-21: "how about we show the first 2 letters and then a NSFW label or
something" (and before, on #63: "The user should be in control of the app, not the other way around").

## Global constraints

- Build with 0 warnings; all tests green; licence gate green. FluentAssertions 7.2.2, never 8.x. No new package, no new
  JavaScript, no new setting.
- Tests first for every rule (see it fail, then make it pass). Every wait in a bunit test gets the 10 s patience the
  neighbouring tests pass.
- `app.css` has no compiler: after editing it, check that the braces balance.
- Match the code around each change (comments say what and why, with the issue number).
- Never the owner's data: tests use temp folders and fakes only.

## Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | In SFW mode the panel hides no job and no waitlist entry. An NSFW one is shown **masked**. | Owner's order. Everything in the panel is something the user put there himself. |
| D2 | The masked name is the first two letters of the name, then "…": `Mihaila Krea` → `Mi…`. After it an "NSFW" badge. | Owner: "the first 2 letters and then a NSFW label". |
| D3 | A masked row shows nothing else that names the model: no picture, no version name, no file name, no tooltip with the full name, no message that quotes the name. | Otherwise the mask is for nothing. |
| D4 | A masked row keeps: the base model, the kind, "from {who asked}", the size, the progress, the state words, the folder without the file name, and every button. | The user must be able to watch and steer the download. |
| D5 | All counts include masked entries (tab numbers, the queue's line, the footer, "N now free", "Download all free ones"). "N hidden by SFW mode" leaves the panel. | Nothing is hidden there any more; a count must equal the list (counts must agree). |
| D6 | The rule is the panel's, the footer cell's and the panel's questions' only. Browse Civitai, the LoRA Viewer, the Gallery, Datasets, the search box and the notices (toasts) keep their rules. | Not asked; those hide and count, and #63's card stays as built. |
| D7 | NSFW mode: nothing changes. | |

## The mask (one place)

New in `src/DiffusionNexus.Studio.Core/Content/`: `public static class NsfwMask`.

- `public static string Name(string? name)`: trims; empty or blank → `"…"`; otherwise the first two **text elements**
  (`System.Globalization.StringInfo`, so a surrogate pair or a combined character is never cut) followed by `"…"`. A name of
  one or two elements is still followed by `"…"` (`"ab"` → `"ab…"`): the row must not say whether more follows.
- `public static bool Applies(bool isNsfw, ContentMode mode) => isNsfw && mode == ContentMode.Sfw;`
- `public const string Badge = "NSFW";`
- Tests in `tests/DiffusionNexus.Studio.Core.Tests/Content/NsfwMaskTests.cs` (table): plain, leading spaces, one letter, two
  letters, an emoji first, a CJK name, null, blank.

## Task 1: the mask in Core

As above, tests first.

## Task 2: the queue and the finished list

**Files:** `Components/Downloads/DownloadsPanel.razor`, `DownloadRow.razor`, `DownloadsLive.cs`, `DownloadsSummary.razor`,
`DownloadsDisk.razor` (check what it sums), `app.css`; tests `tests/…/Components/Downloads/DownloadsPanelTests.cs` and what
else pins the old hiding.

- `DownloadsPanel`: the Queue and Finished lists are all jobs (no `ContentRules.Filter`); the "hidden" line is gone for
  these two tabs. `DownloadsLive.Visible` becomes all jobs (rename it to what it now is, e.g. `Jobs`; the mode's change
  still renders, because the rows' words depend on it).
- `DownloadRow` gets the mode (inject `IContentModeService`, render on its `Changed`, unsubscribe in `Dispose`). With
  `NsfwMask.Applies(job.Request.IsNsfw, mode)`:
  - `.th`: no background image, the box icon.
  - `.t`: `NsfwMask.Name(job.Request.Title)` and after it `<span class="chip nsfw">NSFW</span>`; the `title` attribute is
    the masked name too. Add the class `masked` to the row (`div.job.masked`).
  - `.m` (`Meta`): without `job.Request.Detail` (it holds the version's name): a LoRA reads `from {AskedBy}`; a model
    `{kind} · from {AskedBy}`. If `Detail` can be split safely into version name and base model from the request's own
    fields, keep the base model; never parse the text to guess.
  - The state lines (`DownloadText.Line`, `Arrived`), the bar, the folder (`Folder(job)` is a directory: keep it; make sure
    it never falls back to a path with the file name) stay.
  - `job.Message` (failed, or a finished job's warning): read where every message text is made (`DownloadFailure` and the
    handlers). If any message can contain the title, the file name or the full path, a masked row shows that message with
    the name replaced by the masked name, or, where that cannot be done safely, a neutral sentence of the same meaning.
    List in the report which messages you found and what a masked row shows for each.
  - The buttons and their titles are unchanged ("Open folder" opens Explorer, outside Studio: allowed).
- The panel's two questions: "Cancel this download?" and "Remove it from the list?" (`forgetting.FinalPath` is the full path
  with the file name): for a masked job the text names the folder only ("The file stays where it is and is not in the
  library: {folder}").
- The queue's line and the drive lines count and sum all jobs.
- CSS: `.dl .job .chip.nsfw` in the look of `.bc-card .chip.nsfw` (#63); the masked title must not wrap the badge away
  from it.
- Tests: SFW mode with one NSFW and one safe job in the queue and in the finished list: both rows show; the NSFW one has
  the masked name, the badge, no background image, no full name anywhere in its markup (assert the row's whole markup does
  not contain the title, the version name or the file name, case-insensitively); the tab numbers count both; no "hidden by
  SFW mode" text; pause/cancel/open-folder call the queue for the masked job; the cancel and remove questions do not
  contain the name or the file name; a switch to NSFW shows the full row, and back masks it again; a failed masked job's
  message holds no name. NSFW mode: unchanged markup (a regression test).

## Task 3: the waitlist tab

**Files:** `DownloadsPanel.razor` (the waitlist part, `DownloadAllAsync`, `ForgetChangedSentences` and the `_said`
sentences), `WaitlistRow.razor`, tests (`WaitlistRowTests`/the panel's waitlist tests).

- The tab lists every entry; the "hidden" line is gone; the tab's numbers, "{n} free" and "Download all free ones" include
  NSFW entries in SFW mode (`DownloadAllAsync`'s comment and filter change with it).
- `WaitlistRow` gets `[Parameter] bool Masked` from the panel (the panel knows the mode; the row's own change check
  includes it). Masked: no picture, `NsfwMask.Name(entry.ModelName)` + badge, masked `title`; `.m` shows the base model
  only (never `VersionName`); the state words stay (`WaitText.Row`: check whether any of its sentences or the `Said`
  sentence of a download that did not queue contains the model's or version's name; if so, a masked row shows it without
  the name, as in Task 2). "Open on Civitai", "Remove from the waitlist" and "Download" work as always.
- Tests as in Task 2, for the waitlist: shown masked, counted, no name in the markup, "Download" and "Download all free
  ones" include it, the mode switch.

## Task 4: the footer cell

**Files:** `Components/Downloads/DownloadsFooterCell.razor`, its tests.

- Counts all jobs and all waitlist entries ("2 downloads · …", "{n} failed", "{n} now free").
- With exactly one active job that is masked: `{masked name} NSFW · … left` (the badge as text " NSFW" or as the chip,
  whichever fits the cell's markup; no full name).
- Tests: SFW mode, one NSFW job active: the cell shows the masked name and counts it; two jobs (one NSFW): "2 downloads";
  an NSFW free waitlist entry: "1 now free"; NSFW mode unchanged.

## Task 5: the rules text

`CLAUDE.md`: "The shell" (SFW hides, never blurs: add the second exception, the Downloads panel masks; owner, 2026-12-21),
"Downloads" (the panel, the footer, the questions; `NsfwMask`), the waitlist's sentences that say the panel leaves NSFW
entries out and the footer does not count them. The design doc's new section with D1 to D7.

## Review focus (each must have a test)

1. Any text or attribute of a masked row, the footer or a question that still holds the full name, the version's name, the
   file name or a full path (also `title`, `aria-label`, a message).
2. A count that disagrees with the list it stands above after the change (tabs, queue's line, footer, "now free",
   "Download all free ones").
3. A row that keeps the full name on screen after a switch NSFW → SFW (a row renders only when its job changes: the mode
   must render it too), or keeps the mask after SFW → NSFW.
4. A button of a masked row acting on another job, or not acting.
5. NSFW mode's markup changed by accident.

## Out of scope

Browse Civitai's cards and notices, the LoRA Viewer (also its waitlist/versions block), the Gallery, Datasets, the search
box, recipes; hiding the folder name; a setting to choose between hiding and masking.

## Done means

- `dotnet build DiffusionNexus.Studio.slnx`: 0 warnings, 0 errors.
- `dotnet test DiffusionNexus.Studio.slnx --no-build`: all five projects green, twice in a row; report the counts.
- `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`: green.
- Commits on the branch, one per task, `feat: … (#65)`; nothing pushed.
