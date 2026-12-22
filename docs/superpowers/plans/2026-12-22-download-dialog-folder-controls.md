# Download dialog: the folder is a dropdown and the subfolders are two ticks (#71) — Implementation Plan

> **For agentic workers:** work task by task, in order. Steps use checkbox (`- [ ]`) syntax for tracking. When the plan
> does not fit what you find, stop and report; do not improvise.

**Goal:** In the download dialog's block "Goes to", the folder is chosen with a dropdown and the subfolders with two
ticks ("Base model folder", "Category folder"); the block holds no text button any more.

**Issue:** #71. One issue, one pull request, branch `feature/71-download-dialog-folder-controls` (exists, pushed, holds
the design and this plan).

**Spec:** `docs/superpowers/specs/2026-12-22-download-dialog-folder-controls-design.md` (approved by the owner on
2026-12-22). Read it first; this plan argues from it.

**Architecture:** The download code takes "where to" as one value, `TargetChoice`, in place of `string? folder, bool
sort`. Every caller outside the dialog passes the value that means what it passes today. The dialog keeps its own
markup (it does not use `BrowseTarget`, which saves Settings) and builds a `TargetChoice` from its dropdown and ticks.

**Tech stack:** .NET 10, Blazor Server in Electron.NET, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2, plain CSS in
`wwwroot/app.css`.

## Global constraints

- Build with 0 warnings; all tests green; licence gate green (`pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`).
  FluentAssertions 7.2.2, never 8.x. No new package, no new JavaScript, no new setting, no new file in `wwwroot`.
- Tests first for every rule: see the test fail, then make it pass. Every bunit wait gets the 10 s patience
  (`Patience` in `DownloadDialogTests`).
- `app.css` has no compiler: after editing it, check that the braces balance.
- The dialog writes nothing to Settings.
- Match the code around each change (comments in the repo's plain style, the issue number in a comment where a rule
  comes from this issue). Never the owner's data: a run of the app gets `DIFFUSIONNEXUS_STUDIO_DATA`.
- Commit and push after each task. Never commit on `main`.

## Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | New type `TargetChoice` (`src/DiffusionNexus.Studio.Downloads/TargetChoice.cs`, namespace `DiffusionNexus.Studio.Downloads`), a `sealed record` with a private constructor and three ways to make one: `TargetChoice.AsSet`, `TargetChoice.Exactly(string folder)`, `TargetChoice.Below(string? folder, bool byBaseModel, bool byCategory)`. | One value says the whole choice; a record compares by value, so tests can assert it. `LoraSort` is taken (the LoRA Viewer's sort order). |
| D2 | What each means: see the table under Task 1. `Below` with a null folder means "the folder Settings name". For a model `Below` ignores the two ticks and adds the kind's subfolder. | The dialog needs "this root, these ticks" for a LoRA and "this model folder, with the kind's subfolder" for a model. |
| D3 | No way to say "this folder, ticks as Settings have them": no caller needs it once the dialog passes its own ticks. | YAGNI. |
| D4 | `ICivitaiOffers.RequestsAsync` (both), `ICivitaiOffers.TargetDirectoryAsync`, `IHuggingFaceOffers.RequestAsync` and `ModelKinds.TargetDirectory` take a `TargetChoice target` in the place of `string? folder, bool sort` (or `string? folder` / `string? pickedFolder`). No overload with the old parameters stays. | One way in; an old overload would let a caller keep the on/off switch. |
| D5 | Callers outside the dialog: `(null, true)` → `TargetChoice.AsSet`; a model call with `(null, false)` → `TargetChoice.AsSet`; `(folder, false)` → `TargetChoice.Exactly(folder)`. None changes what it does. | The design: only the dialog changes. |
| D6 | The dialog: `_sort` becomes `_byBaseModel` and `_byCategory`. They start as the loaded Settings have them; with `Ask.Folder` set both start false. `_folder` keeps its meaning (null: Settings decide). `_choosing` and the list `.dl-folders` go. | Design, "LoRAs". |
| D7 | The dropdown is a native `<select class="dest-folder">`. Its entries: the enabled folders of the side with a non-blank path, in Settings' order, each once (`FolderPaths.Same`, the first spelling wins); then `_folder` when it is set and is none of them; last "Another folder…". An entry's value is its place as invariant text ("0", "1", …); "Another folder…" has the value `other`. Its `title` is the whole path of the shown folder; its `aria-label` is "Goes to". | A list may hold one folder twice; a path as a value would not tell them apart from a typed one. |
| D8 | The select follows `BrowseTarget`'s rule (#63 review round 1): `@key` is made of a generation number and every entry it shows (not of the selected value); the options are keyed by their value. **Every return from the folder picker raises the generation**, whatever was picked or not. | A browser applies a select's value only when it changes in the markup. After "Another folder…" the browser shows that entry; a closed picker, or a pick equal to the folder shown before, changes nothing in the markup and would leave it there. |
| D9 | A folder from the picker that is one of the listed folders (`FolderPaths.Same`) becomes that entry: `_folder` takes the listed spelling. For a model it then counts as a model folder (kind's subfolder below it), not "as it is". | Design: "A picked folder that is one of the listed folders selects that entry". |
| D10 | The dialog's choice for a LoRA is `TargetChoice.Below(_folder, _byBaseModel, _byCategory)`, always. For a model: `_folder` null → `AsSet`; a listed model folder → `Below(_folder, false, false)`; any other → `Exactly(_folder)`. | D2. With `_folder` null the request still reads the folder from Settings when it runs, as today. |
| D11 | Markup of the block, top to bottom: the select; for LoRAs a row `div.dest-ticks` with two `label.dest-tick` (`input.dest-by-base`, `input.dest-by-category`; texts "Base model folder", "Category folder"; titles "A subfolder named after the LoRA's base model", "A subfolder named after the LoRA's category"); `div.path` as today; `div.why` only for the two lines that stay; the yellow warnings as today. | Design. |
| D12 | Lines that stay in `div.why`: "Beside the version you have." (while `IsBeside`: `Ask.Folder` still the folder and both ticks off), and for several models "Each kind has its own subfolder." (unless the folder is taken as it is). Every other sentence of the block goes. Without one of the two there is no `div.why`. | Design. |
| D13 | No folder set: `div.why` with "No LoRA folder is set." / "No model folder is set.", then `div.dest-actions` with two `<button type="button">`: "Open Settings", "Choose a folder…". No select, no ticks. | Design, "No folder set". |
| D14 | Look: the select uses the dialog's own select style (`.dlg-body select`, as "Kind" right above it), `display: block; width: 100%`, a long path cut with an ellipsis. The ticks' row is laid out like `.bc-target-tick` (inline, 6 px gap, no wrap inside a label, 14 px between the two). The two buttons take the dialog's plain button look (add `.dest-actions button` to the rule list that starts `.dlg-foot button,` and to its `:hover` list). **This corrects the design's "Look" paragraph**, which said "like Browse Civitai's row": two dropdown looks in one dialog would be worse. Correct that paragraph in the design in Task 4. | The "Kind" select sits directly above. |
| D15 | Several LoRAs: the path's words "base model" and "category" follow the dialog's two ticks (`SeveralSubfolder` reads `_byBaseModel` / `_byCategory`, not Settings). | The ticks are the dialog's now. |

## Review focus

What the design implies and a user will meet; each has its test in the task named.

1. A LoRA folder listed twice, or once with and once without a trailing backslash: one entry (Task 2).
2. The folder picker closed without a choice, and a pick equal to the folder shown: the dropdown shows the folder again (Task 2: the select's key changes; Task 4: seen in a real browser).
3. A picked folder that is a listed model folder: the file goes to the kind's subfolder below it, not into the folder itself (Task 3).
4. Both ticks off: the path is the folder, no accent part; for several LoRAs no word follows the folder (Task 2).
5. Several models of different kinds to a listed model folder that is not the default: each goes to its own kind's subfolder below that folder (Task 1, offers).

---

### Task 1: `TargetChoice` through the download code

Nothing on screen changes in this task; the dialog still shows its text buttons.

**Files:**
- Create: `src/DiffusionNexus.Studio.Downloads/TargetChoice.cs`
- Create: `tests/DiffusionNexus.Studio.Downloads.Tests/TargetChoiceTests.cs`
- Modify: `src/DiffusionNexus.Studio.Downloads/Civitai/ICivitaiOffers.cs` (the three signatures and their doc comments), `Civitai/CivitaiOffers.cs` (`RequestsAsync` ×2, `TargetDirectoryAsync`, `Target`), `Models/ModelKinds.cs` (`TargetDirectory`), `HuggingFace/IHuggingFaceOffers.cs`, `HuggingFace/HuggingFaceOffers.cs` (`RequestAsync`), `Waitlist/CivitaiWaitlist.cs` (two calls)
- Modify: `src/DiffusionNexus.Studio.Electron/Components/Pages/BrowseCivitai/BrowseCivitaiPage.razor` (two calls), `Pages/LoraViewer/LoraCivitaiVersions.razor` (one), `Pages/Recipes/RecipePage.razor` (one), `Pages/Recipes/RecipesPage.razor` (one), `Components/Downloads/DownloadDialog.razor` (its calls only, see below)
- Modify tests: `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeDownloads.cs` (`FakeCivitaiOffers`, `FakeHuggingFaceOffers`), every test file that calls the changed methods or reads `RequestCalls` (`grep -rnE "RequestsAsync\(|TargetDirectoryAsync\(|\.RequestAsync\(|\.Folder|\.Sort\b" tests`)

**Produces:**

```csharp
namespace DiffusionNexus.Studio.Downloads;

public enum TargetRule { AsSet, Exactly, Below }

public sealed record TargetChoice
{
    public static TargetChoice AsSet { get; }
    public static TargetChoice Exactly(string folder);                                   // blank or null folder: ArgumentException
    public static TargetChoice Below(string? folder, bool byBaseModel, bool byCategory); // blank folder counts as null
    public TargetRule Rule { get; }
    public string? Folder { get; }        // null for AsSet, and for Below "the folder Settings name"
    public bool ByBaseModel { get; }      // false unless Below
    public bool ByCategory { get; }
}

// ICivitaiOffers
Task<OfferRequests> RequestsAsync(ModelOffer offer, IReadOnlyCollection<int> versionIds, TargetChoice target, string askedBy, CancellationToken ct = default);
Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, TargetChoice target, string askedBy, CancellationToken ct = default);
Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, TargetChoice target, CancellationToken ct = default);
// IHuggingFaceOffers
Task<DownloadRequest> RequestAsync(HuggingFaceOffer offer, DownloadKind kind, TargetChoice target, string askedBy, CancellationToken ct = default);
// ModelKinds
public static string? TargetDirectory(StudioSettings settings, DownloadKind kind, TargetChoice target);
```

What a choice means (root = the folder, sub = what is added below it):

| Choice | A LoRA | A model of a kind |
|---|---|---|
| `AsSet` | `DownloadFolders.ForLoras` + `LoraFolderRule` with Settings' two ticks | `DownloadFolders.ForModels` + `ModelKinds.Subfolder(kind)` |
| `Exactly(f)` | `f` | `f` |
| `Below(f, b, c)` | `f ?? ForLoras` + `LoraFolderRule` with `b`, `c` | `f ?? ForModels` + `ModelKinds.Subfolder(kind)` (ticks ignored) |

No folder where one is needed keeps today's behaviour: `RequestsAsync` throws "No LoRA folder is set." / "No model
folder is set.", `TargetDirectoryAsync` and `ModelKinds.TargetDirectory` answer null.

- [ ] **Step 1: Tests of `TargetChoice`** in `TargetChoiceTests.cs`: `AsSet_HasNoFolderAndNoTicks`;
  `Exactly_KeepsTheFolder` and `Exactly_ABlankFolder_Throws` (`""`, `"  "`); `Below_KeepsFolderAndTicks`;
  `Below_ABlankFolder_IsTheSettingsFolder` (`Below("  ", true, false).Folder` is null);
  `TwoEqualChoices_AreEqual` (`Below(@"X:\A", true, false)` equals another made the same, differs from
  `Below(@"X:\A", false, false)` and from `Exactly(@"X:\A")`). Run them: they fail to compile.
- [ ] **Step 2: Write `TargetChoice`.** Run the tests: green.
- [ ] **Step 3: New offers tests**, beside the existing ones of the same subject (`CivitaiOffersTests.cs` for LoRAs,
  `CivitaiOffersModelTests.cs` for models, `ModelKindsTests.cs`, `HuggingFaceOffersTests.cs`), using those files'
  fixtures and helper names:
  - `TargetDirectory_Below_UsesTheChoicesTicks_NotTheSettings`: Settings have both ticks on; `Below(null, true, false)`
    gives `{root}\{base model}`, `Below(null, false, true)` gives `{root}\{category}`, `Below(null, false, false)` gives
    `{root}`; Settings with both ticks off and `Below(null, true, true)` gives `{root}\{base model}\{category}`.
  - `TargetDirectory_Below_AFolder_IsItsRoot`: `Below(@"Y:\Second", true, true)` gives `Y:\Second\{base model}\{category}`.
  - `Requests_Below_GoWhereTargetDirectorySays`: a LoRA request's `TargetDirectory` equals `TargetDirectoryAsync` for the
    same choice (one case with one tick on).
  - `ModelRequests_BelowAListedFolder_GoToTheKindsSubfolder` (Review focus 5): two picks, a checkpoint and a VAE,
    `Below(@"Y:\OtherModels", false, false)`: targets `Y:\OtherModels\checkpoints` and `Y:\OtherModels\vae`.
  - `ModelKinds.TargetDirectory`: `Below_AFolder_AddsTheKindsSubfolder`, `Below_NoFolder_IsTheModelFolder`,
    `AsSet_IsTheModelFolder`, `Exactly_IsTakenAsItIs` (the existing "picked folder" test, renamed).
  - Hugging Face: `Request_BelowAFolder_GoesToTheKindsSubfolder`.
- [ ] **Step 4: Change the signatures and bodies (D4), the callers (D5) and the fakes.** Existing tests are rewritten
  onto the new parameter with the same meaning: `(null, true)` → `AsSet`; `(null, false)` for a LoRA →
  `Below(null, false, false)`; `(folder, false)` → `Exactly(folder)`; `(folder, true)` → `Below(folder, b, c)` with the
  ticks that test's Settings have. `FakeCivitaiOffers.RequestCalls` and `FakeHuggingFaceOffers.RequestCalls` record
  `TargetChoice Target` in the place of `Folder` (and `Sort`); the fakes make their targets by the table above. Tests
  that read `.Folder` / `.Sort` assert the `Target` (`call.Target.Should().Be(TargetChoice.AsSet)`).
  In `DownloadDialog.razor` only the calls change in this task, keeping today's behaviour:
  LoRA: `_sort ? TargetChoice.Below(_folder, _settings.LoraSortByBaseModel, _settings.LoraSortByCategory) : TargetChoice.Below(_folder, false, false)`;
  model and Hugging Face: `_folder is null ? TargetChoice.AsSet : TargetChoice.Exactly(_folder)`.
  No assertion of an existing test is dropped or weakened.
- [ ] **Step 5: Check.** `dotnet build DiffusionNexus.Studio.slnx` → 0 warnings, 0 errors.
  `dotnet test DiffusionNexus.Studio.slnx --no-build` → all green.
  `grep -rnE "bool sort|sort: (true|false)|pickedFolder" src tests --include=*.cs --include=*.razor` → no hit.
- [ ] **Step 6: Commit and push**: `feat: where a download goes is one value, TargetChoice (#71)`.

### Task 2: the LoRA dialog's dropdown and two ticks

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Components/Downloads/DownloadDialog.razor` (the fragment `Destination`,
  the fields, `OnInitializedAsync`, `SeveralSubfolder`, `IsBeside`, `TargetAsync`, `ToggleSortAsync` (goes),
  `ChooseAsync`, `PickFolderAsync`, the LoRA calls of `RequestsAsync`)
- Modify: `src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (D14; delete the `.dl-folders` rules)
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Downloads/DownloadDialogTests.cs`

**Consumes:** Task 1's `TargetChoice` and signatures. **Produces** (Task 3 uses them): in the dialog's `@code`,
`private int _generation;`, `private static string OtherValue = "other"`, and one method that makes the entries for a
side, `private IReadOnlyList<string> Folders(bool models)` (the listed folders, each once, then `_folder` when it is
none of them), plus the select as a fragment both sides call: `private RenderFragment FolderSelect(bool models)`.

- [ ] **Step 1: Rewrite and add the tests** (fixture: LoRA folders `X:\Fixture\Loras` on, `Y:\Second` on, `Z:\Off`
  off; `Sample()`'s first ticked version gives `Flux.1 D\Character`). Helpers: `Select(cut)` = `cut.Find(".dest select.dest-folder")`,
  `Entries(cut)` = its options' texts, `Tick(cut, ".dest-by-base")`.
  - `GoesTo_ShowsTheFolderDropdownAndTheTwoTicks`: entries `X:\Fixture\Loras`, `Y:\Second`, `Another folder…`; the
    select's `value` is "0" and its `title` `X:\Fixture\Loras`; both ticks checked; path
    `X:\Fixture\Loras\Flux.1 D\Character` with `em` `Flux.1 D\Character`; **`cut.FindAll(".dest .text-button")` is
    empty, `.dl-folders` and `.dest .why` are absent.**
  - `TheTicks_StartAsSettingsHaveThem` (theory over the four combinations of `LoraSortByBaseModel` / `LoraSortByCategory`):
    the ticks' `checked` and the path (`…\Flux.1 D\Character`, `…\Flux.1 D`, `…\Character`, the folder alone with an
    empty `em`).
  - `ATick_ChangesThePath_AndTheRequest_AndNoSetting`: untick "Category folder" → path `X:\Fixture\Loras\Flux.1 D`;
    Download → the one request call's `Target` is `TargetChoice.Below(null, true, false)`; the Settings fake recorded
    no save.
  - `TheFirstTickedVersion_DecidesTheBaseModel` (kept from `GoesTo_FollowsTheTicksAndTheButtons`: V1 off, V0 on →
    `…\Krea 2\Character`).
  - `ChoosingAnotherLoraFolder_GoesThere`: `Select(cut).Change("1")` → path `Y:\Second\Flux.1 D\Character`, request
    `Below(@"Y:\Second", true, true)`.
  - `AnotherFolder_OpensThePicker_AndAddsItsEntry`: `_shell.PickedFolder = @"W:\Picked"`, `Change("other")` → entries
    `X:\Fixture\Loras`, `Y:\Second`, `W:\Picked`, `Another folder…`; value "2"; path starts `W:\Picked\`; the warning
    "This folder is not one of your LoRA folders, so the LoRA will not show in the LoRA Viewer." shows.
  - `AClosedPicker_PutsTheDropdownBack` (Review focus 2): `PickedFolder = null`, `Change("other")` → entries and value
    as before, and the select's key differs from the one before (read the key as `BrowseTargetTests.SelectKey` does).
  - `APickedFolderThatIsListed_IsThatEntry`: `PickedFolder = @"Y:\Second\"` → three entries, value "1", no warning, and
    the select's key differs from the one before.
  - `AFolderListedTwice_IsOneEntry` (Review focus 1): LoRA folders `X:\Fixture\Loras`, `X:\Fixture\Loras\`, `Y:\Second`
    → entries `X:\Fixture\Loras`, `Y:\Second`, `Another folder…`.
  - Beside a version (`BesideAsk()`): `AnAskWithAFolder_StartsThere_BothTicksOff` (entries end with the beside folder
    before "Another folder…", it is selected, both ticks unchecked, path = the folder, `.dest .why` is "Beside the
    version you have.", request `Below(Beside, false, false)`); `AnAskWithAFolder_ATickOn_DropsTheBesideLine` (tick
    "Base model folder" → path `{Beside}\Flux.1 D`, no `.dest .why`); `AnAskWithAFolder_AnotherFolder_DropsTheBesideLine`.
  - Several LoRAs (Review focus 4): `SeveralLoras_ThePathNamesWhatTheTicksAdd`: `…\base model\category`; "Category
    folder" off → `…\base model`; both off → the folder, empty `em`.
  - `NoLoraFolder_OffersTwoButtons`: `.dest .why` "No LoRA folder is set."; `.dest-actions button` texts "Open
    Settings", "Choose a folder…"; no select, no tick, no `.text-button`; "Choose a folder…" with a picked folder
    shows the select with that folder and "Another folder…".
  - Every existing test that clicks "Do not sort", "Sort into subfolders", "Change folder…" or a `.dl-folders` button,
    or asserts one of the two dropped sentences, is rewritten onto the controls with the same check
    (`GoesTo_NeverDoublesTheSeparator`: untick both). List in your report each test you rewrote.
  Run: the new tests fail.
- [ ] **Step 2: Build it** (D6 to D13, D15). The select's key: `$"{(models ? "models" : "loras")}|{_generation}|{string.Join("|", entries)}"`.
  The change handler: `other` → `PickFolderAsync`; a number → that entry's folder becomes `_folder` (the entry that is
  the folder Settings name sets `_folder` to that path too; a later change of Settings does not move a choice the user
  made), then `TargetAsync`. `PickFolderAsync` applies D9 and raises `_generation` at its end, in a `finally`.
- [ ] **Step 3: CSS** (D14). Braces balance: the counts of `{` and `}` in `app.css` are equal.
- [ ] **Step 4: Check.** `dotnet build DiffusionNexus.Studio.slnx` → 0 warnings.
  `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~DownloadDialog"` →
  green; then the whole solution's tests → green.
- [ ] **Step 5: Commit and push**: `feat: the download dialog picks a LoRA's folder with a dropdown and two ticks (#71)`.

### Task 3: the models' dropdown, and the buttons without a folder

**Files:**
- Modify: `DownloadDialog.razor` (the fragment `ModelDestination`, `ModelTarget`, the model and Hugging Face calls)
- Modify: `app.css` only if Task 2's rules do not cover it
- Test: `DownloadDialogTests.cs` (and the dialog's model test files beside it, if the model tests live there)

**Consumes:** Task 2's `FolderSelect(bool models)`, `Folders(bool models)`, `_generation`.

- [ ] **Step 1: Tests** (fixture: model folders `X:\Fixture\Models` default, add `Y:\OtherModels` enabled and one
  disabled):
  - `AModelsGoesTo_ShowsTheModelFolders`: entries `X:\Fixture\Models`, `Y:\OtherModels`, `Another folder…`; value "0";
    no `.dest-tick`; path `X:\Fixture\Models\checkpoints` with `em` `checkpoints`; no `.dest .why`; no `.text-button`
    inside `.dest`.
  - `AModel_ToAnotherListedModelFolder_GoesToItsKindsSubfolder`: `Change("1")` → path `Y:\OtherModels\checkpoints`;
    Download → `Target` is `TargetChoice.Below(@"Y:\OtherModels", false, false)`.
  - `AModel_ToAPickedFolder_IsTakenAsItIs`: `PickedFolder = @"W:\Picked"` → entry added and selected, path `W:\Picked`
    with an empty `em`, `Target` is `TargetChoice.Exactly(@"W:\Picked")`.
  - `AModel_APickedFolderThatIsAModelFolder_CountsAsIt` (Review focus 3): `PickedFolder = @"Y:\OtherModels\"` → value
    "1", path `Y:\OtherModels\checkpoints`, `Target` is `Below(@"Y:\OtherModels", false, false)`.
  - `AModel_Untouched_AsksAsSet`: Download without touching the block → `TargetChoice.AsSet`.
  - `SeveralModels_SayEachKindHasItsSubfolder`: path `X:\Fixture\Models\kind`, `.dest .why` "Each kind has its own
    subfolder."; after a picked folder that is not listed: path the folder, no `.dest .why`.
  - `AHuggingFaceFile_HasTheSameDropdown`: entries as for a model; `Change("1")` → the Hugging Face fake's `Target` is
    `Below(@"Y:\OtherModels", false, false)`.
  - `NoModelFolder_OffersTwoButtons`: as `NoLoraFolder_OffersTwoButtons`, with "No model folder is set.".
  - The warning "This folder is inside one of your LoRA folders. …" still shows for a picked folder inside a LoRA
    folder (the existing test, rewritten onto the select).
  - Existing model tests that click "Change folder…" or assert "Your folder for models. …" / "The folder you chose."
    are rewritten onto the controls with the same check. List them in your report.
  Run: the new tests fail.
- [ ] **Step 2: Build it** (D9, D10, D12, D13). The free-space line (`Where`) asks for the folder the files go to, as
  today.
- [ ] **Step 3: Check.** Build with 0 warnings; the whole solution's tests green;
  `grep -n "text-button" src/DiffusionNexus.Studio.Electron/Components/Downloads/DownloadDialog.razor` → only "Open on
  Civitai", "Open on Hugging Face" and the `WaitButton`'s class; `grep -rn "dl-folders\|_choosing\|ToggleSortAsync" src tests` → no hit.
- [ ] **Step 4: Commit and push**: `feat: a model's folder is a dropdown too, and a dialog without a folder has buttons (#71)`.

### Task 4: the documents, the gates, and the look on screen

**Files:**
- Modify: `CLAUDE.md` (repo root): correct every sentence this plan makes untrue (`folder` + `sort: false` under "The
  LoRA Viewer's versions"; "a folder the user picked taken as it is" under "Models": a listed model folder chosen in
  the dialog keeps the kind's subfolder; the Hugging Face line) and add under "Downloads" one bullet "**The dialog's
  "Goes to"** (#71, …)" that states: the dropdown and its entries, the two ticks and their start, "this download only",
  `TargetChoice` and its three meanings, the select's key rule and that every return from the picker raises the
  generation, and that the block holds no text button.
- Modify: the design `docs/superpowers/specs/2026-12-22-download-dialog-folder-controls-design.md`: status "approved by
  the owner on 2026-12-22"; the "Look" paragraph as D14 says; an "As built" list at its end if anything differs.

- [ ] **Step 1: The documents.**
- [ ] **Step 2: The gates.** `dotnet build DiffusionNexus.Studio.slnx` → 0 warnings;
  `dotnet test DiffusionNexus.Studio.slnx --no-build` → green;
  `foreach ($t in Get-ChildItem Scripts/Tests -Filter *.Tests.ps1) { pwsh -NoProfile -File $t.FullName }` → exit 0 each;
  `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` → green.
- [ ] **Step 3: On screen** (the handoff says how to run and capture). With a data folder of its own whose
  `settings.json` names two LoRA folders and two model folders (scratch folders, one path long), open the dialog and
  save a picture of each: (a) a LoRA from Browse Civitai, block closed; (b) the dropdown open; (c) one tick off;
  (d) "Another folder…" closed without a choice: the dropdown shows the folder again (Review focus 2); (e) a model
  from Browse Civitai's Models side; (f) several LoRAs ("Download {n}"); (g) the dialog without any folder set.
  **Never press Download.** Look at each picture yourself and say what it shows.
- [ ] **Step 4: Commit and push**: `docs: the download dialog's "Goes to" in CLAUDE.md and the design (#71)`.

## Not part of this

- "Open on Civitai" and "Open on Hugging Face" in the dialog stay text buttons (they open a web page).
- Text buttons on other pages and in the Downloads panel.
- Browse Civitai's row `BrowseTarget` and the Settings page: no change in what they do or how they look.
- Saving the dialog's choice as the new default.
- The pull request: the session that handed this over opens it after its own check and a review.
