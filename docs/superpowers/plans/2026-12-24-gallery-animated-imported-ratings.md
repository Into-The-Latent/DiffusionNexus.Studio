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

## As built (2026-12-24)

All ten decisions as written. What they left open, or what was found out while building.

- **What was found is said of the rating, not of the file** (decision 6, "size and time are the same"). A rating may be up to a second away from its file's time
  (`Belongs`: the old index and other file systems keep less), while the library compares exactly. So `StillFound` carries the rating's own size and time, and the look asks the disk
  whether the file is the rated one. With the file's own time such a picture would never be noted, and looked at by every pass for ever.
- **That a picture was looked at makes no other rating of one that counted before:** `GalleryItem.Judge` keeps the rating's instance when nothing but `IsStill` is new. Otherwise every
  batch of the pass would arrange the whole gallery anew because of its NSFW pictures, and take the tags of the open one off the viewer for a moment.
- The pictures are looked at in the list's order, the newest first: what a page shows first is known first.
- A batch that cannot be saved ends the pass: a warning, the first of a row only, and the step ends as "stopped". What was not saved is looked at by the next pass. So does a library
  that cannot be read.
- **The log:** a pass that finds nothing, for files the last one could not read either, ends at Debug. Every focus of the window makes passes, and one locked file would fill the console.
- `GallerySession` holds `IStillLook` in a field nobody calls: that it exists is its whole use there.
- A pass that is ended because the app ends saves nothing more. Whoever waits for it is told that it ended, not that it was cancelled.
- "Never a video" needed no line of its own in the look: no rating belongs to a video.
- The design had no table of known limits; its new section for #101 has one.
- Between the first two commits and the fourth, every safe rating counts for nothing. No build of these is meant to be used.

### Measured, headless, on generated files

The built exe (Release) without Electron, a data folder of its own. 8,000 pictures of 0.5 to 0.6 megapixels (4,800 JPEG, 3,000 PNG, 200 that move: GIF, WebP and PNG in turn), 2.3 GB; all with
an imported rating and 25 tags, 300 of them "explicit" (15 of these move). The library was as before the update, without the column: the start backed it up and migrated it (0.6 s).

- **The pass: 2.7 s for 8,000 files, about 3,000 a second** (the log's line: 7,800 still, 200 not still, none that could not be read). The files had just been written, so Windows still
  had them in memory; from a sleeping or slow drive it takes longer.
- From the opening of the page: 1.8 s until the first numbers (300 hidden, 7,700 not checked), 2.6 s until the first screen's still pictures were sharp, 4.5 s until the last batch had
  arrived (185 not checked: the ones that move and are not "explicit"). The number fell with each of the 16 batches.
- The page was looked at in every frame: **in none was an "explicit" picture anywhere in it, and in none was one that moves drawn sharp.**
- The second start looked at nothing: no line of the look in the log, 185 not checked from the first number on, and the still pictures sharp from the first tile on.

### Mutations

Each rule of decisions 1, 2 and 4 to 9 was broken in a copy, one at a time (53), and a test failed for each.

| Broken | Caught by |
|---|---|
| 1: an NSFW rating counts only for a still picture; a safe one always; "nobody looked" is "still"; `Counts` without `Belongs`; `Judge` with `Belongs` | `TheWholeTable`, `SafeCounts_OnlyForAPictureKnownToBeStill_AndNsfwAlways` |
| 2: `GalleryItem` asks `Belongs` | `ASafeRating_OfAPictureNotKnownToBeStill_IsNone`, `TagsCount_WhereTheRatingCounts_AndComeWithWhatTheLookFinds` |
| 2: `PictureChecks` asks `Belongs` | `ARatingThatDoesNotCount_IsNone` |
| 4: the tagger's row without `true`; the column not read | `ACheck_IsSavedWithItsTags_AsStudios`, `ACheckOfStudiosTagger_IsOfAStillPicture_WhateverWasNotedBefore` |
| 5: which files, their identity before and after, the passes, the batches, four at once, the list gone through once, the end | `StillLookTests` (26 mutations) |
| As built: a rating that was looked at is another one to `GalleryItem` | `ThatAnNsfwPictureWasLookedAt_ChangesNothingAboutIt` |
| 6: any size, any time, over what is noted, news without a change, not after a mark, without saying that it waits | `WhatWasFoundOfAnotherFile_IsNotNoted`, `WhatIsNotedAlready_Stays_AndIsNoNews`, `AMarkThatWaits_GoesBeforeWhatWasFound`, `WhatWasFound_SaysThatItWaits_UntilItEnded` |
| 7: JPEG or BMP through Skia, no picture as a still one, every PNG still | `JpegAndBmp_AreToldByTheirFirstBytes_WithoutADecoder`, `WhatAFileIs_IsKnownFromItsBytes_NeverFromItsName` |
| 8: the run does not wait; "Check all pictures again" or the question waits | `ARun_WaitsForTheLook_AndLeavesOutWhatItFoundToBeStill`, `CheckAllAgain_DoesNotWaitForTheLook`, `TheQuestion_DoesNotWaitForTheLook` |
| 9: a step without anything to look at, names in the message, the same refusal at Info | the three tests of the log in `StillLookTests` |

Two were caught by no test at first: a file whose rating is another file's was opened for nothing (the test counts now what is looked at), and `SetStillAsync` without saying that it waits (a test of its
own). A third broke nothing, because the line it took out was not needed; it is gone. A test of the look that waits for what never comes ends after a minute now.

