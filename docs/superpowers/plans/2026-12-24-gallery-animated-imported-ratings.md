# Gallery: a rating says "safe" only for a picture that is known to be still (#101)

Branch `bugfix/101-gallery-animated-imported-ratings`, from `main` at `8dbf2a2`. One issue, one pull request.

## What is wrong

A rating that the import from the old app brought along for an animated picture (an animated GIF, WebP or PNG) is the rating
of its first frame only. SFW mode trusts it: a file rated "general" or "sensitive" is shown sharp, and the viewer plays the
whole animation. Studio's own "Check my pictures" leaves animated pictures out for this reason; the imported ratings are the
gap that is left.

## What the user gets

- In SFW mode an animated picture is never shown sharp because of a rating. It is "not checked": blurred, with the hint and
  the "Show" button every unchecked picture has, until the user marks it himself.
- A rating that says **NSFW** still counts for it: one frame that is NSFW makes the file NSFW. It stays hidden in SFW mode.
- The first time a Gallery is opened after the update, Studio looks once at every rated picture to find out whether it is
  still. Until a picture was looked at, a "safe" rating of it does not count (it is blurred in SFW mode); NSFW ratings count
  from the first moment. The grid follows by itself as the looks arrive. Nothing new is on the screen for this; the log has
  a step.
- Nothing else changes: no new control, no new text on the screen.

## Decisions (all decided; the reason in a sentence each)

1. **The rule, in one place.** `GalleryNsfwRules` gets `Counts(check, media)`:
   `Belongs(check, media) && (IsNsfwLabel(check.RatingLabel) || check.IsStill == true)`.
   `Belongs` keeps its meaning (the rating is about the file as it is now; never a video). `Judge` uses `Counts` in place of
   `Belongs`. Reason: "NSFW" from one frame is true of the file, "safe" from one frame is not; and content filtering fails
   closed while nobody has looked.
2. **Every caller that asks "does this file have a rating" asks `Counts`:** `GalleryItem.Judge` (so `GalleryItem.Check` is
   null for a rating that does not count, and with it the tags in the viewer and in "Filter by tags"), and
   `PictureChecks.IsUnchecked` (so the question's number and the page's "not checked" number are the same files). `Belongs`
   stays public for the look of decision 5, which needs the identity alone.
3. **What is known is stored on the rating's row.** `GalleryChecks` gets a nullable column `IsStill`: null = nobody looked,
   true = a still picture, false = it moves, or it is no picture Studio can tell. Reason: the row already holds the file's
   size and time, so what was found belongs to exactly that file; a changed file has no rating that belongs to it anyway.
   One migration, `AddGalleryCheckIsStill`, made with the command in `CLAUDE.md` ("Library data"); no default, existing rows
   are null. Never by hand.
