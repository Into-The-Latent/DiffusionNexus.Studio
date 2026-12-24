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

## As built (2026-12-24)

What differs from the decisions above, or was found out while building.

### The package

- **`Microsoft.ML.OnnxRuntime` 1.32.0.** Its `ThirdPartyNotices.txt` **names the Intel Math Kernel Library no more** (1.31.0 did; ggml, MIT, stands in its
  place). So of the two exceptions of decision 10 only Eigen's is in `exceptions.json`, with a row in the inventory and a text in the notices. The
  one for Intel's library covered nothing, and the owner took it out again on 2026-12-24; a version that names the library again is a new question for him.
- The gate does not read what a package's notices name. Besides Eigen they name parts under licences without copyleft that are not on the allow-list either
  (Boost, LLVM's old licence, Pillow's). Those were there when the exceptions were decided, and SkiaSharp's notices are in the same position.
- **The telemetry:** the package's `Privacy.md` says that an event may already be out before `DisableTelemetryEvents()` can be called, and that
  `ORT_DISABLE_TELEMETRY=1` stops all of it. So `TaggerRuntime` sets the variable for Studio's process and then calls the method. The Windows DLL of
  1.32.0 holds no code that sends by itself, only Windows' own event tracing. In the headless check the process had connections to Hugging Face and its
  file server alone, and none after the download.
- The package has C++ import libraries beside its DLLs (22 MB, most of it an Azure provider). They stay out of the app (`LeaveOutImportLibraries`).
  It brings `System.Numerics.Tensors` 9.0.0 (MIT) in by itself.

### The tagger

- Revision `7f6b584d0bd3f55c4531f14ba3d4761b2bccdc0f`; `model.onnx` 378,536,310 bytes, `selected_tags.csv` 308,468 bytes, both hashes in `TaggerModel`. Hugging
  Face's API names the hash of the model; the one of the list was computed from the file, whose git blob hash is the one the API names.
- The two differences of decision 5: a camera's rotation is honoured, and a picture whose format offers smaller sizes is decoded at the smallest eighth whose longer
  side is still at least **twice** the model's, else in full. That is JPEG and WebP; a PNG has only its own size. (Corrected in review round 1.)
- A word the list puts in quotation marks (there is one) is its text; the old app kept the file's quotation marks.
- A model and a list that do not belong together are refused when they are loaded, not at every picture.
- **How long a picture takes: 0.5 to 0.9 s** on the PC it was built on (32 logical processors, 16 of them used, pictures of 1024 × 1536), while other programs
  kept up to half of the processor busy; 0.33 s at the best moments. So 1,000 pictures take 6 to 15 minutes. Reading and decoding is 0.02 to 0.03 s of it.
- The threads do not spin while they wait for each other (`session.intra_op.allow_spinning` 0). With the default the same picture took 0.7 to 2.1 s on the busy PC.

### The run

- What is compared is the file before and after it was looked at, not the list's entry: a run takes hours, and a picture that was saved over since the list
  was read is checked as it is now.
- **A batch that cannot be saved is not lost:** it goes with the next one, and the third refusal in a row ends the run. The last batch is tried three times as well (review round 1).
- The import may be started while a check runs. Both write the table of words, so the import, too, now reads words that came in after its start. Without
  that it ended with an error at the first word the tagger had added.
- "Stop" during the download pauses the two downloads, and the next start continues them. One the user paused in the panel ends the run, as decided; a
  new start continues it as well, because he has just asked for it.
- When nothing is left to check, the tagger is not fetched.

### The page

- The button is there without the line about unchecked pictures too, with "The pictures shown here are checked for NSFW." in its place: "Check all pictures
  again" could not be reached otherwise. It needs a picture in the gallery and an open library.
- The sentence at the end stays until "Close", in every window: a run may end while nobody looks.
- The size is said as everywhere in Studio, in binary units: 361.3 MB.

### The check

