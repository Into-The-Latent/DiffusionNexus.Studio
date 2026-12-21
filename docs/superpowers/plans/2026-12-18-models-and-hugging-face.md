# Models from Civitai and Hugging Face (#46) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Checkpoints, diffusion models, VAEs and text encoders download through the same cards, dialog, queue and panel as LoRAs, from Civitai and from a pasted Hugging Face file link, each kind into its own subfolder of the model folder.

**Architecture:** The download system of #43 gets more kinds and one more source; nothing is built a second time. A model is a file in a folder: it has no library entry and no handler work. What kind a file is, where a kind goes, and how a Hugging Face link is read are plain code, tested without Blazor. `CivitaiOffers` learns models (several files per version, a kind per request); a small `HuggingFaceOffers` turns a file link into one request.

**Tech Stack:** as #43 to #45. No new package.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`; issue #46 (`gh issue view 46 -R Into-The-Latent/DiffusionNexus.Studio`, text below); the mockup's screen "5 Models" (`E:\Repos\DiffusionNexus.Studio\.superpowers\brainstorm\downloads-mockup\`, git-ignored, read only).

Issue #46, rules: no second queue, dialog or panel; a model that needs an account or a licence agreement on Hugging Face says so and opens its page; models do not show up in the LoRA Viewer; the subfolders are the ones ComfyUI uses. Not in the issue: a viewer for models, whole Hugging Face repositories, ComfyUI workloads. Done when: a checkpoint from Civitai and a text encoder from a Hugging Face link run in the same queue and end in their two subfolders.

## What is there already (read before Task 1)

