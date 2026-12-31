# A training is seen from every page

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** the footer says on every page how the training runs that Studio has started, and that it has ended.

**Architecture:** one service for the whole app (`ITrainingWatch`) knows the trainings that are not over and asks AI-Toolkit through `ITrainings.LookAsync`. A footer cell draws what it says. The caption dialog reads the same value, so it can warn before the engine takes the card.

**Tech Stack:** .NET 10, Blazor Server, xUnit, bunit. No new library.

**Spec:** `docs/superpowers/specs/2026-12-31-road-to-training.md`, row 3 of the missing features and weak point 6.

## Global Constraints

- Branch `feature/training-in-the-footer`, from `feature/bring-lora-home`. One issue, one PR.
- `ITrainings` stays the pages' only door to AI-Toolkit; the watch uses it and never `IAiToolkit`.
- Studio never starts AI-Toolkit, a training or its engine by itself, and stops nothing because of what the watch says.
- Outside its own page a training has no name, in either content mode (the rule of the engine's cell).
- "Not reachable" is never "failed" and never "finished".
- A log line at Info for the end of a training only; no line per look.
- Tests count on no speed: `ManualClock`, `FakeAiToolkit`, `Wait.Until`.

## Decisions

1. **Whom it asks for:** trainings noted in the versions' files that are not known to be over. Over is Finished, Failed, Stopped, or not in AI-Toolkit any more.
2. **When it begins:** when Studio starts a training, and when the list of datasets was read for the first time by whoever needed it. It never causes that read, so nothing new happens at the start of the app.
3. **After a restart** only trainings of the last 14 days are asked for, and by itself none whose end was seen (those are asked for when the user comes back to the window): old notes would otherwise ask AI-Toolkit at every start, and say "finished" each time. That the end was seen is noted in the version's `.studio-trainings.json` (`"seen": true`). The Train step still shows and asks for all of them.
4. **How often:** every 15 seconds while one is open and AI-Toolkit answers, every 60 seconds while it does not. Nothing open: no timer.
5. **What the cell says:** nothing at all without a training. "Training: step 1,200 of 3,000"; with several "2 trainings, step …" for the one that is furthest. Waiting: "Training waits". Without an answer: the last known text and "AI-Toolkit does not answer" as its title.
6. **The end stays until it was seen:** "Training finished" or "Training failed" stands there until the cell is clicked or the version's Train step shows it. That also holds for one that ended while Studio was closed: a training runs overnight. A training that was stopped in Studio says nothing, because the user did that himself.
7. **A click** opens the version's Train step. In SFW mode the cell of an NSFW version opens the Datasets page, which hides that version and counts it.
8. **The caption dialog** says "A training runs on this PC. Captions need the graphics card too, and may end it." It does not block: the user may have two cards.
9. **No Windows notification** in this part: it would be the first one of the app, and whether Studio may show any is the owner's decision.

## Review Focus

- AI-Toolkit is closed in the middle of a training and started again: the cell keeps the last step and goes on.
- The dataset or the version is renamed or deleted while its training runs: no error, and the click ends on the Datasets page.
- Two windows: both show the same, and the end counts as seen in both.
- A training is given more steps in AI-Toolkit after it was finished: the Train step finds that on focus, and tells the watch (`Tell`).
- The mode is switched while the cell says "finished": nothing names the version, before or after.

## Tasks

### Task 1: The watch

**Files:** create `src/DiffusionNexus.Studio.Electron/Services/Training/TrainingWatch.cs`; change `Trainings.cs` (tells of a start), `HostServiceCollectionExtensions.cs`; test `tests/DiffusionNexus.Studio.Electron.Tests/Services/Training/TrainingWatchTests.cs`.

**Interfaces:**
- Consumes: a new event `ITrainings.Started(string versionFolder, StartedTraining training)`, and `TrainingFile.NoteSeen(versionFolder, id)` with `StartedTraining.EndWasSeen`.
- Produces: `ITrainingWatch { WatchState Current; event Action? Changed; void Tell(string versionFolder, StartedTraining training, ToolkitJob? job); void LookAgain(); void Seen(string versionFolder); }` and `record WatchState(IReadOnlyList<Watched> Open, IReadOnlyList<Watched> Ended, bool IsSilent)`, `record Watched(string VersionFolder, StartedTraining Training, ToolkitJob? Job)`.

- [ ] Write the failing tests: one that was started is followed; it is asked again after 15 s and not before; finished moves it from `Open` to `Ended` and no further question is asked; stopped goes without a word; silence keeps the last job, sets `IsSilent` and asks after 60 s; `Seen` empties `Ended` of that version; notes older than 14 days are not asked for; nothing noted means no call at all.
- [ ] Run them and see each fail for its reason.
- [ ] Implement, run, commit.

### Task 2: The footer's cell

**Files:** create `Components/Layout/TrainingFooterCell.razor`; change `ShellFooter.razor`, `wwwroot/app.css`, `TrainStep.razor` (calls `Seen`); test `Components/Layout/TrainingFooterCellTests.cs`.

- [ ] Write the failing tests: no cell without a training; each text of decision 5; the end stays and goes with the click; no name in either mode; where the click leads in both modes.
- [ ] See them fail, implement, run.
- [ ] Look at it in the browser at 1,400 and 1,000 px with the engine's cell, a download and warnings beside it. The footer must stay one line.
- [ ] Commit.

### Task 3: The caption dialog's line

**Files:** create `Components/Pages/Datasets/TrainingRunsNote.razor`, used by `WriteCaptionsDialog` and `BetterCaption`; test beside their tests.

- [ ] Write the failing test: the line is there while `Current.Open` holds one with status Running, and only then; "Start" stays on.
- [ ] See it fail, implement, run, commit.

### Task 4: Documents

- [ ] CLAUDE.md ("A training in AI-Toolkit" and the footer's part of "The shell"), the spec's "As built", row 3 and weak point 6 of the road document. Whole suite, 0 warnings, push, PR.

## Out of scope

Test pictures while it trains, Windows notifications, trainings that were not started by Studio, an estimate of the time left.
