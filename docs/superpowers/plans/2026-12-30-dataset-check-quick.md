# Dataset Check, part 1 (quick checks) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: `superpowers:executing-plans`, inline (the owner's rule for an Opus session). The review at the end goes
> to a fresh Opus subagent at high effort that gets this plan and the diff. Steps use checkbox (`- [ ]`) syntax.

**Goal:** A dataset version gets the step "Check": Studio looks at its pictures and captions in seconds, says whether it is ready to train, and lists what to
look at, with the caption box and every action beside the finding.

**Architecture:** Everything that judges is plain functions in `Core/Datasets/Checking` on plain data. A run (`IDatasetChecks`, one in the app) only *measures* pictures and
compares them with each other; the numbers are kept in `.studio-check.json`. Findings are never stored: they are worked out from the numbers, the captions and the
three settings whenever the page needs them, so an edit counts at once, also after a restart.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, SkiaSharp (there already), xUnit, bunit 2.15.2, FluentAssertions 7.2.2. No new package.

**Spec:** `docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md` (approved by the owner on 2026-12-30), part 1 of 4: "Layer 1", "What the user sees", "The formulas".
**Issue:** #139. **Branch:** `feature/dataset-pre-check`. One PR into `main`; nobody merges it without the owner's word.

## Global Constraints

- The check never blocks anything, and nothing starts by itself.
- `Core/Datasets/Checking` has no SkiaSharp and no UI. No key is ever added to `.dataset\config.json`.
- Limits: soft under 0.33; JPEG grid over 1.05; colour over `max(25, 5 × spread)` with at least 10 pictures; hash distance up to 4; crop correlation over 0.9; too small under
  64 % of the model's pixels (512² or 1024²); long side over 2 : 1; more than 60 words for SD 1.5 and SDXL; fewer than 10 pictures.
- The number is the share of judged pictures without an open Fix or Look, rounded down; at most 49 with an open Fix, 89 with an open Look.
- What was not measured on real sets is a Note ("cut off", "tags and sentences mixed").
- No picture, caption or name of a real set gets into the repository.
- One page never makes a second way: captions through `CaptionBox` and `VersionView.SaveCaptionAsync`, ratings through `RateAsync`, the menu and the viewer are `VersionView`'s.
- Log through `ILogger<T>` with `LoggerNotes`: message = fixed words and numbers, names in the detail.
- `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings and green tests before every commit. Commit and push after each task (`gh auth switch --user Into-The-Latent` first).
- No test depends on the PC's speed, none touches the owner's data.

## Not in this part

The tagger and the vision model (parts 2 to 4); "Write better captions for all"; the footer's line about a check (part 2: this run takes seconds). Until part 2 the
verdict is never plain "Ready", and the page says that captions were not compared with their pictures.

## Review Focus

1. A finding is fixed in its own caption box: the row must not vanish or jump under the mouse, and Undo must still be there. (Task 5)
2. The version's folder is written while it is checked, or goes away: no crash, nothing wrong is kept, and the page says so. (Task 3)
3. `.studio-check.json` is damaged, from a newer Studio, or cannot be written: the first is set aside, the second never replaced, and with the third the result still shows. (Task 2)
4. Two pictures share one caption file (`a.png`, `a.jpg`): that is no "same caption twice". (Task 1)
5. A caption that cannot be read is not "no caption". (Tasks 1 and 4)

## Files

| File | Responsibility |
|---|---|
| `Core/Datasets/Checking/CheckModels.cs` | The enums and records below |
| `Core/Datasets/Checking/PictureMath.cs` | Sharpness, JPEG grid, colour of the light, hash, on arrays |
| `Core/Datasets/Checking/SamePictures.cs` | Comparing two pictures: hash, mirror, crop |
| `Core/Datasets/Checking/JpegTables.cs` | The quality a JPEG's own tables say |
| `Core/Datasets/Checking/CaptionRules.cs` | All rules about text |
| `Core/Datasets/Checking/CheckRules.cs` | Findings, and `CheckSummary`: verdict and number |
| `Core/Datasets/Checking/CheckFile.cs` | `.studio-check.json` |
| `Core/Datasets/DatasetEditor.cs` | The file goes along into `V1` and, reduced, into a new version |
| `Electron/Services/Datasets/Checking/PictureMeasurer.cs` | A file to its numbers, with SkiaSharp |
| `Electron/Services/Datasets/Checking/IDatasetChecks.cs`, `DatasetChecks.cs` | The run |
| `Electron/Services/Datasets/Checking/CheckWords.cs` | Every sentence of the page |
| `Electron/Components/Pages/Datasets/CheckStep.razor`, `CheckHead.razor`, `CheckRowView.razor`, `BetterCaption.razor` | The step |
| `VersionView`, `DatasetHeader`, `DatasetPage`, `DatasetLinks`, `TrainStep`, `CaptionRunBar`, `app.css` | Wiring |

---

### Task 1: What judges (Core)

**Files:** Create the first six files above. Tests: `tests/DiffusionNexus.Studio.Core.Tests/Datasets/Checking/` with one test class each.

**Produces:**
```csharp
public enum CheckWeight { Note, Look, Fix }
public enum LoraKind { Character, Style, Concept }
public enum TrainingModel { Sd15, Sdxl, Newer }
public enum CheckGroup { Caption, Picture, Twice }
public enum CheckKind { Unreadable, Soft, JpegDamage, ColourCast, Empty, TooSmall, ExtremeShape, FewPictures, SamePicture,
    NoCaption, NoCaptions, TriggerMissing, TriggerTwice, TriggerQuestion, Refusal, Boilerplate, CutOff, MixedStyle, SameCaption, SameCaptionOnAll, LongCaptions }

