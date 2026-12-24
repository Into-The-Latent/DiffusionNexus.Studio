# Gallery: tag pictures in Studio, "Check my pictures" (#82)

Plan for issue #82 of `Into-The-Latent/DiffusionNexus.Studio`, milestone "Gallery". One issue, one PR, branch
`feature/82-gallery-check-pictures`.

**The branch starts from `feature/99-unified-console`** (the Unified Console, pull request #100, not merged when this
was written), because the feature logs its steps through it (decision 11). **Its own pull request is opened only when
#100 is in `main`,** with `main` as its base, so that it shows this feature alone; the builder opens none. Both open
points of the draft are answered by the owner (2026-12-23), see decisions 10 and 11.

## Goal

A button in the Gallery, **Check my pictures**: Studio's own tagger looks at the pictures of the gallery folders that nobody
has checked yet (or that changed since), and stores each one's content rating and tags. SFW mode then hides the NSFW ones
instead of blurring everything unknown, "N pictures are not checked for NSFW" goes down, and #83 gets tags to filter by. The
run is started by the user, shows its progress, can be stopped, and what was done stays.

## What exists today (read before you start)

- **Old app, read-only reference** (`E:\Repos\DiffusionNexus`): `DiffusionNexus.Service/Services/ImageTaggingService.cs`
  (preprocessing, `LoadTagList`, `SelectTagsAndRating`), `OnnxSessionHost.cs` (session options), `OnnxModelManager.cs`
  (file names, URLs), `TagIndexService.cs` (the run), their tests in `DiffusionNexus.Tests/Service/Services/`.
- **Studio's store for tagger data** (#75): `src/DiffusionNexus.Studio.Data/Library/GalleryMarks.cs` (`IGalleryMarks`:
  `GetAsync`, `SetMarkAsync`, `GetTagsAsync`, `Changed`), entities in `Data/Store/Entities/` (`GalleryFileCheck` with
  `PathKey` unique, `FileSize`, `FileLastWriteUtcTicks`, `RatingLabel`, `RatingScore`, `CheckedAt`, `Source`;
  `GalleryTagName`; `GalleryFileCheckTag`), `GalleryPathKey`. Only the import from the old app writes checks today
  (`Data/Legacy/LegacyImporter.cs`, `ImportRatingBatchAsync`), and it only adds: a path that has any check is skipped.
- **From label to verdict:** `src/DiffusionNexus.Studio.Core/Gallery/GalleryNsfwRules.cs` (`Judge`, `Belongs`: same size, time
  within 1 s, never a video; "general" and "sensitive" are safe).
- **The Gallery:** `Services/Gallery/GalleryList.cs` (`IGalleryList.Current.Files`, all files of the gallery folders),
  `GallerySession.cs` (counts "not checked" over the shown files, reads everything again on `IGalleryMarks.Changed`),
  `GalleryPage.razor` (`NotCheckedText`, the line `ga-unchecked`).
- **Downloads:** `src/DiffusionNexus.Studio.Downloads`: `IDownloads.AddAsync(DownloadRequest)` takes any URL and any full
  folder path, with progress, resume and a SHA-256 check; `DownloadKind` (five kinds, stored by name, appended only),
  `ModelKinds` (`IsModel`, `Name`, `Subfolder`, `All`), the test `EveryKind_HasAHandler`. Rule in `CLAUDE.md`: nothing
  outside the Downloads project opens a connection for a file.
- **A long job that survives page changes:** `Data/Legacy/LegacyImportService.cs` (`Current`, `Changed`, `Start`, `Cancel`, a
  synchronous reporter, never throws), `Services/Library/ImportRunWatcher.cs`, `Components/Pages/LoraViewer/
  ImportProgressLine.razor`, `Components/Pages/Settings/LegacyImportSection.razor`.
- **Pictures with SkiaSharp:** `Services/Datasets/DatasetPreviews.cs` (open sharing read/write/delete, `SKCodec`, scaled
  decode, `Upright` for the EXIF orientation).
- **Licences:** `CLAUDE.md` ("Licences"), `docs/third-party-licenses.md`, `Scripts/Generate-ThirdPartyNotices.ps1`,
  `Scripts/license-data/supplements.json`, `allowed-licenses.json`, `exceptions.json`.
- `StudioPaths` in `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`: there is no folder for model files of
  Studio's own tools yet.

## Decisions (all decided)

1. **The library is `Microsoft.ML.OnnxRuntime`** (the plain package: processor only, no DirectML), the newest stable version
   on nuget.org when this is built, referenced by the Electron project only. Reason: the owner's answer of 2026-12-23. No
   other new package. Telemetry is switched off in code before the first session is made
   (`OrtEnv.Instance().DisableTelemetryEvents()`), because the package's `Privacy.md` says it is on by default in official
   builds.