### Known limits found

- What a blurred picture says is not quite true of an animated one with a safe rating: "Blurred in SFW mode: nobody has checked this picture for NSFW yet." Somebody has, its first frame.
  Unchanged (decision 10).
- With nothing but animated pictures left, the question of "Check my pictures" goes on naming them as pictures to look at, and the 361 MB that would be downloaded. The run then ends
  before it fetches anything (#82), and says that they are animated.
- A picture that a cloud folder keeps online only stays "not checked" until it is on the PC (review round 1). Windows shows one of the three signs, "recall on open", only in a folder's
  listing and not to whoever asks for one file; the cloud folders' own files carry the other two. No real cloud folder was tried.

### Review round 1

| Finding | What was done |
|---|---|
| F1: no test failed when the time of a batch was not counted from the last save. | `TheTwoSeconds_AreCountedFromTheLastSave_NotFromTheBeginning`. |
| F2: a save that kept failing wrote "stopped after" at Info in every pass. | From the second refusal in a row on it is Debug (`LogStep.Stopped` takes a level). Found with it: a pass that had nothing to save ended the row, so the next refusal was a warning again. Only a save that worked ends it now. |
| F3: a pass with nothing to look at read all ratings, at every focus, star and batch of the tagger. | `GetNotLookedAtAsync` answers two numbers in one statement; while they and the files are the same as after the last pass that had nothing to do, a pass ends there. |
| F4: it was not said that "no still picture" is final. | `CLAUDE.md` and the design. |
| F5: the look opened files that a cloud folder keeps online only, which downloads them. | `SeenFile` reads the attributes with size and time; such a file is not opened and nothing is noted, with the reason "it is not on this PC". |
| F6: a test read real files twice in a row, which a virus scanner may hold. | What a picture is comes from the test (`PictureChecks.Moves`, `StillLook`'s own seam). The run alone asks for the look there, so the test also fails when it does not wait. |

Why two numbers are enough (F3): a new rating has a higher number than all before it (AUTOINCREMENT), so the highest one changes whenever one is added; without an added one, the count changes whenever
one is looked at or replaced. No code changes a row's size, time or label in place, and none sets `IsStill` back to null. A file that changes makes the list another instance. The question is asked
before the ratings are read, so what comes in between gives another answer the next time.

An idle pass over the real library, in a release build, 30 of them, before and after:

| Ratings | Before | After |
|---|---|---|
| 10,000 | 21 ms, 5.8 MB | 0.8 ms, 64 KB |
| 50,000 | 182 ms, 27.9 MB | 24 ms, 64 KB |

As long as one picture cannot be read, or is not on this PC, every pass has something to look at and is a full one.

### Review round 2

No big finding; no hole found in the idle pass (random sequences of new and replaced ratings, other file lists and passes at once, on the fake and on the real library).

| Finding | What was done |
|---|---|
| A test changed in round 1, `WhatCannotBeSaved_IsSaidOnce_AndLookedAtAgain`, counted on scheduling: the pass that is owed after a save could take the next failure for itself. Shown with a delay of 40 ms before the next pass. | The test waits for the owed pass before it sets the next failure up. |
| A file link to an online-only file is opened: `FileInfo` gives the link's own attributes. Read only; a link could not be made on the reviewer's PC. | Named as a limit in `CLAUDE.md`. Not changed: it could not be tested here, and a link to a file in a cloud folder inside a gallery folder is rare. |
| What an online-only picture costs was only half said. | `CLAUDE.md`: besides the full read, one question to the disk per such file and pass, and a log step that ends at Debug. |
| Windows may show a cloud file as an ordinary one to some programs, for compatibility. | Named: no real cloud folder was tried. |