/// Null trigger: the user has not decided. Empty: there is none.
public sealed record CheckSettings(LoraKind? Kind, TrainingModel Model, string? Trigger) { public static CheckSettings Default { get; } }
public enum MeasureState { Measured, Unreadable, Animated }
public sealed record PictureMeasure(long Length, DateTime LastWriteUtc, MeasureState State, int Width, int Height, double? Sharpness, double Grid, int? JpegQuality, double LightA, double LightB, bool IsEmpty);
public enum SameHow { File, Picture, Mirrored, Crop }
public sealed record SamePair(string A, string B, SameHow How);          // Crop: B lies in A
public sealed record CheckedPicture(string Name, long Length, DateTime LastWriteUtc, string? Caption, PictureMeasure? Measure); // Caption null: cannot be read; Measure null: none, or of another file
public sealed record CheckFinding(CheckKind Kind, CheckWeight Weight, IReadOnlyList<string> Pictures, bool IsAboutSet, string Basis, CheckFacts Facts)
{ public CheckGroup Group { get; } public string Id { get; } public string Fingerprint { get; } }
public sealed record CheckFacts(int? Width = null, int? Height = null, string? Word = null, int? Count = null, string? Text = null, SameHow? How = null, bool CaptionsDiffer = false);

public static class CheckRules { public static IReadOnlyList<CheckFinding> Judge(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs, CheckSettings settings, LoraKind kind); }
public enum CheckVerdict { NotReady, LookFirst, ReadyAsFar, Ready }
public sealed record CheckSummary(CheckVerdict Verdict, int? Number, int InOrder, int Judged, int Fixes, int PicturesToLookAt, int Notes)
{ public static CheckSummary Of(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<CheckFinding> findings, IReadOnlySet<string> fine, bool everythingWasChecked); }
```

- `Id` is the kind and the pictures' names (for the set: the kind and `Facts.Word`): the row on the page. `Fingerprint` is 16 hex digits of SHA-256 over kind and `Basis`: what "It's fine" is
  remembered by. `Basis` holds name, size and time of its pictures, for kinds of the group Caption also their captions, and for the set only its text or word.
- A picture counts as judged when it has a measure in state Measured or Unreadable. Animated ones and those without a measure are in no finding and in no number.
- **Weights:** as in the design's table. TriggerMissing is Look for a style. NoCaption is Fix; NoCaptions one Look for the set. JpegDamage is Note over 1.05 (or a table quality up to 78) and Look over
  1.10 (or up to 55); Task 6 sets these three numbers. An empty picture gets no other finding about its look.
- **Text:** the trigger is found with `(?<!\w)…(?!\w)`, any case. TriggerQuestion only while `Trigger` is null: at least 2 captions, and at least half of all, begin with the same word and a comma. Refusal and
  boilerplate are only looked for at the caption's start, behind the trigger. Tags: at least 2 commas and at most 3.5 words per piece; one short piece of up to 3 words is neither. CutOff: a
  sentence caption without `. ! ? … " ' )` at its end while at least 80 % of at least 5 sentence captions have one. MixedStyle: at least 5 captions of a known style, at most 20 % of the other
  one. TriggerTwice, Boilerplate, LongCaptions are one Note for the set that names its pictures. SameCaption ignores case and blanks and counts caption files, not pictures.

