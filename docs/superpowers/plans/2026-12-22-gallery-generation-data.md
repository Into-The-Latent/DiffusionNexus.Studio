# Gallery: how a picture was made (#78) — implementation plan

Issue: Into-The-Latent/DiffusionNexus.Studio #78, milestone "Gallery".
Branch: `feature/78-gallery-generation-data`, on top of `feature/77-gallery-favorites`.
Read first: `CLAUDE.md` (the parts "Recipes", "The image viewer", "The Gallery"), the milestone design
`docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`, and the plan of #75
(`docs/superpowers/plans/2026-12-22-gallery-sfw-marks.md`) for how the viewer gets the content tags of the open picture.

## What the user gets

The viewer's side panel for a gallery picture shows how it was made: prompt, negative prompt, model, LoRAs with their weights,
sampler, scheduler, steps, seed, CFG, Flux guidance, denoise and size, with **Copy** for both prompts and the seed. A picture
without such data says so. Key **M** hides and shows the viewer's side panels.

## What is there already (do not build twice)

- **The readers are ported** (old app → `src/DiffusionNexus.Studio.Downloads/Recipes/`): `ImageRecipeReader.Read(path)` is the one
  entry point and returns the public record `ImageRecipeData` (prompt, negative prompt, checkpoint, VAE, sampler, scheduler,
  steps, CFG, guidance, seed, LoRAs as `RecipeLoraUse`, `ReadError`, `Format`). It reads PNG (tEXt, iTXt, zTXt, `eXIf`) and JPEG
  (EXIF UserComment), a ComfyUI graph first and the A1111 / Forge text for the gaps. WebP and videos are recognised and not read.
  All readers are `internal`; only the two test projects see them. About 107 ported tests in
  `tests/DiffusionNexus.Studio.Downloads.Tests/Recipes/`, with `RecipeTestFiles` building PNGs and JPEGs in code.
- **The panel is there:** `IGenerationInfoItem`, `GenerationInfo` (`Electron/Services/Viewer/ViewerItems.cs`),
  `Components/Viewer/GenerationPanel.razor`. `ImageViewer.razor` shows it for any item with the interface. Today only
  `Services/Library/LoraPicture.cs` implements it (database values, no LoRAs). It lacks sampler, scheduler, steps, CFG, guidance,
  denoise, LoRA weights and a "no data" state.
- **The lazy pattern is there:** `GallerySession.LoadTagsAsync`, `GalleryPage.PrepareAroundAsync`, the record `Viewed` that
  decides whether the viewer is drawn again, `ViewerSession.Refresh()`.
- **The real size** comes from `DatasetPreviews.ReadDimensions` (header only); `GalleryItem.ReadSize` already calls it and keeps
  only the ratio.
- `IClipboard` (`Electron/Services/Viewer/IClipboard.cs`) and the tests' `FakeClipboard`.

## What the old app does (read-only reference, `E:\Repos\DiffusionNexus`)

`ImageMetadataPanelViewModel` + `ImageMetadataPanelView.axaml`, parser `ImageMetadataParser`: PNG only; labels "Positive
Prompt", "Negative Prompt" (each with a copy button that shows ✓ for 1.5 s), "Checkpoint", "LoRAs" ("• name (0.80)"),
"Sampler", "Scheduler", "Steps", "Seed", "CFG" (1 decimal), "Flux guidance" (1 decimal), "Denoise" (2 decimals, only below
1.0), "Image Name", "Resolution". Empty fields are hidden. "No generation data found in this image". The panel starts open and
key M toggles it; nothing of that is saved. No cache: the file is read each time. No search by generation data.

## Decisions (all decided; do not reopen)

1. **One public door into the readers.** New public static class `GenerationDataReader` in
   `Downloads/Recipes/GenerationDataReader.cs`: `GenerationRead Read(string path)`, with the public record
   `GenerationRead(ImageRecipeData Data, double? Denoise, GenerationReadState State, string? Error)` and the enum
   `GenerationReadState { Read, NoData, NotReadable, KindNotRead }`. The readers themselves stay `internal`. Reason: the Electron
   project must not see the readers' insides, and `InternalsVisibleTo` for a product project would open all of them.
   - `KindNotRead`: a WebP or a video. `NoData`: a PNG or JPEG without anything the readers know. `NotReadable`: the file could
     not be opened or read, or a reader threw; `Error` is the reason. `Read`: at least one value was read.
   - **It never throws** for a file: every exception of a reader becomes `NotReadable`.
