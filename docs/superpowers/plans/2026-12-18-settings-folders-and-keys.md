# Settings: folders and keys (#42) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Studio's Settings page shows and changes the LoRA folders, the model folders, the folder rule for downloads and the Civitai and Hugging Face keys.

**Architecture:** The values stay in `settings.json` under the keys the import already writes, so imported values show up unchanged. The store gets one save per field. Pure rules (which folder downloads go to, how a download's subfolder is named) live in Core with tests; three page sections in `Components/Pages/Settings` follow `DatasetFolderSection`.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2, Moq.

**Spec:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`, issue #42 (`gh issue view 42 -R Into-The-Latent/DiffusionNexus.Studio`).

## Global Constraints

- Repo rules in `CLAUDE.md` apply. Build with 0 warnings, then run the tests, after every task.
- No new package except `System.Security.Cryptography.ProtectedData` (MIT, Microsoft), in the Electron project only. After adding it, run `pwsh Scripts/Generate-ThirdPartyNotices.ps1` (without `-RefreshNpm`) and commit the regenerated `PACKAGE-INVENTORY.md` and `THIRD-PARTY-NOTICES.txt`; `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` must pass. If the script changes the npm inventory, restore that file.
- A key in plain text never reaches rendered HTML, a log line, an exception message, a URL or a `ToString()`.
- No file on disk is ever deleted or moved by this issue. Removing a folder removes a list entry.
- No library or settings read in the static prerender: a section reads in the circuit (`RendererInfo.IsInteractive`), as `DatasetFolderSection` does.
- Every question that blocks the page uses `Components/Shared/Dialog.razor`. Styles go into `wwwroot/app.css` and reuse the `.li-*` classes; no inline script.
- Wording: plain sentences, as in the texts given below. They are copy, use them verbatim.
- Never run a check on the owner's settings: a test run of the app sets `DIFFUSIONNEXUS_STUDIO_DATA` to a scratch folder.

## Review Focus

1. A key pasted with a line break or blanks around it is saved without them, and a text of only blanks is "no key".
2. A saved key that this Windows user cannot decrypt (file copied from another PC) shows "The saved key cannot be read on this PC. Enter it again." and never throws.
3. The same folder added again in another spelling (`E:\AI\Loras\`, `e:/ai/loras`) is refused.
4. `settings.json` that is there but unusable: every save throws `InvalidDataException`, the page says so and keeps showing the old state.
5. Save pressed twice quickly, or a second change while the first is being saved: one after the other, no lost change.

## File Structure

| File | Responsibility |
|---|---|
| `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs` (modify) | Three new fields, six new saves on `IStudioSettingsStore` |
| `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs` (modify) | Reads and writes them |
| `src/DiffusionNexus.Studio.Core/Library/FolderPaths.cs` (create) | Comparing folder paths: same, inside |
| `src/DiffusionNexus.Studio.Core/Library/LoraFolderRule.cs` (create) | A download's subfolder: port of the old `LoraPathBuilder` |
| `src/DiffusionNexus.Studio.Core/Settings/DownloadFolders.cs` (create) | Which folder downloads go to, from the settings |
| `src/DiffusionNexus.Studio.Core/Settings/FolderListEdit.cs` (create) | Add / remove / enable on a folder list, with the refusals |
| `src/DiffusionNexus.Studio.Core/Settings/ApiKeys.cs` (create) | `ApiKeyKind`, `ApiKeyState`, `IKeyProtector`, `IApiKeys`, `ApiKeys` |
| `src/DiffusionNexus.Studio.Core/Settings/LoraFolderChanges.cs` (create) | The signal "the LoRA folders changed" |
| `src/DiffusionNexus.Studio.Electron/Services/Accounts/DpapiKeyProtector.cs` (create) | DPAPI, the old app's format |
| `src/DiffusionNexus.Studio.Electron/Services/Accounts/ApiKeyCheck.cs` (create) | Asks Civitai / Hugging Face whether a key works |
| `src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/FolderList.razor` (create) | The rows of one folder list, shared by both sections |
| `…/Settings/LoraFoldersSection.razor`, `ModelFoldersSection.razor`, `AccountsSection.razor` (create) | The three sections |
| `src/DiffusionNexus.Studio.Electron/Components/Mockups/SettingsPage.razor` (modify) | Hosts them |
| `src/DiffusionNexus.Studio.Electron/Services/Library/LoraCardList.cs` (modify) | Cards go out of date when the LoRA folders change |
| `src/DiffusionNexus.Studio.Electron/Services/HostServiceCollectionExtensions.cs` (modify) | Registrations |
| `tests/…` | One test file beside each of the above, in the matching test project and folder |

---

### Task 1: The settings store knows the new fields

**Files:**
- Modify: `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs`, `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`
- Modify: `tests/DiffusionNexus.Studio.Electron.Tests/Support/FakeStudioSettingsStore.cs` (and any other `IStudioSettingsStore` implementation the build names)
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Settings/` (add to the existing store tests; follow their file's style)

**Interfaces — Produces:**

```csharp
// StudioSettings: three new parameters at the end
string? LoraDownloadFolder = null,      // "loraDownloadFolder": missing or unusable = null
bool LoraSortByBaseModel = true,        // "loraSortByBaseModel": missing or unusable = true
bool LoraSortByCategory = true          // "loraSortByCategory":  missing or unusable = true

// IStudioSettingsStore
Task SaveLoraFoldersAsync(IReadOnlyList<FolderSetting> folders, CancellationToken ct = default);
Task SaveBaseModelFoldersAsync(IReadOnlyList<BaseModelFolderSetting> folders, CancellationToken ct = default);
Task SaveLoraDownloadFolderAsync(string? path, CancellationToken ct = default);          // null removes the key
Task SaveLoraSortAsync(bool byBaseModel, bool byCategory, CancellationToken ct = default); // one write, both keys
Task SaveCivitaiApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default);     // null removes the key
Task SaveHuggingfaceApiKeyProtectedAsync(string? protectedText, CancellationToken ct = default); // null removes the key
```

Decisions:
- The folder lists keep the keys and the shape the import writes (`loraFolders`, `baseModelFolders`, camelCase entries). **An empty list is written as `[]`, the key is never removed:** an absent key would let "Import again" bring the old app's folders back.
- A folder entry with a null, empty or blank path is refused with `ArgumentException` before anything is written (a load would drop the whole list).
- All six throw `InvalidDataException` for a file that is there but unusable (`replaceUnusableFile: false`), like the existing saves.
- `SaveImportedIfAbsentAsync` is unchanged: a key the user saved counts as present.

- [ ] **Step 1: Write the failing tests** — each as its own `[Fact]`, on a temp file as the existing store tests do:
  - `SaveLoraFolders_ThenLoad_GivesTheSameList_InOrder`
  - `SaveLoraFolders_Empty_WritesAnEmptyList_AndImportDoesNotFillIt` (after it, `SaveImportedIfAbsentAsync` with folders returns no `loraFolders` key and the list stays empty)
  - `SaveLoraFolders_BlankPath_Throws_AndWritesNothing`
  - `SaveBaseModelFolders_ThenLoad_KeepsIsDefault`
  - `SaveLoraDownloadFolder_Null_RemovesTheKey`
  - `LoraSort_MissingKeys_AreTrue`, `LoraSort_UnusableValue_IsTrue`, `SaveLoraSort_WritesBoth`
  - `SaveCivitaiKey_Null_RemovesTheKey`, `SaveHuggingfaceKey_KeepsTheCivitaiKey`
  - `EveryNewSave_OnAnUnusableFile_ThrowsInvalidData_AndLeavesTheFile` (a `[Theory]` over the six)
  - `NewSaves_KeepUnknownKeys` (a key this build does not know survives)
- [ ] **Step 2: Run them, expect failures** — `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~Settings"`
- [ ] **Step 3: Implement** in the two Core files; update the fakes so the solution builds.
- [ ] **Step 4: Run** — `dotnet build DiffusionNexus.Studio.slnx` (0 warnings), then the filter above: all pass.
- [ ] **Step 5: Commit** — `feat: settings store saves folders, the folder rule and the keys (#42)`

### Task 2: The folder rules

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Library/FolderPaths.cs`, `src/DiffusionNexus.Studio.Core/Library/LoraFolderRule.cs`, `src/DiffusionNexus.Studio.Core/Settings/DownloadFolders.cs`, `src/DiffusionNexus.Studio.Core/Settings/FolderListEdit.cs`
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Library/FolderPathsTests.cs`, `LoraFolderRuleTests.cs`, `tests/DiffusionNexus.Studio.Core.Tests/Settings/DownloadFoldersTests.cs`, `FolderListEditTests.cs`

**Interfaces — Produces:**

```csharp
public static class FolderPaths
{
    public static bool Same(string a, string b);      // case ignored, / and \ alike, a trailing separator ignored
    public static bool IsInside(string path, string folder); // whole segments only: D:\ModelsOld is not inside D:\Models; a folder is not inside itself
}

public static class LoraFolderRule
{
    public const string UnknownFolderName = "Unknown";
    public static string SanitizeFolderName(string name);
    public static string TargetDirectory(string root, string? baseModel, string? category, bool byBaseModel, bool byCategory);
}

public static class DownloadFolders
{
    /// The LoRA folder downloads go to: LoraDownloadFolder when it is a listed, enabled folder; else the first enabled; else null.
    public static string? ForLoras(StudioSettings settings);
    /// The model folder downloads go to: the first enabled one marked IsDefault; else the first enabled; else null.
    public static string? ForModels(StudioSettings settings);
}

public enum FolderRefusal { None, Blank, AlreadyListed, InsideListed, ContainsListed }
public static class FolderListEdit
{
    public static FolderRefusal CanAdd(IEnumerable<string> listed, string? candidate);
    public static string Text(FolderRefusal refusal, string other); // the sentence for the page; "" for None
}
```

Decisions:
- `LoraFolderRule` is a port of the old app's `LoraPathBuilder.SanitizeFolderName`, `IsUnresolvedCategory`, the placeholder test (`null`, blank or `"???"` is a placeholder) and the five-argument `BuildTargetDirectory`, in `E:\Repos\DiffusionNexus\DiffusionNexus.Service\Services\Lora\LoraPathBuilder.cs` (read only, never edit that repo). Port the matching cases of `E:\Repos\DiffusionNexus\DiffusionNexus.Tests\Service\Lora\LoraPathBuilderTests.cs`. Rules to keep: a placeholder base model gives `Unknown` when `byBaseModel` is on; a blank or `Unknown` category gives no segment; invalid file-name characters become `_`; trailing dots and blanks are cut; an emptied name is `_`.
- `FolderRefusal` texts, verbatim: `AlreadyListed` → "This folder is already in the list." · `InsideListed` → "This folder is inside {other}, which is already in the list." · `ContainsListed` → "This folder contains {other}, which is already in the list." · `Blank` → "Choose a folder."
- Entries that are already nested in an imported list are left as they are; the rule applies to adding.

- [ ] **Step 1: Write the failing tests** — the ported cases, plus:
  - `Same_IgnoresCase_SlashKind_AndATrailingSeparator` (`E:\AI\Loras\` vs `e:/ai/loras`)
  - `IsInside_WholeSegmentsOnly`, `IsInside_AFolderIsNotInsideItself`, `IsInside_ADriveRoot` (`E:\x` inside `E:\`)
  - `ForLoras_TheChosenFolder_WhenListedAndEnabled`, `ForLoras_ChosenButDisabled_FallsToTheFirstEnabled`, `ForLoras_ChosenButNotListed_FallsToTheFirstEnabled`, `ForLoras_NoEnabledFolder_IsNull`, `ForLoras_NoList_IsNull`
  - `ForModels_TheDefault`, `ForModels_DefaultDisabled_FallsToTheFirstEnabled`, `ForModels_None_IsNull`
  - `CanAdd` for each refusal, with the other-spelling case of Review Focus 3
- [ ] **Step 2: Run, expect failures** — `dotnet test tests/DiffusionNexus.Studio.Core.Tests --filter "FullyQualifiedName~Folder"`
- [ ] **Step 3: Implement.** `LoraFolderMatcher` in `Data/Library/LoraCards.cs` keeps its own normalising; do not change it.
- [ ] **Step 4: Run** — build 0 warnings; the filter passes.
- [ ] **Step 5: Commit** — `feat: folder rules for downloads and the folder lists (#42)`

### Task 3: The keys

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Settings/ApiKeys.cs`, `src/DiffusionNexus.Studio.Electron/Services/Accounts/DpapiKeyProtector.cs`, `src/DiffusionNexus.Studio.Electron/Services/Accounts/ApiKeyCheck.cs`
- Modify: `src/DiffusionNexus.Studio.Electron/DiffusionNexus.Studio.Electron.csproj`, `Services/HostServiceCollectionExtensions.cs`, `PACKAGE-INVENTORY.md`, `THIRD-PARTY-NOTICES.txt`
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Settings/ApiKeysTests.cs`, `tests/DiffusionNexus.Studio.Electron.Tests/Services/Accounts/DpapiKeyProtectorTests.cs`, `ApiKeyCheckTests.cs`; extend `DependencyInjectionTests.cs`

**Interfaces — Consumes:** Task 1's two key saves. **Produces:**

```csharp
public enum ApiKeyKind { Civitai, HuggingFace }
public enum ApiKeyState { None, Saved, Unreadable }

public interface IKeyProtector
{
    string Protect(string plain);
    string? Unprotect(string protectedText); // null when it cannot be read; never throws
}

public interface IApiKeys
{
    event Action? Changed;                                              // after a save or a removal, on any thread
    Task<ApiKeyState> GetStateAsync(ApiKeyKind kind, CancellationToken ct = default);
    Task<string?> GetAsync(ApiKeyKind kind, CancellationToken ct = default); // the plain key; null for None and Unreadable
    Task SaveAsync(ApiKeyKind kind, string plain, CancellationToken ct = default);
    Task RemoveAsync(ApiKeyKind kind, CancellationToken ct = default);
}
public sealed class ApiKeys(IStudioSettingsStore store, IKeyProtector protector) : IApiKeys
{
    public static string? Clean(string? typed); // trimmed; null for null, empty or only blanks
}

public enum KeyVerdict { Works, Rejected, NotChecked }
public sealed record KeyCheck(KeyVerdict Verdict, string Text); // Text: the sentence for the page
public interface IApiKeyCheck { Task<KeyCheck> CheckAsync(ApiKeyKind kind, string plain, CancellationToken ct = default); }
```

Decisions:
- **Format = the old app's**, so an imported key reads and a key Studio writes would read there: `Base64(ProtectedData.Protect(UTF8(plain), null, DataProtectionScope.CurrentUser))`. The old code is `E:\Repos\DiffusionNexus\DiffusionNexus.Infrastructure\Services\SecureStorageService.cs` (Windows branch only).
- `DpapiKeyProtector` is in the Electron project, marked `[SupportedOSPlatform("windows")]`, registered as the `IKeyProtector`. The build must stay at 0 warnings (no CA1416).
- `SaveAsync` stores `Clean(plain)`; a cleaned null throws `ArgumentException`.
- `ApiKeyCheck` takes an `HttpClient` (register one singleton `HttpClient` for it with a 15 s timeout; #43 brings the real gateway). The key is sent as `Authorization: Bearer <key>`, never in the URL.
  - Civitai: `GET https://civitai.com/api/v1/me`. Hugging Face: `GET https://huggingface.co/api/whoami-v2`. (Changed 2026-12-18: Civitai's public list `models?limit=1` answers 200 for a made-up key, so it cannot tell a wrong key from none. `/me` answers 401 for a made-up key and for none. That it answers 200 for a real key could not be tried without a real key, so a rejected key can still be saved: see Task 4.)
  - 2xx → `Works`, "Works". 401 or 403 → `Rejected`, "Civitai did not accept this key." / "Hugging Face did not accept this key." Anything else, a timeout or no connection → `NotChecked`, "It could not be tried: {reason in a few plain words, never the key}".
  - Read `E:\Repos\DiffusionNexus\DiffusionNexus.Civitai\CivitaiClient.cs` for how the old client sends the key. If it sends it another way, keep the header and note it in your report.
- `KeyCheck`, the exceptions and `ApiKeys` never put the key into a message. Add a test that `ToString()` of every new record holds no key.

- [ ] **Step 1: Write the failing tests**
  - `ApiKeysTests` (with a fake protector that reverses the text): `NoKey_IsNone`; `Save_ThenGet_GivesTheKey_AndStateSaved`; `Save_TrimsBlanksAndLineBreaks` (`"  abc\r\n"` → `"abc"`); `Save_OnlyBlanks_Throws`; `Remove_ThenState_IsNone`; `Unreadable_StateUnreadable_AndGetIsNull` (protector returns null); `Save_RaisesChanged`; `Civitai_And_HuggingFace_AreSeparate`.
  - `DpapiKeyProtectorTests`: `RoundTrips`; `ReadsWhatTheOldAppWrote` (protect with `ProtectedData` directly, as above, then `Unprotect`); `Unprotect_Garbage_IsNull` (`"not base64"`, and valid Base64 that is no DPAPI blob).
  - `ApiKeyCheckTests` (a fake `HttpMessageHandler`): `Civitai_200_Works`; `Civitai_401_Rejected`; `HuggingFace_401_Rejected`; `ServerError_NotChecked`; `NoConnection_NotChecked`; `Timeout_NotChecked`; `TheKey_IsInTheHeader_NeverInTheUrl`; `NoText_HoldsTheKey` (every verdict's `Text` and `ToString()`).
  - `DependencyInjectionTests`: `IApiKeys`, `IKeyProtector`, `IApiKeyCheck` resolve.
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement**, add the package, regenerate the inventory.
- [ ] **Step 4: Run** — build 0 warnings; `dotnet test DiffusionNexus.Studio.slnx --no-build`; `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` exits 0.
- [ ] **Step 5: One live check, by hand, without any real key:** call `CheckAsync(ApiKeyKind.Civitai, "0000000000000000000000000000dead")` and the same for Hugging Face against the real sites (a scratch console snippet or a skipped-by-default test). Both must answer `Rejected`. **If either answers `Works`, stop and report**: the endpoint does not tell a wrong key from none, and the plan needs another one.
- [ ] **Step 6: Commit** — `feat: the Civitai and Hugging Face keys, stored like the old app's (#42)`

### Task 4: The three sections on the Settings page

**Files:**
- Create: `src/DiffusionNexus.Studio.Core/Settings/LoraFolderChanges.cs`; `src/DiffusionNexus.Studio.Electron/Components/Pages/Settings/FolderList.razor`, `LoraFoldersSection.razor`, `ModelFoldersSection.razor`, `AccountsSection.razor`
- Modify: `Components/Mockups/SettingsPage.razor`, `Services/Library/LoraCardList.cs`, `Services/HostServiceCollectionExtensions.cs`, `wwwroot/app.css`
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/Settings/LoraFoldersSectionTests.cs`, `ModelFoldersSectionTests.cs`, `AccountsSectionTests.cs`; extend `Services/Library/` card-list tests and `Components/Mockups/MockPagesTests.cs`

**Interfaces — Consumes:** everything Tasks 1 to 3 produce. **Produces:**

```csharp
/// Singleton. Whoever changes the LoRA folder list raises it; the card list listens.
public sealed class LoraFolderChanges { public event Action? Changed; public void Raise(); }
```

Pattern to follow: `Components/Pages/Settings/DatasetFolderSection.razor` and its tests (`DatasetFolderSectionTests`, the `Do(...)` helper, `FakeDesktopShell.PickedFolder`, `FakeStudioSettingsStore.SaveError`).

**What the user sees** (the mockup's "1 Settings" screen is the picture):

*LoRA folders* (`<section class="li-section">`, heading "LoRA folders")
- One row per folder, in the list's order: a checkbox (on / off), the path, and at the right either the mark **"Downloads go here"** or, on an enabled row, the button **"Use for downloads"**; then **✕** (title "Remove from the list (no file is deleted)").
- A folder that `Directory.Exists` does not find shows "Not reachable right now" under its path. It stays in the list and keeps its mark. Looked at again on `WindowFocus.Returned`.
- The mark follows `DownloadFolders.ForLoras`: if the chosen folder is switched off or removed, the mark moves by itself and the page shows no error.
- No enabled folder: "No folder for downloads yet." No entry at all: also "No folder listed: the LoRA Viewer shows every LoRA of the library."
- **"Add folder…"** opens `PickFolderAsync("Add a LoRA folder")`. A refusal (`FolderListEdit`) shows its sentence in `.li-error` and adds nothing. A new folder is added enabled, at the end.
- **✕** asks in a `Dialog`: title "Remove this folder from the list?", text "The LoRAs in it no longer show in the LoRA Viewer. No file is deleted.", confirm "Remove".
- Part "Sort downloads into subfolders": two checkboxes, "By base model" and "By category", saved on change; below them "Example: {path}", built with `LoraFolderRule.TargetDirectory(ForLoras, "Krea 2", "Style", …)` plus `\example.safetensors`. Without a download folder the line is left out.
- After every successful change of the list (add, remove, on / off) the section calls `LoraFolderChanges.Raise()`.

*Model folders* (heading "Model folders", line "Checkpoints, VAEs and text encoders. Each kind goes into its own subfolder.")
- The same rows through the same `FolderList` component. "Downloads go here" is the entry `DownloadFolders.ForModels` names; "Use for downloads" sets `IsDefault` on that entry and clears it on the others, in one save. `PickFolderAsync("Add a model folder")`. Removing asks "Remove this folder from the list?" / "No file is deleted." No subfolder ticks, no `LoraFolderChanges`.

*Accounts* (heading "Accounts", line "Kept encrypted on this PC. Civitai needs a key for many downloads, Hugging Face only for some models.")
- One block per key (Civitai, Hugging Face): a state line, a password box, **Save**, and **Remove** when a key is saved; a link button "Get a key on Civitai" → `https://civitai.com/user/account`, "Get a key on Hugging Face" → `https://huggingface.co/settings/tokens`, through `IDesktopShell.OpenExternalAsync`.
- State line: `None` → "No key" · `Saved` → "A key is saved" · `Unreadable` → "The saved key cannot be read on this PC. Enter it again."
- **The box is never filled with a saved key.** It is empty after a save.
- **Save:** the box and the buttons are off and the line says "Trying the key" (with `LibraryWaiting`'s dots) while `IApiKeyCheck` runs. `Works` → saved, the line reads "A key is saved · Works". `Rejected` → not saved, the text stays in the box, the check's sentence in `.li-error`, and beside it the text button **"Save it anyway"**: it saves the key without another check, and the line then reads "A key is saved · It was not accepted when it was tried". (The check must never be the reason a good key cannot be stored.) `NotChecked` → saved, "A key is saved · " + the check's sentence. An empty box: Save is off.
- **Remove** asks in a `Dialog`: "Remove the Civitai key?" / "Downloads that need it will fail until you enter one again." / "Remove".
- A save that throws shows "The settings could not be saved: {message}" and changes nothing on screen.

`SettingsPage.razor` hosts `<LoraFoldersSection />`, `<ModelFoldersSection />`, `<AccountsSection />` between the dataset section and the import section; the placeholder's first line becomes "The engine and the look of the app."

`LoraCardList`: subscribes to `LoraFolderChanges.Changed` and treats it exactly like `ILoraLibrary.CardsChanged` (the cards are out of date; an open viewer reads again).

Saves of one section run one after the other (a field `Task` chain as `_captionSaves` in `DatasetPage`, or a `SemaphoreSlim`): a second click while the first save runs is not lost and never compares with a state about to change.

- [ ] **Step 1: Write the failing tests** (bunit; set an interactive `RendererInfo` as the other section tests do)
  - LoRA folders: `ShowsTheFolders_InOrder_WithTheDownloadMark`; `NoFolders_SaysSo`; `Add_SavesTheFolder_Enabled_AndRaisesTheChange`; `Add_Cancelled_ChangesNothing`; `Add_TheSameFolderInAnotherSpelling_IsRefused` (`E:\AI\Loras` listed, `e:/ai/loras/` picked → "This folder is already in the list."); `Add_InsideAListedFolder_IsRefused`; `SwitchOff_SavesIt_AndTheMarkMoves`; `UseForDownloads_SavesTheChoice`; `Remove_Asks_ThenRemovesTheEntry`; `Remove_Cancelled_KeepsIt`; `AFolderThatIsNotThere_SaysNotReachable_AndStays`; `SortTicks_SaveOnChange_AndTheExampleFollows` (both on → `…\Krea 2\Style\example.safetensors`; category off → `…\Krea 2\example.safetensors`); `ASaveThatFails_SaysWhy_AndShowsTheOldState`; `TwoQuickChanges_AreBothSaved`.
  - Model folders: `ShowsTheDefaultAsDownloadFolder`; `UseForDownloads_MovesIsDefault_InOneSave`; `Add_And_Remove`.
  - Accounts: `NoKey_SaysNoKey`; `SavedKey_SaysSaved_AndTheBoxIsEmpty`; `Unreadable_SaysEnterAgain`; `Save_Works_StoresTheKey`; `Save_Rejected_StoresNothing_AndKeepsTheText`; `Rejected_SaveItAnyway_StoresTheKey_AndSaysItWasNotAccepted`; `Save_NotChecked_StoresTheKey_AndSaysWhy`; `Save_WithBlanksAround_StoresTheCleanKey`; `Save_EmptyBox_IsOff`; `WhileTrying_TheButtonsAreOff`; `Remove_Asks_ThenRemoves`; `TheKey_IsNeverInTheMarkup` (after each of the three verdicts, `cut.Markup` holds no key); `GetAKey_OpensTheSite`.
  - Card list: `AChangeOfTheLoraFolders_PutsTheCardsOutOfDate`.
  - `MockPagesTests`: the Settings page renders the three sections and still links to the licences.
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — build 0 warnings; `dotnet test DiffusionNexus.Studio.slnx --no-build`: everything passes.
- [ ] **Step 5: Commit** — `feat: Settings shows and changes the LoRA folders, model folders and keys (#42)`

### Task 5: Docs and the check in the running app

**Files:**
- Modify: `CLAUDE.md` (a section "Settings: folders and keys" after "Datasets": the rules of this plan in the file's style: where the values live, the empty-list rule, the key rules, who raises `LoraFolderChanges`, the one `FolderList` component), `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md` ("As built": what deviated)

- [ ] **Step 1:** Write the docs.
- [ ] **Step 2: Check in the running app, without a window and without the owner's data.** Recipe (it worked before in this repo): build Debug; copy `src/DiffusionNexus.Studio.Electron/bin/Debug/net10.0/win-x64` **without** `.electron` into a scratch folder; set `DIFFUSIONNEXUS_STUDIO_DATA` to another empty scratch folder; start the exe from the copy (it prints "Now listening on: http://localhost:PORT"); drive `http://localhost:PORT/settings` with Python Playwright and the headless shell at `%LocalAppData%\ms-playwright\chromium_headless_shell-1234\chrome-headless-shell-win64\chrome-headless-shell.exe` (`executable_path=`). The folder dialog does not exist there, so for "Add folder…" write the list into the scratch `settings.json` before the start. Check and report with screenshots:
  1. A fresh data folder: the three sections show their empty states.
  2. With two LoRA folders in `settings.json` (one that exists, one that does not): rows, mark, "Not reachable right now"; switching one off moves the mark; the ticks change the example line; after a reload everything is as left, and `settings.json` holds it.
  3. A made-up Civitai key: "Civitai did not accept this key.", nothing saved. 
  4. The page's HTML and the scratch `settings.json` never hold a plain key.
  Stop the exe by its process id afterwards.
- [ ] **Step 3: Commit** — `docs: Settings folders and keys (#42)`

## Out of scope

Moving or sorting files; gallery folders; the "At the same time" setting (it comes with #43); the rest of the Settings mockup; any use of the keys or folders by a download (#43).