- [ ] **Step 1: tests of `PictureMath`** on made arrays: `Sharpness` of fine noise is over 0.6 and of the same noise averaged over 5 × 5 under 0.33 (levels made by box averaging in the test);
  fewer than 4 tiles is null; `Grid` of noise is under 1.02 and of noise with a step of 12 at every 8th column and row over 1.05, also when the first 3 columns are cut off; `Light` of (200, 100, 100) has A > 60 and B = 0, and
  black gives no NaN; `Hash` of a picture and of its mirror's mirror are equal, `Distance` counts bits.
- [ ] **Step 2: tests of `SamePictures.LiesIn`**: made scenes of 30 random soft discs, 192 px. A crop with 10, 24 and 40 % off lies in its picture; another scene does not; a flat picture lies in nothing; a wide one in a tall one does not throw.
- [ ] **Step 3: test of `JpegTables.QualityOf(ReadOnlySpan<byte>)`**: a hand-made DQT segment with the standard's luminance table at quality 50 answers 50, at 90 answers 90 (±2); a PNG and a cut-off file answer null.
- [ ] **Step 4: tests of `CaptionRules` and `CheckRules`**, one fact or theory row per line of the design's table, both sides of each limit, and:
  `ATriggerInsideALongerWord_IsMissing`, `ATriggerWithACommaOrAnS_IsThere`, `AnUndecidedTrigger_IsAQuestionAndNoFinding`, `HalfTheTagsBeginWithOneGirl_IsOnlyAQuestion`, `PicturesThatShareACaptionFile_AreNoSameCaption`,
  `TheTriggerAloneOnEveryPicture_IsANote`, `ACaptionThatCannotBeRead_IsNotMissing`, `ADarkSet_HasNoFinding`, `ASetInOneShape_HasNoFinding`, `AnOrangeSet_HasNoFinding`, `OneOrangePictureOfTwelve_IsNamed`, `OnePicture_Works`, `NoPicture_Works`.
- [ ] **Step 5: tests of `CheckSummary`**: caps 49 and 89; Notes change nothing; "It's fine" takes a finding out; its fingerprint changes with the picture's time and, for a caption finding, with the caption, and a picture
  finding's does not change with the caption; a finding about the set caps and does not count against pictures; no judged picture gives no number.
- [ ] **Step 6: run them** (`dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter Checking`): they do not compile. **Step 7: write the six files** until they pass. `LiesIn(a, b)` takes `GreyPicture(byte[] Pixels, int Width, int Height)` of 192 px;
  it searches at 48 px first (area average, all eleven sizes, plain sums with `Vector<float>`) and goes on at 96 px around the best three places only when one is over 0.75. **Step 8: commit** `feat: the rules of the dataset check`.

### Task 2: What is kept

**Files:** Create `CheckFile.cs`. Modify `DatasetEditor.cs` (`MoveIntoVersionOne`, `Copy`). Test `CheckFileTests.cs`, `DatasetEditorTests.cs`, `DatasetExportTests.cs`.

**Produces:**
```csharp
public sealed record CheckedOnce(DateTime AtUtc, int? Number, int Fixes, int Looks, int Notes);
public sealed record CheckRecord(CheckSettings Settings, IReadOnlyDictionary<string, PictureMeasure> Pictures, IReadOnlyList<SamePair> Pairs, bool IsComplete,
    IReadOnlySet<string> Fine, IReadOnlyList<CheckedOnce> History) { public static CheckRecord Empty { get; } public CheckedOnce? Last { get; } }
public sealed record CheckRead(CheckRecord Record, string? Problem);
public static class CheckFile
{
    public const string FileName = ".studio-check.json";
    public static CheckRead Read(string versionFolder);
    public static CheckRecord Change(string versionFolder, Func<CheckRecord, CheckRecord> change);  // read, change, write under one lock per folder; throws DatasetFileException
    internal static void TakeAlong(string from, string to);                                       // the settings and "It's fine" only
}
```

- [ ] **Step 1: tests:** a round trip of everything; the history keeps the newest 20; a missing file is `Empty`; a damaged one is `Empty` with a problem and becomes `.bad` with the next change; `"version": 2` is never written over ("… was made by a newer Studio");
  a folder that is gone makes no folder; two changes at once both arrive; an unknown word in the settings is the default of that field alone.
  Editor: an old dataset's file goes into `V1`; a copied version has the settings and "It's fine", no pictures and no history; an empty new version has no file. Export: the file is not exported.
- [ ] **Step 2: write it** as `DatasetRatings` does (`AtomicFile.Parse`, `WriteAllText`). **Step 3: all Core tests green, commit** `feat: the check's results stay with the version`.

### Task 3: The run