2. **Denoise does not go into `ImageRecipeData`:** that record is saved in `recipe.json`, whose layout both apps share. The
   internal reader gets a way to hand the denoise it already reads to `GenerationDataReader` (an internal overload or an `out`
   value); `ImageRecipeReader.Read(path)` keeps its signature and its answers. Shown only when below 1.0, as in the old app.
3. **Two faults of the readers are fixed, each with a test,** because a gallery holds any file, not only Civitai downloads.
   `CLAUDE.md` says "a reader's rule changes only when a ported test demands it": these change no rule, they are faults.
   - `PngChunkReader`: a chunk length that is negative or runs past the file's end stops the reading (what was read so far
     counts) instead of looping. Test with a PNG whose text chunk says a length of 0xFFFFFFF4.
   - `PngChunkReader`: an iTXt chunk with the compression flag set is inflated (zlib, as zTXt). Test with one compressed and one
     plain iTXt.
   Nothing else in the readers changes. A graph JSON with a bare `NaN` stays what it is today (the text fills in, else
   `NotReadable`); write it down as a known limit.
4. **`GenerationInfo` grows, the panel hides what was not read** ("never guess"):
   ```csharp
   public sealed record GenerationLora(string Name, double? Weight);
   public sealed record GenerationInfo(
       string Prompt, string? NegativePrompt, string? Model, IReadOnlyList<GenerationLora> Loras, long? Seed, int? Width, int? Height,
       string? Sampler = null, string? Scheduler = null, int? Steps = null, double? Cfg = null, double? Guidance = null,
       double? Denoise = null, string? Note = null);
   ```
   - `IGenerationInfoItem.Info` becomes `GenerationInfo?`: null = not read yet, the panel is not drawn (as the tags).
   - `Note` is a sentence in place of the fields: "No generation data in this file", "Studio cannot read generation data from
     this kind of file.", "The generation data could not be read: {reason}".
   - Every row is drawn only when it has a value, the prompt too. `LoraPicture` passes its values as today; a test of the LoRA
     Viewer that pins an empty prompt row is changed to the new rule, and the report says so.
   - Labels and order: "Prompt" (Copy), "Negative prompt" (Copy), "Model", "LoRAs" (one per line, "name (0.80)", the name alone
     when no weight was read), "Sampler", "Scheduler", "Steps", "Seed" (Copy), "CFG" (1 decimal), "Flux guidance" (1 decimal),
     "Denoise" (2 decimals), "Size" ("W × H"). Numbers with the invariant culture. The existing label "Model" stays (it also
     stands for a UNET file); the old app says "Checkpoint".
   - A Copy button says "Copied" for 1.5 s (the old app's ✓). Use the `TimeProvider` the component can get injected, so the
     test does not sleep.
5. **Read when the viewer shows the picture, never for the whole gallery.** `GallerySession.LoadGenerationAsync(GalleryItem)`,
   built like `LoadTagsAsync`: returns at once when it is known for the file as it is now; reads in `Task.Run`; one read per
   file however many callers ask at once. `GalleryPage.PrepareAroundAsync` asks for the current picture only, next to the tags.
   - `GalleryItem` implements `IGenerationInfoItem`. Its data is dropped when the file changed on the disk (`Change`), so the
     next look at it reads again.
   - A `NotReadable` answer is shown and **not kept**: the next time the viewer shows the picture, or the page hears of a
     change, it is read again. That must never draw the viewer in a loop: `Viewed` holds the info, and two equal answers are
     equal values (mind that a record compares a list by reference: use one shared empty list).
   - Nothing is stored anywhere: no table, no sidecar, as the old app.
6. **The size is the file's own**, from the header `ReadSize` already reads: `GalleryItem` keeps width and height next to the
   ratio. A video has no size row (its preview picture's size is not the video's). The readers' text is never asked for a size.
7. **The mapping** `GenerationRead` + size → `GenerationInfo` is one static method in
   `Electron/Services/Gallery/GalleryGeneration.cs`. LoRA name = `RecipeLoraUse.Name`, else its file name without extension.
   A negative prompt the workflow zeroes out is shown as no negative prompt.
8. **Key M and a button hide and show the viewer's side panels**, for every module (the viewer is one component). Starts shown,
   nothing saved, as the old app. Button in `viewer-top`: "Hide details" / "Show details", title with "(M)". The caption box
   keeps its own keys (`CaptionBox` already stops them). A viewer without any side panel shows no button.
9. **SFW mode:** no rule of its own. The panel belongs to a picture that is shown; a picture SFW mode hides is not in the viewer.

### Decided after task 1 (they change the decisions above where they differ)

10. **A camera's comment is no prompt.** Any EXIF UserComment is taken as settings text by the readers, so a phone's or a
    camera's comment ("Screenshot") would show as the prompt. Rule, in `GenerationDataReader` only (the readers and the Recipes
    stay as they are): text that came from an EXIF comment and gave a prompt but not one setting (no steps, sampler, scheduler,
    seed, CFG, guidance, model, LoRA) is `NoData`. Test with a JPEG whose comment is "Screenshot", and one with a real
    A1111 text.