2. **The model is the old app's:** `SmilingWolf/wd-vit-tagger-v3` (Apache-2.0), files `model.onnx` (about 379 MB) and
   `selected_tags.csv`. They are fetched from Hugging Face **at one fixed revision** (the commit `main` points at when this
   is built, written into the code as a constant) with each file's size and SHA-256 as constants, so everybody gets the
   same files and a broken download is noticed. Read the revision, sizes and hashes from Hugging Face yourself and say in
   the report how.

3. **The files come through Studio's download queue**, never by a connection of the tagger's own.
   - A new `DownloadKind` (appended last, for example `StudioTool`) with a handler that does nothing after the file is
     saved; it is no model (`ModelKinds.IsModel` false, not in `ModelKinds.All`, no ComfyUI folder, never offered in a
     dialog). Every place that switches over the kinds is looked at; the test that wants a handler per kind stays true.
   - They go into a new folder `StudioPaths.ToolModelsFolder` (`<data>\models`), sub-folder `tagger`. It is not a cache:
     nothing deletes it.
   - Two rows show in the downloads panel like any download ("Picture tagger", "model" / "tag list", asked by "Gallery");
     the user can pause or cancel them there, and the run then ends with a sentence that says so.
   - The tagger uses the path the queue reports for the finished job (a name may get a suffix), and it checks size and
     hash of what lies there before every run; files that do not match are fetched again.

4. **What a run looks at:** every picture in `IGalleryList.Current.Files` (all gallery folders, whatever the page's filters,
   search or content mode show) that has no check belonging to it by `GalleryNsfwRules.Belongs`. Never a video. A picture
   the user marked himself is checked too (its tags are wanted; his mark still wins). Newest first. "Check all again" (the
   old "Rebuild") is the same run over every picture; an old check is replaced when its new one is saved, nothing is
   deleted beforehand, so stopping loses nothing.

5. **How a picture is checked:** as the old app does (`ImageTaggingService`), ported, with two differences.
   - Same: input size from the model, scale so the longer side fits, pad to a square on white, BGR, values 0 to 255,
     NHWC; rating = the strongest of the four rating words; tags = general and character words at 0.35 or more, strongest
     first.
   - Different: the EXIF orientation is honoured (Studio's `Upright`), and a JPEG may be decoded at a reduced size when
     that is still at least the model's input size. Both are written into "As built".
   - A file that cannot be read, or that has another size or time after it was read, is not written; it counts as
     "could not be checked" and is tried again by the next run.
   - One picture at a time. The session uses half of the processor's cores (at least one), so the PC stays usable during
     a run of hours. The session is released when the run ends.

6. **Where the code lies.** What needs no native library (the tag list, the choice of rating and tags, the geometry of the
   padding, the run's rules) is plain C# with unit tests; ONNX Runtime and SkiaSharp are only touched in
   `src/DiffusionNexus.Studio.Electron/Services/Gallery/Tagging/`, behind one small interface
   (`IPictureTagger`: load, tag one file, unload), so every test of the run uses a stand-in. No new project.

7. **Saving.** `IGalleryMarks` gets one new method that saves a batch of checks: for each path, the check row is replaced
   (same `PathKey`) with its tags, `Source` "Studio", in one transaction per batch; it raises `Changed` once per batch. A
   batch is 25 pictures or 10 seconds, whichever comes first, and the last one is saved when the run stops for any reason.
   The marks table is never touched. A tag word that another writer added meanwhile (the unique name) is read again and
   the batch tried once more. `FakeGalleryMarks` in the tests follows.

8. **The run is a singleton service** built like `LegacyImportService`: `Current`, `Changed`, `Start(all again or not)`,
   `Stop()`; one run at a time in the whole app; it survives page changes and windows; it never throws; its end state says
   how many were checked, how many could not be, and whether it was stopped or failed with which sentence. It does not
   start while the import from the old app runs, and says so. A library that is not open ends it with a sentence.

9. **The page.**
   - A real button **Check my pictures** beside the line that says how many are not checked. It opens a dialog that says
     what will happen, with real numbers: how many pictures will be looked at (of all gallery folders, not only the ones
     shown), that the tagger is downloaded first when it is not there (about 380 MB, once), that it runs on the processor
     and can take long, and a checkbox "Check all pictures again". Buttons "Start" and "Cancel".
   - While it runs, the page shows one line with the progress and a "Stop" button (the pattern of `ImportProgressLine`):
     first the download's progress, then "Checking 120 of 5,300…", and from the 20th picture on how long it will still
     take, worked out from the speed so far. The button is not shown while a run goes.
   - When it ends: one sentence with the numbers. The grid follows by itself as checks arrive (SFW mode hides what turns
     out NSFW; a blurred tile becomes sharp when it is safe).
   - Nothing in these texts names a file, so they are the same in SFW mode.
   - Every window shows the same run.

10. **The licence exception is given** (the owner, 2026-12-23, asked in plain words and answered "yes"): Studio may use
    Microsoft's ONNX Runtime although the notices bundled in its package name the Intel Math Kernel Library (Intel
    Simplified Software License) and Eigen (Mozilla Public License 2.0), which are not on Studio's allow-list.
    - `Scripts/license-data/exceptions.json` gets two entries in the shape of the two that are there (`package`,
      `version` "*", `license`, `reason`, `decidedBy` "owner", `date` "2026-12-23"): "Intel Math Kernel Library, named
      in the notices of Microsoft.ML.OnnxRuntime" (Intel Simplified Software License) and "Eigen, named in the notices
      of Microsoft.ML.OnnxRuntime" (MPL-2.0). Reason of both: bundled by Microsoft in its ONNX Runtime package, used
      unchanged for the Gallery's "Check my pictures", notices shipped. Nothing is added to `allowed-licenses.json`.
      The file's own comment says a builder never adds an entry on its own: these two are the owner's, written here.
    - The package's `ThirdPartyNotices.txt` and its licence file travel with the app (task 1's test).
    - What follows from the two licences is written into `docs/third-party-licenses.md`: the notices are shipped; no
      text, splash or site says "powered by Intel" or uses Intel's name as an endorsement; Studio changes no file of
      Intel's or of Eigen's (a changed Eigen file would have to be published).
    - **Only the plain package.** DirectML or any other execution provider is not covered and needs the owner's own word.