**Files:** Create `PictureMeasurer.cs`, `IDatasetChecks.cs`, `DatasetChecks.cs`; register both in `HostServiceCollectionExtensions.cs`. Test `tests/…Electron.Tests/Services/Datasets/Checking/`, and `Support/MadePictures.cs` (a detailed drawing
with a seed; blur, enlarge, JPEG, colour, mirror, crop of it).

**Produces:**
```csharp
internal sealed record Measured(PictureMeasure Measure, byte[] Content, ulong Hash, ulong MirrorHash, GreyPicture Grey); // Content: SHA-256 of the file
internal static class PictureMeasurer { public static Measured Measure(DatasetMedia media, CancellationToken ct); }        // throws IOException, UnauthorizedAccessException

public enum CheckPhase { Looking, Comparing }
public enum CheckEnd { None, Done, Stopped, Failed }
public sealed record CheckRun(int Id, string Folder, CheckPhase Phase, int Done, int Total, CheckEnd End, string? Problem, CheckRecord? Result);
public interface IDatasetChecks
{
    CheckRun? Current { get; }
    event Action? Changed;                       // any thread
    bool Start(DatasetVersion version, LoraKind kind);   // false: one runs
    void Stop();
}
```

- The file is read whole into memory once, so its numbers and its hash are of the same bytes. The picture is turned upright, laid on white, and scaled to 1024 px for sharpness and colour
  with the two-step filter of `TaggerPicture` (its `Resize` moves to `Services/Imaging/SkiaScaling.cs`; both use it). The grid is measured on the full picture.
- `AnimatedPicture.Of` decides about moving pictures; `NotAPicture`, or a decoder that fails, is `Unreadable`. A lock, a missing file or too little memory is neither: the picture gets no measure and is named in the log.
- Half of the processor's threads, at most 8. After measuring, `DatasetMediaKeys.IsAsListed` must still hold, or the measure is thrown away.
- What was measured of the last version stays in memory (by `DatasetMediaKeys.KeyOf`), also which pairs were compared: "Check again" looks only at what changed.
- Not checked: videos and what is rated Trash. A stop keeps the measures and leaves `IsComplete` false. A record that cannot be written ends the run `Done` with `Problem` and the `Result` in memory.

- [ ] **Step 1: tests of the measurer** on made pictures: undamaged none of the limits passed; blur 2 px and 4 × enlarged under 0.33; JPEG 50 as PNG over 1.05; a turned JPEG has its upright size; one colour is empty; a text file named `.png` is `Unreadable`; a held file throws.
- [ ] **Step 2: tests of the run**: a set with a blurred, a mirrored, a cropped and a doubled picture ends with exactly these pairs and measures in the file; Trash and videos are left out; an animated GIF is `Animated`; a second run after one file changed measures one
  picture (`Measures`, a counter for tests); a stop keeps what is there; a folder that goes away ends `Failed` with a sentence; a second `Start` is refused; a file replaced while it is measured has no measure (a hook before the last look); the log
  has the step and no name in a message (`TestLog`).
- [ ] **Step 3: write them, all green, commit** `feat: the check's run measures the pictures of a version`.

### Task 4: The words, and the step in its places

**Files:** Create `CheckWords.cs` and its tests. Modify `DatasetPage.razor` (`StepName`), `DatasetHeader.razor` (`("check", "Check")` before Train), `DatasetLinks.cs` (comment), `DatasetPictureItem.cs` (`bool IsCaptionUnreadable`),
`TrainStep.razor`, `CaptionRunBar.razor`, `VersionView.razor`.

**Produces:** `CheckWords.Verdict(CheckSummary)`, `Line(CheckSummary, DateTime at, DateTime now)`, `LeftOut(CheckView)`, `Title(CheckFinding)`, `Why(CheckFinding)`, `Progress(CheckRun)`, and
```csharp
internal sealed record CheckView(CheckRecord Record, IReadOnlyList<CheckedPicture> Pictures, IReadOnlyList<CheckFinding> Findings, CheckSummary Summary, LoraKind Kind,
    int Videos, int Animated, int Trash, int NotMeasured)
{ public static CheckView Of(CheckRecord record, IReadOnlyList<DatasetPictureItem> items, LoraKind proposed); }
```

- Verdicts: "Not ready: 2 things to fix", "Look at these 6 pictures first" ("Look at this picture first"; only a finding about the set: "Look at this first"), "Ready, as far as it was checked", "Ready".
- `VersionView` reads the record when it opens the version, when a run of its folder ends, and on every look at the folder. It makes the `CheckView` when the step is `check` or `train`.
- The proposed kind is the category whose name contains "character", "style" or "concept".
- Train: `Check: <verdict>` with the number, or "Not checked yet", and the link "Open the check". Captions: after a run that wrote something, the run's bar has the link "Check them".