11. **A LoRA that is loaded twice shows all its weights:** `GenerationLora(string Name, string? Weights)`, the text ready for
    the panel ("0.80", "0.80, 0.50", null when none was read), from `RecipeLoraUse.AllWeights`. Shown as "name (0.80, 0.50)".
12. **Blank is nothing:** a prompt or negative prompt that is empty or only spaces is no value: no row, and it does not make a
    read count as data.
13. **The sentences of a file that could not be read name no folder:**
    - the file itself could not be opened or read: "The file could not be read: {reason}", with the file's full path in the
      system's message replaced by its name;
    - the readers failed on what is in it: the fixed sentence "The generation data in this file could not be read.", and nothing of
      the reader's own (changed after the build: "'N' is an invalid start of a value. Path: $.1 | LineNumber: 0 …" reads badly on the
      screen). The mapping says it (`GalleryGeneration`); the readers' sentences and the Recipes page stay as they are. The door may get
      a field to tell the two apart.
14. **One info per answer, compared by value once.** `GalleryItem` replaces its `GenerationInfo` only when the new answer
    differs in value (the LoRAs compared one by one); else it keeps the instance. `Viewed` then compares the instance. So
    reading a locked file again and again draws nothing, and a picture with LoRAs is not drawn twice.
15. **More known limits for the design:** a graph with a node that is no object makes the whole answer "could not be read",
    also when the file holds a settings text; a JPEG whose read fails after its first bytes says "No generation data in this
    file" and that answer is kept until the file changes.

### Decided after review round 1 (they change the decisions above where they differ)

16. **Limits in `PngChunkReader`** (a picture under 1 MB took 5 GB of memory): one text at most 8 MB, plain or inflated, else it is left
    out whole; all texts of a file 32 MB; 1,024 text chunks. Of a JPEG only the first 4 MB are read for its EXIF comment, and an `eXIf`
    chunk over 4 MB is not read.
17. **Limits in `GenerationDataReader`** (a text of 1 to 2 MB kept a thread busy for a minute): a settings text over 64,000 characters, a
    graph text over 1,000,000, a graph over 1,000 nodes (2,000 took 2.3 s) is not given to the readers. Nor is a graph whose nodes
    that take pictures, times its nodes and links, are over 2,000,000 (300 nodes with 200 links each took 11 s), or whose LoRAs, times
    the length of the settings text, are over 50,000,000 (more than 25 s). The answer is "The generation data in this file could not be
    read." unless something else in the file gives a value.
18. **The comment is judged alone** (instead of 10): an EXIF comment that by itself gives no setting is taken out of the texts, and
    everything else is read as if it were not there. VAE, denoise and LoRAs are settings too.
19. **A settings text that is a JSON object and gives no setting** through the readers is no prompt: "could not be read".
20. **Files are opened sharing everything** (read, write, delete).
21. **Reads run one after the other;** one that has not started is skipped when its picture is no longer on screen. The size and the tags
    are drawn before the generation data is there.
22. **Numbers** (instead of the formats in 4): CFG, Flux guidance and denoise with up to three decimals and no trailing zeros. `NaN` and
    infinities get no row. "1,5" is no value (it was read as 15).
23. **A LoRA called "None"** or without a name is none.
24. **The hidden side belongs to the `ViewerSession`** (instead of the component), so undocking keeps it.
25. **A copy that fails** is said on the button: "Not copied".
26. **A plain iTXt text with the compression flag set** is taken as it is; one that begins as a zlib stream and is corrupt is skipped.