- `CLAUDE.md`, sections "Downloads", "Browse Civitai", "Settings: folders and keys". They win over this plan where a name differs.
- `src/DiffusionNexus.Studio.Downloads/DownloadJob.cs`: `DownloadKind { Lora }`, `DownloadAuth { None, Civitai, HuggingFace }`, `DownloadRequest`, `IDownloadKindHandler`. `DownloadFailure.cs`: the failure sentences, with `Site(auth)`.
- `…/Downloads/Civitai/ICivitaiOffers.cs`, `CivitaiOffers.cs`: `ModelOffer` (`IsLora`), `VersionOffer`, `OfferPick`, `OfferState`, `StateOf`, `RequestsAsync` with its root guards (a model that is not a LoRA is refused with `NotALoraText`; the library is read fresh), `Request(...)`, `RequestKey` (`civitai:file:{id}`), `DownloadableFile` (the primary file).
- `…/Downloads/Civitai/Browse/BrowseFilter.cs` (`BrowseTypes { AllLoras, Lora, LoCon, DoRA }` and their Civitai types), `BrowseFilterSettings.cs` (the saved filter's words), `BrowseSearch.cs`, `BrowseVisibility.cs`.
- `src/DiffusionNexus.Studio.Core/Settings/DownloadFolders.cs`: `ForModels(settings)` (the model folder from Settings, #42).
- Shell: `Components/Downloads/DownloadDialog.razor` (three branches: several, "not a LoRA", one LoRA; `Destination(...)`), `DownloadRow.razor`, `Services/Downloads/DownloadPrompt.cs`, `CivitaiLinkSearchSource.cs` (a link in the search box → a row that opens the dialog), `Components/Pages/BrowseCivitai/` (`BrowseCivitaiPage.razor`, `BrowseToolbar.razor`, `CivitaiCard.razor`), `Services/Downloads/BrowseSession.cs`.
- The key check of #42 calls Hugging Face (`whoami-v2`); find it (search for `whoami`) and reuse how it gets its `HttpClient`.
- Port source, read only: `E:\Repos\DiffusionNexus\DiffusionNexus.UI\Models\Pipelines\HuggingFaceUrl.cs` and `DiffusionNexus.Tests\Models\Pipelines\HuggingFaceUrlTests.cs`.

## Global Constraints

- One way in: no second queue, transfer, dialog or panel. Every request is made by an offers class and added through `IDownloads`.
- A model never enters the LoRA library; a LoRA never goes into the model folder. By the settings a model never goes into a LoRA folder; a folder the user picks is taken as it is, and the dialog says when it is inside a LoRA folder. The guard sits where requests are made, so no page can get around it. (Changed in review round 1.)
- A model download never waits for the library and is never refused because the library is not open.
- Only `DiffusionNexus.Studio.Civitai` calls Civitai. Hugging Face is called from one class (`HuggingFaceOffers`) and by the transfer. The Hugging Face key goes only to `huggingface.co`, never to a host it redirects to, and never into a URL, a log, the queue's file, rendered HTML or an exception text.
- Nothing is asked of Civitai or Hugging Face at app start.
- Texts given here are copy. Build 0 warnings, then all tests, after every task. FluentAssertions stays 7.2.2.
- Tests never call a real site. Task 6's check is the one place that does, without any key.

## Decisions

- **Kinds and folders.** Four new kinds: Checkpoint → `checkpoints`, Diffusion model → `diffusion_models`, VAE → `vae`, Text encoder → `text_encoders` (ComfyUI's names, as the Installer SDK's `ExtraModelPathsConfig` uses them). The target is `{model folder}\{subfolder}`. A folder the user picks in the dialog is taken as it is, without a subfolder, as for LoRAs.
- **Studio proposes the kind, the user can change it**, for Civitai and Hugging Face alike (one select in the dialog). When nothing can be told from the type and the name, nothing is proposed and "Download" stays off until a kind is chosen. A guess is never shown as a fact. (Changed in review round 4: a Civitai "Checkpoint" is proposed as a checkpoint only when its base model belongs to a family whose checkpoints are whole: SD 1, SD 2, SDXL, Pony (not Pony V7), Illustrious, NoobAI; for every other base model, or none, nothing is proposed, because for the newer families a "Checkpoint" upload is mostly the diffusion model alone. A GGUF stays a diffusion model, a VAE a VAE.) (Changed in #54: each version is proposed its own kind, from its own file and its own base model, and each file its own, because a page can hold an SDXL and a Flux version; the page's proposal is the newest version's. The dialog's "Kind" starts at the proposal the ticked files share, else at "Choose what it is…", and follows the ticks until the user picks a kind. Review round 1 of #54: a file's own Civitai type decides first; the pick holds until a file of another proposal is ticked, and differing proposals are named.)
- **From Civitai, in this issue:** the types Checkpoint and VAE. Every other type that is not a LoRA stays refused: TextualInversion, Hypernetwork, AestheticGradient, Controlnet, Upscaler and MotionModule with "This is {a/an} {type}. Studio does not download these yet.", any other type with "Studio does not download this type yet." (review round 1, S6: "This is a poses." did not read).
- **Several files of a version** are listed under the version when there is more than one model file; the primary one is ticked. Several can be ticked. (#54: on a Checkpoint page a file whose Civitai type is VAE is not listed; review round 1 of #54: on no page a file whose type is no model of the four kinds, Negative, Config, Training Data, Archive, Enhancement LoRA, CLIPVision or Workflow.)
- **"Installed" for a model** means: the queue holds a finished download of that file, or the library, when it can be read right now, holds the file's SHA-256, or the version's id for the version's own file only and only when none of the version's model files is held by its hash (review rounds 1 to 3). A failed library read is "nothing known", never a refusal. There is no library entry for a model (the issue excludes a viewer). After "Clear finished" the card offers the download again; pressing it then finds the file by its hash and finishes at once without fetching (the queue's existing rule).
- **Hugging Face: one file per link.** A link to a repository or a folder gets a sentence, not a download. Size and hash come from one HEAD request that is not followed to the CDN.
- **Browse Civitai gets "LoRAs | Models"** as the first control of its toolbar, as in the mockup; the type select then lists that side's types.

## Review Focus

1. A Civitai checkpoint asked for from any page (a card, a selection, a pasted link, the LoRA Viewer's panel): it goes to the model folder's subfolder, is never handed to the LoRA library, and its "Done" row says "Saved", not "In your library".
2. The library is still opening or broken: a model downloads anyway; a LoRA is still refused as before.
3. A gated Hugging Face file: the dialog says so before anything is queued and opens the page; and when the transfer itself is refused later (the key was removed), the failed row's sentence is Hugging Face's, not Civitai's about early access.
4. The Hugging Face answer redirects to another host: the key is not sent there, and the size is still read.
5. A file name or link path with `..`, a drive letter or a reserved name: only a safe file name is used, inside the kind's folder.
6. A filter saved before this issue still loads; one saved in Models mode comes back in Models mode.
7. No model folder is set: the dialog explains and offers Settings or a folder; one click on a card opens the dialog instead of failing.

## File Structure

| Path | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Downloads/DownloadJob.cs` (modify) | The new kinds |
| `src/DiffusionNexus.Studio.Downloads/Models/ModelKinds.cs` (new) | Which kinds are models, their names and subfolders, the target folder |
| `…/Models/ModelKindGuess.cs` (new) | The proposed kind from a Civitai type or a file name and path |
| `…/Civitai/ICivitaiOffers.cs`, `CivitaiOffers.cs` (modify) | Models, files of a version, a kind per pick |
| `…/Civitai/Browse/BrowseFilter.cs`, `BrowseFilterSettings.cs` (modify) | The model types |
| `…/HuggingFace/HuggingFaceLink.cs` (port + new) | A file link read into repository, revision, path |
| `…/HuggingFace/IHuggingFaceOffers.cs`, `HuggingFaceOffers.cs` (new) | What a link offers, and its request |
| `…/DownloadFailure.cs` (modify) | Hugging Face's sentence for a refusal |
| `src/DiffusionNexus.Studio.Electron/Components/Downloads/DownloadDialog.razor`, `DownloadRow.razor` (modify) | Files, kind, the model folder; the kind in a row |
| `…/Services/Downloads/HuggingFaceLinkSearchSource.cs` (new), `DownloadPrompt.cs` (modify) | The search box's row for a Hugging Face link |
| `…/Components/Pages/BrowseCivitai/*`, `Services/Downloads/BrowseSession.cs` (modify) | "LoRAs \| Models" |

---

### Task 1: Kinds, their folders and the proposal

**Files:** `DownloadJob.cs`; create `Models/ModelKinds.cs`, `Models/ModelKindGuess.cs`; `DownloadsServiceCollectionExtensions.cs` only if the queue needs a handler per kind (read `DownloadQueue` for what it does with a kind that has no handler; if such a job simply ends done, register none; if not, add one `ModelFileHandler(DownloadKind kind)` whose `ArrivedAsync` returns null, registered per model kind); `Components/Downloads/DownloadRow.razor`; tests in `tests/DiffusionNexus.Studio.Downloads.Tests/Models/` and the row's test file.

**Interfaces — Produces:**

```csharp
public enum DownloadKind { Lora, Checkpoint, DiffusionModel, Vae, TextEncoder }   // appended: the saved list keeps reading

public static class ModelKinds
{
    public static IReadOnlyList<DownloadKind> All { get; }                 // Checkpoint, DiffusionModel, Vae, TextEncoder
    public static bool IsModel(DownloadKind kind);
    public static string Name(DownloadKind kind);                          // "Checkpoint", "Diffusion model", "VAE", "Text encoder"; "LoRA"
    public static string Plural(DownloadKind kind);                        // "Checkpoints", "Diffusion models", "VAEs", "Text encoders"
    public static string Subfolder(DownloadKind kind);                     // checkpoints, diffusion_models, vae, text_encoders; throws for Lora
    public static string? TargetDirectory(StudioSettings settings, DownloadKind kind, string? pickedFolder);
        // pickedFolder when given (as it is); else {DownloadFolders.ForModels}\{Subfolder}; null when no model folder is set
}

public static class ModelKindGuess
{
    public static DownloadKind? FromCivitai(CivitaiModelType type, string? fileType, string? fileName, long? sizeBytes, string? baseModel);
        // fileType: the file's own Civitai type (review round 1 of #54); sizeBytes: the file's (review round 3: no VAE above LargestVae);
        // baseModel: of the version the file belongs to (review round 4, #54)
    public static DownloadKind? FromFile(string? pathInRepository, string fileName, long? sizeBytes);
}
```

(The rules below are this task's first version; review rounds 1 to 4, #54 and its review round 1 changed them: a file name
no longer has the `checkpoint` rule, its `clip` is only CLIP-L/G/H, and a VAE by its name alone ends at 1.5 GB. `ModelKindGuess`'s comments and
`ModelKindGuessTests` are the reference.)

Rules of the proposal (case ignored; `/` and `\` both separate):
- `FromCivitai`: `VAE` → Vae. `Checkpoint` → DiffusionModel when the file name ends in `.gguf`, else Checkpoint (since review round 4 only for a whole-checkpoint family, see Decisions; else null). Any other type → null.
- `FromFile`, the first that matches, looked for in the folder names of the path first, then in the file name: `text_encoder`, `text_encoders`, `clip`, `t5`, `umt5` → TextEncoder; `vae` → Vae; `diffusion_model`, `diffusion_models`, `unet`, `transformer` → DiffusionModel; `checkpoint`, `checkpoints` → Checkpoint. A name that ends in `.gguf` and matched nothing → DiffusionModel. Else null. A word counts only as a whole part between separators, `-`, `_`, `.` and digits (so `clipboard` is not `clip`, but `clip_l` and `t5xxl` are).

`DownloadRow`: for a kind that is a model the row's meta line carries `ModelKinds.Name(kind)` after the detail (mockup: "v2 fp8 · ZImageTurbo · Checkpoint · from Browse"). The done text for a model is "Saved" + " · checked" + when; " · not in a LoRA folder" stays for LoRAs only (it is so already; keep it under test).

- [ ] Failing tests: `ModelKindsTests` — `Subfolders_AreComfyUIs` (the four words); `TargetDirectory_IsTheModelFolderPlusTheSubfolder`; `TargetDirectory_APickedFolder_IsTakenAsItIs`; `TargetDirectory_NoModelFolder_IsNull`; `Subfolder_OfALora_Throws`. `ModelKindGuessTests` — theories for every rule above, among them `("split_files/text_encoders/qwen_3_4b.safetensors") → TextEncoder`, `("vae/ae.safetensors") → Vae`, `("flux-2-klein-9b-Q4_K_M.gguf") → DiffusionModel`, `("clipboard_helper.safetensors") → null`, `("model.safetensors") → null`, Civitai `Checkpoint` + `x.gguf` → DiffusionModel, `TextualInversion` → null. Queue: `AModelJob_EndsDone_WithoutALibraryCall` (with the real handler set). Row: `AModelRow_NamesItsKind`; `ADoneModel_ReadsSaved`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: download kinds for models, their folders and a proposal (#46)`

### Task 2: Civitai offers for models

**Files:** `ICivitaiOffers.cs`, `CivitaiOffers.cs`; tests beside the existing offers tests; `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeDownloads.cs` (`FakeCivitaiOffers` follows).

**Interfaces — Produces (changes):**

```csharp
/// One downloadable file of a version (models may have several: fp8, fp16, GGUF).
/// Label: what tells the files apart, from Civitai's file details ("fp16 · pruned · SafeTensor"; parts that are missing are left out; may be empty).
public sealed record FileOffer(int FileId, string Name, long? SizeBytes, string Label, OfferState State, bool IsPrimary);

public sealed record VersionOffer(…)          // unchanged positional members
{
    /// The version's files to choose from; for a LoRA only its primary file. Empty for NoFile.
    public IReadOnlyList<FileOffer> Files { get; init; } = [];
}

public sealed record ModelOffer(…)
{
    /// What the page is to Studio: a LoRA, a model it downloads (Checkpoint, VAE), or neither.
    public bool IsModel { get; init; }
    /// The kind proposed for the model's files; null for a LoRA or when none can be told.
    public DownloadKind? ProposedKind { get; init; }
}

public sealed record OfferPick(ModelOffer Offer, IReadOnlyCollection<int> VersionIds)
{
    /// The files chosen, of the picked versions; null = each version's primary file.
    public IReadOnlyCollection<int>? FileIds { get; init; }
    /// The kind the user chose for a model's files; null = the proposed one. Ignored for a LoRA.
    public DownloadKind? Kind { get; init; }
}

// CivitaiOffers
public static string NotDownloadedYetText(string type);   // replaces NotALoraText; "This is a textual inversion. Studio does not download these yet."
```

`OfferProblem.NotALora` stays as the name of the problem (renaming it buys nothing); its sentence is the new one.

Rules:
- A model's files: every file of the version with a download address whose name ends in `.safetensors`, `.sft`, `.gguf`, `.ckpt`, `.pt`, `.pth` or `.bin`, the primary first, then in Civitai's order. The version's own `State`, `SizeBytes` and `FileName` stay those of the primary file, so cards and the one-click button work as for LoRAs.
- **Installed, for a model's file:** the queue's list holds a finished job with the file's key (`RequestKey`). (Changed in review rounds 1 to 3: also the library when it can be read right now, see Decisions.) `FindAsync`, `OfferFor`, `RefreshAsync` and `RequestsAsync` never return or throw `LibraryNotReady` for a model.
- `RequestsAsync`: the root guard now refuses only a page that is neither a LoRA nor a model. For a model's pick: the kind is `pick.Kind ?? offer.ProposedKind` (changed in #54: `pick.Kind`, else each asked file's own `FileOffer.ProposedKind`, so a version or a file is never sent as another version's kind); none → `OfferRefusedException(OfferProblem.NotALora, "Choose what kind of model this is.")` (the dialog never lets it come to that). The target is `ModelKinds.TargetDirectory(settings, kind, folder)`; null → `InvalidOperationException("No model folder is set.")`. `sort` is ignored for models. The request: `Kind` = the kind, `Payload` = null, `CollisionSuffix` = the version id, `Detail` = "{version} · {base model}" plus " · {label}" when the file has a label; everything else as for a LoRA. A file already finished in the queue is treated as an installed version is for LoRAs (left out of several, refused for the only one, with `AlreadyInstalledText`).
- A LoRA's pick: exactly as today, whatever `FileIds` and `Kind` say; its target never comes from the model folder.

- [ ] Failing tests: `ACheckpoint_IsAModel_WithItsFiles_PrimaryFirst`; `FileLabels_ComeFromTheFileDetails`; `AVae_ProposesVae_AGgufCheckpoint_ProposesDiffusionModel`; `ATextualInversion_IsRefused_WithTheNewSentence`; `ModelRequests_GoToTheKindsSubfolder`; `ModelRequests_WithAChosenKind_GoThere`; `ModelRequests_WithChosenFiles_AskForThoseFiles`; `ModelRequests_CarryNoPayload_AndTheirKind`; `ModelRequests_WithAPickedFolder_GoExactlyThere`; `ModelRequests_WithoutAModelFolder_Throw`; `AModel_IsOfferedAndRequested_WhileTheLibraryIsNotReady` (Review Focus 2); `ALora_IsStillRefused_WhileTheLibraryIsNotReady`; `AFinishedModelJob_MakesItsFileInstalled`; `ALoraPick_IgnoresFileIdsAndKind_AndNeverGoesToTheModelFolder` (Review Focus 1); the existing tests pass with `NotALoraText` renamed.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: Civitai offers for checkpoints and VAEs, with the files of a version (#46)`

### Task 3: The dialog for a model

**Files:** `Components/Downloads/DownloadDialog.razor`, `ModelHead.razor` if it needs the type word; `app.css`; the dialog's tests.

What the user sees (mockup "5 Models", the dialog):
- The branch "not a LoRA" now applies only to an offer that is neither a LoRA nor a model.
- **One model:** the head as for a LoRA, with the type in its line. "Versions" as today. Under a **ticked** version with more than one file: its files as indented rows (`label.dl-file`): tick, name, label, size, and the chip "Installed" or "Downloading" for a file in that state (not tickable). The primary file is ticked when its version is ticked; at least one file of a ticked version stays ticked (unticking the last one unticks the version).
- **"Kind"** (`h4`), a select with "Checkpoint", "Diffusion model", "VAE", "Text encoder", set to the proposal. Without a proposal its first entry is "Choose what it is…" and "Download" is off, with the line "Studio could not tell what kind of model this is."
- **"Goes to":** the path `{model folder}\` with the subfolder in the accent colour; under it "Your folder for models. {Plural} have their own subfolder." and the one text button "Change folder…" (no sorting buttons). After a folder was picked: the path as picked and "The folder you chose." No model folder set: "No model folder is set." with "Open Settings" and "Choose a folder…", as for LoRAs. The note "This folder is not one of your LoRA folders…" is never shown for a model.
- The foot ("{n} files · {size} · {free} free on {drive}") counts the ticked **files**. The button: "Download" or "Download {n}".
- **Several models** (a selection in Browse's Models mode): the heading "{n} models"; rows as for LoRAs (each with its newest version's primary file); "Goes to": `{model folder}\` + "kind" in the accent colour and "Your folder for models. Each kind has its own subfolder."; no kind select (each takes its proposal; a row without a proposal cannot be ticked and says "Open it alone to choose its kind").
- Download → `Offers.RequestsAsync([new OfferPick(offer, versions) { FileIds = files, Kind = kind }], _folder, sort: false, Ask.AskedBy)`.

- [ ] Failing tests: `AModel_ShowsVersionsKindAndTheModelFolder`; `AVersionWithSeveralFiles_ListsThem_PrimaryTicked`; `UntickingTheLastFile_UnticksTheVersion`; `ChangingTheKind_ChangesTheSubfolder`; `NoProposal_DownloadIsOff_UntilAKindIsChosen`; `NoModelFolder_Explains` (Review Focus 7); `APickedFolder_IsShownAsItIs`; `AModel_NeverShowsTheLoraFolderNote`; `Download_AsksForTheTickedFiles_WithTheKind`; `SeveralModels_ListThem_WithoutAKindSelect`; `ARowWithoutAProposal_CannotBeTicked`; `AnUnsupportedType_SaysSo`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: the download dialog for models: files, kind and the model folder (#46)`

### Task 4: Browse Civitai, "LoRAs | Models"

**Files:** `Browse/BrowseFilter.cs`, `BrowseFilterSettings.cs`; `BrowseToolbar.razor`, `BrowseCivitaiPage.razor`, `CivitaiCard.razor`, `BrowseSession.cs`; tests.

- `BrowseTypes` gets `AllModels, Checkpoint, Vae` (Civitai types Checkpoint + VAE; Checkpoint; VAE). The saved filter's words follow the enum's names; the words of #44 keep loading (Review Focus 6).
- Toolbar: first a segmented control "LoRAs" | "Models" (the mockup's `span.seg`). Switching sets the type to that side's "all" entry, clears the selection and starts a new search; the other filters stay. The type select lists that side's entries: LoRAs as today; Models: "All model types", "Checkpoint", "VAE".
- Cards: unchanged in look. The left button for a model: `Free` → "Download {version} · {size}" → the newest version's primary file with the proposed kind, into the model folder (`RequestsAsync` with a pick whose `FileIds` and `Kind` are null); without a model folder, without a proposal, or with no request coming back → the dialog. The toast: "{name} {version} is downloading to {last two folders}", as for LoRAs. `Installed` → "Installed" (off). The other states as for LoRAs. The arrow opens the dialog.
- The selection bar's "Download {n}" opens the dialog of several.
- What is installed for a model comes from the queue, so the page's existing reaction to `IDownloads.Changed` turns a card when its download ends; nothing new is read from the library for models.
- The notes line and the counts are unchanged; "{n} results" counts what is shown, on either side.

- [ ] Failing tests: `BrowseFilter` — `ModelTypes_AskForCheckpointAndVae`; `ASavedFilterOfBefore_StillLoads`; `AFilterSavedInModelsMode_ComesBackInModelsMode`. Page — `TheSwitch_ToModels_SearchesModelTypes_AndClearsTheSelection`; `TheTypeSelect_ListsThatSidesTypes`; `OneClickOnAModel_AddsThePrimaryFile_ToTheKindsFolder_AndToasts`; `OneClickOnAModel_WithoutAModelFolder_OpensTheDialog`; `AFinishedModelDownload_TurnsItsCardToInstalled`; `SelectingModels_ThenDownloadN_OpensTheDialogForSeveral`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: Browse Civitai lists models too (#46)`

### Task 5: A Hugging Face file link

**Files:** create `HuggingFace/HuggingFaceLink.cs` (the port of `HuggingFaceUrl` with its tests, namespaces changed, plus `Parse`), `IHuggingFaceOffers.cs`, `HuggingFaceOffers.cs`; `DownloadFailure.cs`; `DownloadsServiceCollectionExtensions.cs`; shell: `HuggingFaceLinkSearchSource.cs`, `DownloadPrompt.cs` (a link of either site goes through `Ask(string link)`), `DownloadDialog.razor` (a branch for a Hugging Face file); tests.

**Interfaces — Produces:**

```csharp
/// A link to one file: huggingface.co/{owner}/{repository}/(blob|resolve|raw)/{revision}/{path…}, with or without a query.
public sealed record HuggingFaceFile(string Repository, string Revision, string Path, string FileName)
{
    public string ResolveUrl { get; }      // https://huggingface.co/{Repository}/resolve/{Revision}/{Path}  (no query)
    public string PageUrl { get; }         // https://huggingface.co/{Repository}
}
public enum HuggingFaceLinkKind { None, File, Repository }
public static class HuggingFaceLink
{
    public static HuggingFaceLinkKind KindOf(string? text);       // Repository: a link to huggingface.co that names no file
    public static HuggingFaceFile? Parse(string? text);           // null unless KindOf is File
    // + the ported GetFileName, NormalizeResolveUrl
}

public enum HuggingFaceProblem { None, NotAFile, NotFound, NeedsAgreement, Failed }
public sealed record HuggingFaceOffer(HuggingFaceFile File, long? SizeBytes, string? Sha256, DownloadKind? ProposedKind);
public sealed record HuggingFaceAnswer(HuggingFaceOffer? Offer, HuggingFaceProblem Problem, string? Text, string? PageUrl = null);

public interface IHuggingFaceOffers
{
    bool IsLink(string text);                                                     // any link to huggingface.co
    Task<HuggingFaceAnswer> FindAsync(string link, CancellationToken ct = default);
    /// The request for the file as the kind chosen. Throws InvalidOperationException("No model folder is set.") without one and no folder picked.
    Task<DownloadRequest> RequestAsync(HuggingFaceOffer offer, DownloadKind kind, string? folder, string askedBy, CancellationToken ct = default);
}
```

Rules:
- `Parse`: host `huggingface.co` (with or without `www.`), scheme http or https or none; `Path` is URL-decoded and may hold folders; a segment `..` or an empty file name → not a file. `FileName` is the last segment, made safe with `DownloadNames.Safe`.
- `FindAsync`: one `HEAD` on `ResolveUrl`, with the Hugging Face key as bearer when one is set, on a client that does **not** follow redirects (Review Focus 4). 200, or 301/302/307/308: the size from the header `X-Linked-Size`, else `Content-Length`; the hash from `X-Linked-ETag` (else `ETag`) when, without quotes, it is 64 hex characters, else none. 401 or 403 → `NeedsAgreement`: "This model needs a Hugging Face account that has accepted its terms. Open its page, accept them, and add your Hugging Face key in Settings." with `PageUrl`. 404 → `NotFound`: "Hugging Face has no file under this link." A repository link → `NotAFile`: "This link points to a whole repository. Paste the link of one file." Anything else, or no connection → `Failed`: "Hugging Face could not be reached." `ProposedKind` = `ModelKindGuess.FromFile(Path, FileName)`.
- `RequestAsync`: `Key` = `hf:{Repository}@{Revision}:{Path}`; `Title` = the file name; `Detail` = "{Repository} · Hugging Face"; `Kind` = the kind (a model kind; `Lora` throws `ArgumentException`); `Url` = `ResolveUrl` + `?download=true`; `Auth` = `HuggingFace`; `FileName`; `TargetDirectory` from `ModelKinds.TargetDirectory`; `SizeBytes`; `Sha256`; `AskedBy`; no picture, no payload, not NSFW.
- `DownloadFailure.Text(Refused, HuggingFace)`: "Hugging Face refused this download. The model may need you to accept its terms on its page." (Civitai's sentence is unchanged.)
- **Search box:** `HuggingFaceLinkSearchSource` beside the Civitai one, in the same group. A file link: one row "Download {file name} from Hugging Face" → `DownloadPrompt.Ask(link)`. A repository link: one row with the `NotAFile` sentence that does nothing. No request to Hugging Face while typing: the HEAD goes out when the dialog opens.
- **Dialog, a Hugging Face file:** while asking: `LibraryWaiting` "Asking Hugging Face". A problem: its sentence; for `NeedsAgreement` also the button "Open on Hugging Face" (opens `PageUrl` the way "Open on Civitai" opens a page). An offer: the head shows the file name, "{Repository} · Hugging Face" and the size ("Size not named" without one); then "Kind" and "Goes to" exactly as in Task 3; "Download" → `RequestAsync` → `IDownloads.AddAsync` → the dialog closes and reports one added, like the others.

- [ ] Failing tests: the ported `HuggingFaceUrlTests`; `Parse` — theories for blob / resolve / raw links, a query, folders in the path, `www.`, no scheme, a repository link, a link of another site, `..` in the path, a reserved file name (Review Focus 5). `HuggingFaceOffers` (a fake `HttpMessageHandler`) — `AFile_GivesSizeAndHash_FromTheLinkedHeaders`; `ARedirect_IsNotFollowed_AndTheKeyGoesOnlyToHuggingFace`; `NoKey_SendsNoAuthorization`; `AnETagThatIsNoHash_GivesNone`; `Forbidden_IsNeedsAgreement_WithThePage`; `NotFound_SaysSo`; `ABrokenConnection_IsFailed`; `ARepositoryLink_IsNotAFile_AndAsksNothing`; `TheRequest_GoesToTheKindsSubfolder_WithItsKey`; `TheRequest_NeverCarriesTheKey` (not in the URL, the key or the detail). `DownloadFailure` — `ARefusalByHuggingFace_HasItsOwnSentence`. Shell — `AHuggingFaceFileLink_OffersItsRow`; `ARepositoryLink_SaysPasteAFile`; `Typing_AsksHuggingFaceNothing`; dialog: `AHuggingFaceFile_ShowsNameSizeKindAndFolder`; `AGatedFile_SaysSo_AndOpensThePage`; `Download_AddsOneRequest_OfTheChosenKind`.
- [ ] Implement; build 0 warnings; all tests pass.
- [ ] Commit: `feat: a Hugging Face file link downloads through the same dialog and queue (#46)`

### Task 6: Docs and the check in the running app

- `CLAUDE.md`, "Downloads": the kinds and their folders (`ModelKinds`), that a model has no library entry and "installed" means a finished job in the queue, the proposal rule and that it is never shown as a fact, Hugging Face (one class asks, HEAD without following, the key's host); "Browse Civitai": the switch. The design's "As built": "#46 Models and Hugging Face".
- Headless (the recipe of #43 in `CLAUDE.md` and the design's "As built"; a scratch data folder with one scratch LoRA folder and one scratch **model folder** set through the Settings page; no key; safe-for-work only):
  1. Browse Civitai → "Models": cards of checkpoints and VAEs; the type select lists the model types. Screenshots at 1,440 px and at 1,000 px with the sidebar and the panel open.
  2. A small VAE from Civitai (a few hundred MB at most; try several if Civitai refuses anonymous downloads): one click, the toast, the row in the panel with its kind; done → "Saved", the file lies in `…\vae\`, the card says "Installed", the LoRA Viewer does not show it.
  3. The dialog of a checkpoint with several files: the files with their sizes, "Kind", "Goes to" (do not download a multi-GB file; close the dialog).
  4. A public Hugging Face link to a small text encoder or another small model file (search for one under 300 MB; any safe-for-work repository) pasted into the box: the row, the dialog with name, size, proposed kind and folder; change the kind to "Text encoder" if it was not proposed; download; it runs in the same panel and ends in `…\text_encoders\`.
  5. A link to a gated repository's file (for example a FLUX.1-dev file) without a key: the dialog's sentence and "Open on Hugging Face" (do not click it).
  6. A repository link: the row's sentence.
  Say for each step what was seen and what was not. If Civitai refuses every anonymous model download, the download of step 2 is reported as not seen; do not use a key. Stop the app by its process id; delete what was downloaded.
- [ ] Commit: `docs: models and Hugging Face (#46)`, and any `fix:` the check needed.

## Out of scope

A viewer or library for models; whole Hugging Face repositories or folders; Civitai types beyond Checkpoint and VAE (embeddings, ControlNets, upscalers); the waitlist (#47); ComfyUI workloads; moving files that are already on disk into the new subfolders.