Headless, the published Release output (without Electron, a data folder of its own, 400 generated pictures of 0.4 to 2.4 megapixels, three broken files and one with a
video's name), driven at 1600 × 1000 and 1000 × 650:

- The dialog said 403 pictures and 361.3 MB. The queue fetched both files in 13 s, and the panel showed them as "Picture tagger · model · from Gallery". The page
  that had started the run was closed meanwhile; a new one showed the run where it was, and so did a second window.
- Stopped at 111 pictures: 0.5 s until the end was on the page, "Stopped. 108 of 403 pictures checked, and that is saved. 3 could not be checked.", and 108 rows in the
  library. In SFW mode the first 100 of the 120 drawn tiles were sharp by then.
- The second run was about the other 295 and checked 292. After one picture was saved over, the page counted it as not checked, the third run was about 4, and
  its rating and tags were new ones, in one row.
- "Check all pictures again" was about all 403; the old 400 ratings stayed while 25 were already new. Switched to NSFW and back in the middle, to another page and
  back: the run went on.
- A batch of 25 was saved in 13 to 97 ms, one in 429 ms.
- The three broken files are in the detail of the log's last line of each run; no message of the feature holds a name.

- With the final code (the threads that sleep) once more: 98 of 403 in 57 s on a busy PC, and no connection that leaves it.
- 53 faults were built in on purpose, for rules of the tagger, the run, the saving and the page: each is caught by a test. **That was not every rule:** review round 1
  found some of ONNX Runtime's that no test held (below).

Not exercised for real: a picture the tagger calls NSFW (no such picture was used; tests with a stand-in hold it), a pause and a cancel in the panel during the
real download (it was over in 13 s; tests on a stand-in for the queue hold both), a run of hours, and the packaged app inside Electron.

### Review round 1 (2026-12-24)

1. **"Clear list" in the Downloads panel ended the run** when the tag list had arrived and the model was still loading: its job was out of the list, and that
   counted as cancelled. Now its file decides, and it is looked at once. A file with a suffix is found without its job too.
2. **A start right after a stop could end as "paused":** a transfer that is still ending says that it runs, so nobody told it to go on. Every job is told now;
   the queue leaves alone what waits, runs or is done, and lets one that is ending go on after its end.
3. **ONNX Runtime's settings:** sessions are made in one place, `TaggerRuntime.Open`, and there is no `TaggerRuntime` without the telemetry having been switched off.
   - Held by tests: the variable is set before the environment is made, the number of threads, "no spinning" is among the settings.
   - Held by the code's shape alone: that `DisableTelemetryEvents()` is called, and that the settings reach the session. ONNX Runtime gives neither back.
4. **The reduced decode was smaller than its rule:** Skia answers with the nearest size it has, so 6000 × 4000 came as 750 × 500, 1.67 times the square, and WebP was
   decoded smaller although the comment said that only JPEG is. What Skia answers is measured now.
5. **"Every picture in your gallery folders is checked." was said of folders nobody could read.** The question and the end say how many could not be read.
6. **The question said more pictures than the page** when the user had marked some himself. It says now how many those are.
7. **The last batch had one try,** the others three. It has three now, a second apart. The waiting holds a stop up for two seconds at most; a library that is locked
   takes its own time to say so with each try.
8. **The button could stay away for good** when a run ended while the page took in that it had begun.

### Review round 2 (2026-12-24)

1. **An animated GIF or WebP was judged by its first frame,** and SFW mode then showed the whole animation sharp. Animated pictures are left out now, as videos are: not
   saved, not "could not be checked", with a count and a sentence of their own, and one in the question. They stay not checked, and so blurred. Found out when the file is
   opened, by what is in it: more than one frame for GIF and WebP, an `acTL` chunk before the first `IDAT` for PNG. JPEG and BMP, the other formats Studio lists,
   cannot move. An older rating of such a file is not touched, also by "Check all pictures again".
2. **A tagger file another program held counted as damaged,** and 361 MB were fetched into a second file. Now the run ends and says that the files cannot be read right now.
3. **When one of the two downloads was cancelled, failed or paused, the other went on** for a run that had ended. It is paused now, as at a stop.
4. "Stopped. 0 of 403 pictures checked, and that is saved." is "Stopped before the first picture was checked."
5. The sentence about pictures the user marked himself is right for one, and when it is all of them.
6. A test's name promised that the threads do not spin; it holds that the setting is among those that are passed.
7. `SdkFileTransportTests.Fetch_WhileTheJobsEarlierTransferStillRuns…` (#43) gave the first transfer 20 times 20 ms and failed on a busy PC. It waits for that transfer now.

### Review round 3 (2026-12-24)

1. The sentence about the tagger's files that cannot be read says that the console has the name.
2. **With nothing but animated pictures left, every run looked at the tagger's 361 MB and loaded it,** or even fetched it, to end with "0 of 3 pictures checked." It looks first
   whether one of the pictures may be a still one, and ends there when none is. What this look found is not kept for the run: a download may lie between.
3. The pausing after an unexpected error had no test. An error of the pausing itself is only a warning.
4. A comment said that a drive that cannot be asked is told apart from a file that is not there. It is not.

### Known limits

- **A rating the import brought over from the old app for an animated file is that of its first frame,** and SFW mode believes it.
  Closed by #101: a safe rating counts only for a picture that is known to be still.
- A picture on a drive that does not answer holds the run, and its stop, until Windows gives up.
- A file that is no picture is tried again by every run.
- An animated picture is opened again by every run, for its header or its frames. When nothing else is left, that is all a run does: the tagger is neither fetched nor
  loaded. With one other picture among them, also one that can never be read, every run looks at the tagger's files and loads it (about two seconds).
- A damaged file of the tagger stays beside the new one, which gets a suffix: the queue never writes over a file, and nothing deletes in that folder.