### Decided after review round 2 (they change the decisions above where they differ)

27. **A time limit is the backstop for every shape** (17 held for the shapes it knew; five others took 4 to 31 s): `Read(path, limit)` reads
    on a background thread of its own and answers `TookTooLong` when the time is over; at most four reads that were given up may be
    alive, else none is started (`NotReadable`, not kept). The Gallery gives 2 seconds and keeps `TookTooLong` until the file changes.
    The thread has the usual priority until it is given up, then the lowest. (Decided was the lowest from the start: with every core
    busy, a thread of the lowest priority needed 2.7 to 14 s for a few milliseconds of work, and each ordinary picture would have been
    said to be unreadable, for good.)
28. **The two quadratic spots are fixed where they are,** with the same answers: the rows of "Lora Loader Stack (rgthree)", and the hash of
    each LoRA.
29. **More cheap limits:** 512 properties of a node (its own and its inputs together), 64 characters of a node id or a link target, 2 MB for a
    compressed text as it stands in the file, 1,000,000 chunks of any kind.
30. **The file's length is asked for once** in both walks through a PNG.
31. **A settings text that is a JSON object is never given to the readers** (instead of 19). From a PNG's `parameters`: "could not be read",
    unless the workflow gives values. From an EXIF comment: only when it has the key `sui_image_params`; any other is left out like
    "Screenshot".
32. **A text flagged as compressed that is a text as it stands** (UTF-8 without control characters but tab and line ends) is taken as it
    is (instead of 26). That is asked before the inflating: a stream that is cut off is inflated without an error.
33. **A `prompt` or `parameters` text that was over a limit** makes the answer "could not be read" when the file gives nothing else.
34. **Size and generation data are read apart,** so neither waits for the other, and the open picture waits for no neighbour.

### Decided after review round 3 (they change the decisions above where they differ)

35. **No thread gets another priority** (instead of the end of 27): a thread of the lowest priority that gets no CPU holds up the garbage
    collector, and with it the whole window (measured: 6.5 to 21 s). Four reads that were given up at most are the bound.
36. **A read that was given up hands in its answer when it ends** (instead of "keeps `TookTooLong` until the file changes" in 27): through a
    callback of `Read(path, limit, late)`, once, never for a read that ended in time. The session takes it if the item still has the same
    file and the window is there, and the panel shows it by itself. While it is awaited the file is not read again.
37. **A reason that comes late stays while the file is tried again, and is told once for the file as it is** (last round: two reasons that
    took turns kept the page reading and drawing). A server that is gone is looked for for some 20 s each time, and the page asks again
    whenever it hears of a change. The newest reason is there for the next look; late data is always told.
38. **A text flagged as compressed** (instead of 32; last round): zeros at the end are trimmed; valid UTF-8, or else Latin-1, without control
    characters other than tab, line feed and carriage return is the text; else what begins like a zlib stream is inflated; all else is
    skipped (gzip, raw deflate). A skipped text replaces none that was read before it, and a skipped `prompt` or `parameters` makes the
    answer "could not be read" when the file gives nothing.
39. **JSON settings are recognised also when they are not quite right:** zeros, a byte order mark (also as the three letters it is in a
    Latin-1 chunk) and white space around them, trailing commas and comments.

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), the tests named, commit, push.

### Task 1: the door and the two faults (`Downloads`)

- Decisions 1 to 3.
- Tests in `tests/DiffusionNexus.Studio.Downloads.Tests/Recipes/`: `GenerationDataReaderTests` (a ComfyUI PNG, an A1111 PNG, a
  JPEG with UserComment, each with the values expected; denoise from the graph and from the text; a PNG without text = `NoData`;
  a WebP and an MP4 by their first bytes = `KindNotRead`; a file held open without sharing = `NotReadable` with a reason; a file
  that is no picture = `NoData` or `KindNotRead`, never an exception; a graph that is no JSON = no exception), and the two
  `PngChunkReader` tests of decision 3. Every ported reader test stays green unchanged.
- Check: `dotnet test tests/DiffusionNexus.Studio.Downloads.Tests --no-build --filter "FullyQualifiedName~Recipes"` green.

### Task 2: the panel and the viewer