11. **The feature writes its steps into the Unified Console** (#99; read `CLAUDE.md`, "The log (Unified Console)", before
    the first line). Through `ILogger<T>` and the helpers of `Core/Logging/LoggerNotes.cs` only, message = fixed words
    and numbers, everything from outside = detail.
    - A `Step` for each thing that takes time: the tagger's files being checked on disk (size and hash), their download
      being asked of the queue, the model being loaded (with the session's thread count and how long it took), the run
      itself ("Checking pictures: done in 41 min (5,300 checked, 12 could not be checked)", or "stopped after …", or
      "failed after …").
    - Info per saved batch is too much: one Debug line per batch (count and time), no line per picture at Info.
    - A picture that could not be checked is not a line of its own: the run's end line carries the count, and its detail
      lists the paths with their reasons (`LogText.List`, which cuts after 50).
    - A refusal to start (a run already goes, the import runs, the library is not open, the download was cancelled) is a
      warning with the reason.
    - Every caught error that the run goes on after is a warning where it is caught; the error that ends the run is an
      error.
    - No message names a file, a folder, a tag or a rating word: those are details, so the screen shows none of them in
      SFW mode. Tests with `TestLog`: the lines are there and `NoMessageHolds(…)` the names.

## Out of scope

- The graphics card (DirectML): its own issue, if the owner wants the speed and gives the licence exception.
- Starting a run by itself, on a schedule or when files arrive.
- A setting for the threshold or for the number of cores.
- Filtering by tags (#83).

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings), the tests named, commit, push.

1. **The package and its licences.** The reference; `supplements.json` entries for the package, for `.Managed` and for the
   bundled `ThirdPartyNotices.txt`, and the `exceptions.json` entries of decision 10; the generated
   notices and inventory; a test that the bundled notice travels with the app (the old app's
   `WhenOnnxRuntimeIsLoadedThenItsBundledNoticeTravelsWithIt` is the model). Check: licence gate green; after a
   `dotnet publish` of the Electron project (as #81's check did, no packaging run), `onnxruntime.dll` lies in the output.
2. **The plain parts** (Core): tag list, choice of rating and tags, padding geometry; the old app's tests ported.
3. **Saving checks** (Data): the new method with its tests (replace, tags, marks untouched, the tag-word race, `Changed`).
4. **The tagger** (Electron, behind `IPictureTagger`): session, decode, tensor. A test that runs the real model is opt-in
   (it needs the model file) and is run by you once, with the model in the scratch folder: the four rating words come out,
   the same picture gives the same answer twice, and **how long one picture takes on this PC** (state it: the owner wants
   that number).
5. **The download kind and the tool folder** (Downloads, Core), with tests.
6. **The run service**, with tests on a stand-in tagger: which files, the order, batches, stop keeps what was done, a file
   that fails or changes, all again, one run at a time, the import running, the library not open. Mutations per rule.
7. **The page:** button, dialog, progress line, end sentence; tests; mutations.
8. **Headless check and documents.** The built exe from a copy of the output with `DIFFUSIONNEXUS_STUDIO_DATA` on a scratch
   folder and generated pictures only: the whole way for real (the download through the queue, about 380 MB, then the real
   tagger over a few hundred generated pictures), a stop in the middle and a second run that goes on, "check all again", a
   picture replaced between two runs, SFW mode during a run. Numbers and screenshots. `CLAUDE.md` and "As built".
   **Nothing may reach the real clipboard, Recycle Bin or mouse; never the owner's pictures.**

## Open points

None. If the licence gate reports anything for the package beyond the two licences of decision 10, stop and report:
that is a new decision of the owner's, not one to settle while building.