4. **`GalleryCheck` (Core) gets `bool? IsStill` as its fifth positional parameter, without a default.** Reason: there are
   eight places that make one; each must say what it knows, and the compiler finds them.
   - `GalleryMarks.GetAsync` reads the column.
   - `GalleryMarks.SaveChecksAsync` (Studio's own tagger) writes `true`: the run has just seen that the file is still
     (`AnimatedPicture.Is` was false and the tagger decoded it).
   - `LegacyImporter` writes nothing (null).
5. **One look per rated file, by a singleton `IStillLook` / `StillLook`** in
   `src/DiffusionNexus.Studio.Electron/Services/Gallery/Tagging/`, registered beside `IPictureChecks` in
   `HostServiceCollectionExtensions`.
   - It follows `IGalleryList.Changed`, `IGalleryMarks.Changed` and `IStudioDatabase.Changed` by itself, and is a constructor
     dependency of `GallerySession`, so it exists from the first Gallery window on and never before. Reason: nothing is read
     at the start of the app.
   - A pass: when the list is read and the library is ready, take `IGalleryMarks.GetAsync`, and for every listed picture
     (never a video) whose rating `Belongs` and has `IsStill == null`, ask `AnimatedPicture.Of(path)`. The file must be the
     same before and after the look (size and time, as `PictureChecks.Seen` does it); if not, or if it cannot be read,
     nothing is stored for it: it stays null and is tried by the next pass.
   - One pass at a time. A change that arrives during a pass makes exactly one more pass after it. A pass that stores
     nothing raises no `Changed`, so a file that can never be read does not make passes without end.
   - Results are stored in batches: when 500 are waiting or 2 seconds have gone since the last save (the clock is the
     injected `TimeProvider`, as in `PictureChecks.Batch`), and at the end. Each batch is one transaction and one `Changed`.
   - Looks run on the thread pool, at most 4 files at once. Reason: a look reads a few bytes; four keep a slow drive busy
     without holding the window's work up.
   - `Task LookAsync(CancellationToken)` : completes when the pass that covers the state at the time of the call has
     ended (it starts one, or joins the one more that is owed). Never throws for a file; throws only when cancelled.
   - A pass with nothing to look at costs the one read of the library and a lookup per rating. The lookup by path over the
     list's files is built once per list state (kept by reference), not per pass.
   - It never looks at a file outside the list (the gallery folders the user set).
6. **New in `IGalleryMarks`: `SetStillAsync(IReadOnlyCollection<StillFound> found, CancellationToken)`**, with
   `StillFound(string Path, long FileSize, DateTime FileLastWriteUtc, bool IsStill)` in Core beside `PictureCheck`. It sets
   `IsStill` only on a row with that path whose size and time are the same **and** whose `IsStill` is still null. One
   transaction; `Changed` once, and only when a row changed. It follows `SaveChecksAsync` for the order of writers
   (`userWrites.LetThemGoFirstAsync`, `userWrites.Begin()`), and `PathsAtOnce` for the size of a question. The user's marks
   are never touched.
7. **`AnimatedPicture` gets `Of(path)`** returning `PictureKind { Still, Animated, NotAPicture }`; `Is(path)` stays and is
   `Of(path) == Animated`.
   - A file that starts with JPEG's bytes (`FF D8 FF`) or BMP's (`BM`) is `Still` without Skia. Reason: they cannot be
     animated, they are most of a gallery, and a browser decides by the same first bytes.
   - PNG: as now (`acTL` before the first `IDAT` = `Animated`, else `Still`).
   - Everything else goes to `SKCodec.Create` as now: no codec = `NotAPicture`, more than one frame = `Animated`, else
     `Still`.
   - The look stores `IsStill = (kind == Still)`. So a file Studio cannot tell is never "known still".
8. **"Check my pictures" waits for the look before it picks its pictures.** In `PictureChecks.CheckAsync(bool allAgain, …)`,
   before `_marks.GetAsync`, when `allAgain` is false: `await _stills.LookAsync(ct)`. Reason: otherwise a run started during
   the first pass would send still pictures with an imported rating through the tagger again (half a second each).
   `PlanAsync` does **not** wait: the question must come at once; during the one-time pass its number can be higher than
   what the run then looks at. That is a known limit.
9. **The log** (rule in `CLAUDE.md`, "The log (Unified Console)"): one step per pass that has something to look at,
   "Looking which rated pictures are still", ending with the numbers (still, not still, could not be read); the paths that
   could not be read are details. A pass with nothing to look at logs nothing. No file's name, tag or rating in a message.
10. **No text on the screen changes.** If the hint of a blurred, unchecked picture says something that is wrong for an
    animated one, report it; do not change it here.

## Out of scope

- Looking at more than the first frame of an animated picture; rating videos.
- A setting, a button or a progress line for the look.
- `GalleryNsfwRules.UncheckedIsNsfw`, the blur of #89, the texts of "Check my pictures".
- The Image Editor; the paused projects.

## Tasks

Each task ends with a green `dotnet build` (0 warnings) and the named tests green, then a commit and a push. Tests never
count on the PC's speed (`CLAUDE.md`: no sleeps, no "it should be done by now"; use `Wait.Until` and the fake clock).

### Task 1: the rule (Core)

- `GalleryCheck` + `IsStill`; `GalleryNsfwRules.Counts`; `Judge` uses it. `StillFound` record.
- Fix the eight construction sites so the solution builds: a test that means "a rating that counts" says `true`.
- Tests in `tests/DiffusionNexus.Studio.Core.Tests` beside the existing ones for `GalleryNsfwRules`: the whole table of
  label (general, sensitive, questionable, explicit, unknown word, empty) × `IsStill` (null, true, false) × belongs (same
  file, other size, other time, video) × mark (none, NSFW, safe) → verdict and source.
- Check: `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~GalleryNsfwRules"` green.

### Task 2: the column (Data)

- Entity property `bool? IsStill` on `GalleryFileCheck`; migration `AddGalleryCheckIsStill`; `GetAsync` reads it;
  `SaveChecksAsync` writes `true`; `SetStillAsync`.
- Tests in `tests/DiffusionNexus.Studio.Data.Tests`: follow `Library/GalleryMarksTests.cs`, `Legacy/LegacyGalleryImportTests.cs`
  and the migration tests in `Store/`.
  - A database at the migration before, with ratings in it, is migrated: the rows are there, `IsStill` is null, and the
    backup rule of the start still holds (the existing tests of it show how).
  - `SetStillAsync`: sets it; not on another size or time; not where it is already set; an unknown path changes nothing;
    `Changed` once when something changed and not at all when nothing did; more paths than `PathsAtOnce`; the marks and
    the tags of the row are untouched (the row keeps its `Id`, so "Filter by tags" does not read it again).
  - `SaveChecksAsync` stores `true`; the import stores null; an import that runs again leaves a row's `IsStill` as it is.
- Check: `dotnet test tests/DiffusionNexus.Studio.Data.Tests` green.

### Task 3: what a file is (Electron)

- `AnimatedPicture.Of` and `PictureKind`; `Is` on top of it.
- Tests beside the existing `AnimatedPicture` tests in `tests/DiffusionNexus.Studio.Electron.Tests/Services/Gallery/Tagging/`,
  on generated files: JPEG, BMP, PNG, animated PNG, GIF with one frame and with two, WebP still and animated, a text file,
  an empty file, a file of two bytes, each also under a wrong extension; a file that cannot be opened throws `IOException`
  as before.
- Check: the existing tests of `AnimatedPicture` and of `PictureChecks` stay green unchanged, besides the new ones.

### Task 4: the look (Electron)

- `IStillLook` / `StillLook` as in decision 5, with a seam for the look itself (`Func<string, PictureKind>`, default
  `AnimatedPicture.Of`) and for the file's size and time, so tests need no real files for the order of things. Registered;
  `GallerySession` takes it; `FakeGalleryMarks` (tests' support) learns `SetStillAsync`.
- Tests (`StillLookTests.cs`, same folder as task 3): nothing happens before the list is read or while the library is not
  ready; a pass looks only at listed pictures with a rating that belongs and `IsStill == null` (not a video, not a changed
  file, not one already looked at, not a file outside the list); what it stores; a file that changes during the look, and
  one that cannot be read, are not stored and are tried by the next pass; one pass at a time; a change during a pass makes
  one more pass and not two; a pass that stores nothing makes no further pass; the batches (500 waiting, 2 seconds on the
  fake clock, the end); at most 4 looks at once; `LookAsync` completes after the pass that covers the call, also when
  called during a pass; cancelling; disposal ends a pass and takes the handlers off; the log's step and that no path is in
  a message.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~StillLook"` green, 20 times in
  a row (a loop in a script file).

### Task 5: the callers (Electron)

- `GalleryItem.Judge` and `PictureChecks.IsUnchecked` ask `Counts`; `PictureChecks` takes `IStillLook` and waits as in
  decision 8.
- Tests, in the existing classes (`GallerySessionTests`, `GallerySessionTests.Tags`, the `PictureChecks` tests):
  - A picture with a "general" rating and `IsStill` null or false: not checked, blurred in SFW mode, counted in "not
    checked", its tags neither in the viewer nor in the tags' list; with `true`: as before.
  - A picture with an "explicit" rating and `IsStill` null or false: NSFW, hidden in SFW mode, its tags count.
  - The grid follows when the look's `Changed` arrives (null → true: sharp; null → false: stays blurred).
  - The user's mark wins in every case.
  - A run of "Check my pictures" waits for the look; a still picture with an imported "general" rating that was not
    looked at yet is not sent through the tagger; an animated one with such a rating is counted as left out; "Check all
    again" does not wait.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~Gallery"` green.

### Task 6: the whole, measured, and the papers

- Headless, generated files only (rules in the handoff): a data folder of its own with a library that holds imported
  ratings for 8,000 generated pictures (most JPEG and PNG, 200 animated GIF/WebP/PNG, 300 rated "explicit"), none looked
  at. Open the Gallery in SFW mode and measure: how long the pass takes; that the "explicit" ones are hidden from the first
  paint; that the animated ones with a "general" rating stay blurred and the still ones turn sharp; that a second start
  looks at nothing (the log has no step). Screenshots of the page before and after.
- Mutations: break each rule of decisions 1, 2, 5, 6, 7 and 8 in a copy, one at a time, and name the test that catches it.
  A rule no test catches gets a test.
- `CLAUDE.md` ("Gallery" and "Library data": the rule, the column, the look), the design's table of known limits
  (`docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`), and an "As built" section at the end of this plan:
  what differs from it and why, the measurements, the known limits.
- Check: the workflow's steps as the handoff names them, all green.

## Known limits (expected; add what the build finds)

- During the one pass after the update, "safe" ratings do not count yet: in SFW mode those pictures are blurred until they
  were looked at, and the question of "Check my pictures" can name more pictures than the run then looks at.
- A rated picture that cannot be read is looked at again by every pass.
- An animated picture's NSFW rating is still its first frame's: a later frame that is NSFW behind a safe first one is
  "not checked", not "NSFW".