- Decisions 4 and 8: `ViewerItems.cs`, `GenerationPanel.razor`, `ImageViewer.razor`, `LoraPicture.cs`, `app.css` (the
  panel's block; a `viewer` state class for the hidden side), the fakes in the tests.
- Tests: `ImageViewerTests` (each row appears with a value and not without; the note in place of the rows; null draws no panel;
  LoRA with and without weight; the number formats; Copy for both prompts and the seed puts the text on the `FakeClipboard` and
  says "Copied", then "Copy" again after 1.5 s of the fake clock; M and the button hide and show the side, also undocked; M
  typed in the caption box does not), `LoraDetailPanelTests` as far as they touch the panel.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~Viewer"` green.

### Task 3: the Gallery

- Decisions 5 to 7: `GalleryItem.cs`, `GallerySession.cs`, `GalleryGeneration.cs` (new), `GalleryPage.razor` (`Viewed`,
  `PrepareAroundAsync`).
- Tests: `GallerySessionTests` (read once for many callers; not read before the viewer asks, proven with 500 listed files and a
  counting seam like `SizeOf`; dropped and read again when the file changed; `NotReadable` is tried again and the same answer
  twice raises nothing new), `GalleryPageTests` (the open picture gets its panel; stepping on shows the next one's; a file that
  cannot be read says so and the page does not draw in a loop: count the viewer's `Changed`), `GalleryGenerationTests` (the
  mapping, every field; the zeroed negative; the LoRA name rule; the three notes).
- Check: all tests of the solution green.

### Task 4: headless check, documents

- The recipe of #74 to #77 (read `…\scratchpad\g77\drive`, else `g76\drive`): the built exe from a copy of the build output,
  `DIFFUSIONNEXUS_STUDIO_DATA` set for that one process to a new scratch folder `…\scratchpad\g78`, generated files only,
  playwright-core. Never `dotnet run`, never an Electron window, never the owner's settings or folders.
- Generated gallery: PNGs with a ComfyUI graph (one with LoRAs and a custom sampler chain), PNGs with A1111 text, a JPEG with
  UserComment, a PNG without text, a WebP, an MP4, a PNG with the broken chunk length of decision 3, and 2,000 plain pictures
  around them. Write the metadata with a small script of your own (the test helper `RecipeTestFiles` shows the bytes).
- Check and report: each kind shows the fields or the sentence expected, compared with what the script wrote; Copy puts the
  prompt on the clipboard (read it back in the page); stepping through 200 pictures with the arrow key held: the panel of the
  picture that ends on screen is that picture's, and how many files were read; the time from a step to the drawn panel; M hides
  and shows; the broken PNG neither hangs the page nor another picture's panel (step on and back).
- Screenshots (SFW mode, generated pictures) into `…\scratchpad\g78\shots`: the panel with every field, the three sentences, the
  viewer with the side hidden.
- Documents: `CLAUDE.md` (the viewer: `GenerationInfo` nullable and its note, M; the Gallery: generation data read on demand;
  Recipes: the public door), and in the milestone design an "As built" section for #78 with the table "old app / Studio" and the
  known limits.

## Known limits to write down (not to solve)

- WebP pictures and videos: their generation data is not read.
- A ComfyUI graph with a bare `NaN` is no valid JSON for the reader: the A1111 text fills in when there is one, else the panel
  says the data could not be read.
- Samplers the tracer does not know (custom sampler nodes) give no prompt from the graph; the LoRA scan still finds the LoRAs.
- The prompt is shown as the readers give it: `<lora:…>` tags are taken out and line breaks collapsed, as in the old app.

## Out of scope

Search or filters by generation data; a cache; "Send to" a recipe or to the Metadata Distiller; the workflow chunk; VAE in the
panel; any change to `recipe.json` or to the Recipes page; the Image Editor.

## Rules for the builder

- Work only in the worktree of this branch. Commit and push after each task (`gh auth switch --user Into-The-Latent` right
  before every push). No pull request, no merge.
- Never run a check on the owner's settings, library, datasets or gallery folders; never read or write
  `%LocalAppData%\DiffusionNexus.Studio` or `%LocalAppData%\DiffusionNexus`. Stop only processes you started, by process id.
- No new package. FluentAssertions stays 7.2.2.
- A script over about 6,000 characters or with a double backslash goes into a file first. Read a file with the Read tool before
  you Edit or Write it. Never Read a file in the same step as the command that makes it.
- When the plan does not fit the code, stop and report instead of improvising.