- [ ] **Step 1: tests** of the words (each kind has a title and a reason; singular and plural; a `CheckView` with videos, Trash, a changed and an unreadable picture), and in `DatasetPageTests`: the four steps, `?step=check`, the Train line before and after a check.
- [ ] **Step 2: write it. Step 3: green, commit** `feat: the dataset page has a Check step`.

### Task 5: The step itself

**Files:** Create the four components; `app.css` (`.ck-*`, at the end of the dataset block). Test `tests/…Electron.Tests/Components/Datasets/CheckStepTests.cs`, `BetterCaptionTests.cs`, `Support/FakeDatasetChecks.cs`.

- **Head:** number, verdict, line, the three settings, "Use it" beside a proposed trigger word, what was checked and what was not, "Check" / "Check again" / "Stop" with progress. While another version is checked the button is off: "Another dataset is being
  checked, 12 of 37". Before a check it waits for `_ratingSave` and the caption saves.
- **Rows:** one per picture with all its findings of the filter, and one per finding about several pictures or the set (up to 12 small pictures, "and N more"). Order: Fix, Look, Note, then by name. Filters: All (Fix and Look), Caption, Picture, Twice, Notes, Ignored, each with its number
  of rows. 200 rows at a time, "Show more".
- **A row stays until the filter is changed, a check ends or the step is left**, also when its findings are gone. It then says "In order now", "Ignored" (with "Take it back"), "Rated Trash" or "Changed since the check" and is dimmed; its caption box stays with Undo.
- **Per picture:** a click opens the viewer; `CaptionBox` for rows with a finding of the group Caption; "👎 Trash"; "It's fine" per finding; "⋯" is `VersionView.OpenMenu`. For several pictures each has its name, its caption as text, "👎 Trash" and "⋯".
- **`BetterCaption`:** there while the engine is ready (`CanWrite`) and the finding is about the picture's caption. As in `WriteCaptionsDialog`: `TooFullAsync`, "Try it anyway", `TryAsync` with the setting the dialog was left at and the confirmed trigger word (else the proposed one of `CaptionChoice.TriggerOf`). Old and new stand side
  by side; "Use it" commits to the item's `CaptionHistory` and saves through the same callback as the box; "Leave it" closes. One try at a time in the step. `DoneTrying` when the step is left.
- A change of the settings or "It's fine" that cannot be saved is said, and counts on the page all the same.

- [ ] **Step 1: tests** (over real folders, `DatasetPagesContext`): never checked; running; stopped; each filter and its number; a missing trigger fixed in the box leaves its row with Undo, and the verdict changes at once; "It's fine", taken back, and back again after a restart of the page; Trash; the
  trigger question and "Use it"; a kind from the category and a changed one; a replaced picture; SFW mode while a run goes on (the page of a hidden version is gone, the run is not); a try, "Use it", "Leave it", a full card, a failed try.
- [ ] **Step 2: write it. Step 3: green, commit** `feat: the check's findings with everything to act on them`.

### Task 6: Real sets, and the end

**Files:** Create `tests/…Electron.Tests/Services/Datasets/Checking/CheckRealSetsTests.cs`. Modify `CLAUDE.md` (a section under "Datasets", the test command), the design ("As built").

- [ ] **Step 1:** the opt-in test: `STUDIO_TESTS_CHECK_SETS` names a folder with one folder per set. It copies nothing into the repository and writes nothing there; it prints the design's table for the picture checks and pairs, and how many captions each text rule names. Without the variable it does nothing.
- [ ] **Step 2:** run it on copies of the owner's sets in the scratchpad. Pass: Look names at most 1 in 100 undamaged pictures per check, Note at most 4 in 100; else change the limit (the JPEG numbers above) or leave the check out, and say so in the design. "Cut off" and "mixed" become Look only when they pass.
  160 pictures are compared in under half a minute.
- [ ] **Step 3:** the app itself with `DIFFUSIONNEXUS_STUDIO_DATA` on a scratch folder and copied sets, on the BenQ: a check, a fix, "It's fine", a restart, 1,000 px wide, SFW mode.
- [ ] **Step 4:** code review by a fresh Opus subagent at high effort with this plan and the diff; work it in; again until nothing important is left.
- [ ] **Step 5:** all tests, all script tests, the licence gate; push; the PR ("Closes #139"), with what to try. Delete the copies.
