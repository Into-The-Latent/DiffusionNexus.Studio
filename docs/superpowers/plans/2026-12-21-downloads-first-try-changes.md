# Downloads: four changes after the first try (#63) — Implementation Plan

**Goal:** Four changes the owner asked for on 2026-12-21 after trying the downloads: a bigger picture in the download
dialog, "N versions installed" on a Browse Civitai card, the download folder and its subfolder ticks on the Browse Civitai
page, and a pasted link's model shown also in SFW mode.

**Issue:** #63 (milestone "Downloads: LoRAs and models"). One issue, one pull request, branch
`feature/63-downloads-first-try-changes`.

**Design it extends:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md`; the rules live in the repo's
`CLAUDE.md` ("Downloads", "Browse Civitai", "The shell"). Add a section "#63: changes after the first try (2026-12-21)" to
the design doc with the decisions below, and correct every sentence of `CLAUDE.md` this plan makes untrue (listed per
task). Editing `CLAUDE.md` and the design doc is part of this task.

## Global constraints

- Build with 0 warnings; all tests green; licence gate green. FluentAssertions 7.2.2, never 8.x. No new package.
- Tests first for every rule (see it fail, then make it pass). bunit for components, plain xUnit for rules.
- No new JavaScript. The only inline handler allowed is the `onerror` class swap on a picture (`CLAUDE.md`, "The shell").
- `app.css` has no compiler: after editing it, check that the braces balance.
- Match the code around each change: the comment style (what and why, with the issue number), the naming, the patterns.
- Never the owner's data: tests use temp folders and fakes only.

## Decisions (the owner's order, and the calls made for him)

| # | Decision | Reason |
|---|---|---|
| D1 | The dialog's picture is 120 × 160 px (was 62 × 62). | Owner: "way too small". Civitai pictures are mostly upright; the dialog is about 500 px wide. |
| D2 | One badge counts the installed versions: "Installed" when the newest is the only installed one; otherwise "1 version installed" / "N versions installed". "Older version installed" is gone. | Owner: the other version is often for another base model, not an older one. |
| D3 | Browse Civitai gets a row "Downloads go to": a select of the enabled folders plus the ticks "Base model folder" and "Category folder". It edits the existing settings (`LoraDownloadFolder`, `LoraSortByBaseModel`, `LoraSortByCategory`; on the Models side the `IsDefault` mark of `BaseModelFolders`). No new setting, no example path. | Owner: pick and switch without going to Settings; "bring back" the old app's tick (`DownloadDestinationView`: "Create Base Model Folder", "Create Category Folder", both on by default; the old browser hid the preview path). One truth: Settings and the page show the same value. |
| D4 | In SFW mode a model shown for a pasted link is not hidden. Its card shows the safe picture when it has one, otherwise its picture blurred; an "NSFW" badge; a line above the cards. | Owner: "The user should be in control of the app… show a warning or something, or blur the image, but definitely show it." This is the one exception to "SFW hides, never blurs". |
| D5 | Everything else in SFW mode is unchanged: text searches hide and count NSFW models; the dialog's head shows the safe picture or "No preview"; the Downloads panel and the LoRA Viewer hide an NSFW model and count it. | Not asked; SFW mode stays safe for recording. |

---

## Task 1: the dialog's picture (D1)

**Files:** `src/DiffusionNexus.Studio.Electron/Components/Downloads/ModelHead.razor`,
`src/DiffusionNexus.Studio.Electron/wwwroot/app.css` (`.dl-model`), tests in
`tests/DiffusionNexus.Studio.Electron.Tests/Components/Downloads/` (a new `ModelHeadTests.cs`, or beside the dialog's tests).

- `ModelHead` renders the picture the way `CivitaiCard` does: an `<img loading="lazy" alt="" src=…>` with the `onerror`
  class swap (`this.parentElement.classList.add('no-pic')`), keyed by the address, and a text under it: "Video preview" when
  `Offer.IsVideoOnly`, else "No preview". With `Picture` null: no `<img>`, the class `no-pic` from the start. The
  background-image style and `CssSafe` go.
- CSS: the head's picture box (give it its own class, e.g. `dl-pic`) is 120 × 160 px, `object-fit: cover`,
  `object-position: center 20%`, radius 8 px; the text is centred and muted, shown only with `no-pic`. `.dl-model` aligns its
  two parts to the top (`align-items: flex-start`). The Hugging Face head (`DownloadDialog.razor`, `<div class="th">`) has no
  picture and keeps its 62 px box.
- Tests: with a picture, an `img` with that `src` and no `no-pic`; without one, no `img`, the class and "No preview"; a
  video-only offer says "Video preview"; SFW mode with an NSFW offer that has no safe picture renders no `img` (through the
  dialog, as its existing picture tests do).
- `CLAUDE.md`: add `ModelHead` to the list of places that carry the `onerror` handler (and `CivitaiCard`, if it is missing
  there).

## Task 2: "N versions installed" (D2)

**Files:** `Components/Pages/BrowseCivitai/BrowseCard.cs`, `CivitaiCard.razor`, their tests
(`tests/…/Components/BrowseCivitai/`).

- `BrowseCard`: replace `bool OlderInstalled` by `int InstalledVersions` = `Offer.Versions.Count(v => v.State == OfferState.Installed)`.
  Add `string? InstalledBadge`: null for 0; `"Installed"` when the count is 1 and the newest version is the installed one;
  else `LibraryText.Count(n, "version", "versions") + " installed"` (check that helper's output format: the text must read
  "1 version installed", "3 versions installed"). `Shows` compares the count.
- `CivitaiCard.razor`: one `<span class="chip have">@badge</span>` when `InstalledBadge` is not null, in place of the two
  `@if` blocks. The button's text and `CardAction` are unchanged.
- Tests (table): newest only → "Installed"; an older one only → "1 version installed"; two older → "2 versions installed";
  newest + one older → "2 versions installed" (and still one badge); none → no badge. A model card (checkpoint) follows the
  same rule. No test may still expect "Older version installed".
- `CLAUDE.md` / design doc: replace any mention of "Older version installed".

## Task 3: "Downloads go to" on Browse Civitai (D3)

**Files:** new `Components/Pages/BrowseCivitai/BrowseTarget.razor` (the row), `BrowseCivitaiPage.razor` (places it between
`BrowseToolbar` and the notes), `app.css`, `DownloadDialog.razor` (the doubled backslash), tests.

**Pattern to follow:** `Components/Pages/Settings/LoraFoldersSection.razor` and `ModelFoldersSection.razor`: read the
settings in `OnInitializedAsync` only when `RendererInfo.IsInteractive`; one step after the other (`Queue`); a failed save
shows "The settings could not be saved: {message}" and resets the control (`_generation` as `@key`); read again on
`WindowFocus.Returned` and `LoraFolderChanges.Changed`; `Post` onto the dispatcher; dispose the handlers.

- `[Parameter] bool Models` (the page passes `Session.Filter.IsModels`).
- **LoRA side:** label "Downloads go to", a `<select aria-label="Downloads go to">` with one option per entry of
  `settings.Imported.LoraFolders` that is enabled and has a non-blank path, in list order, the option's value being the
  entry's place in the list (a list may hold one folder twice), its text the path. Selected: `DownloadFolders.ForLorasAt`.
  A change saves `SaveLoraDownloadFolderAsync(path)`. Beside it two ticks: "Base model folder" (`LoraSortByBaseModel`) and
  "Category folder" (`LoraSortByCategory`), saved with `SaveLoraSortAsync(byBaseModel, byCategory)` as
  `LoraFoldersSection.SetSortAsync` does (the tick that did not change keeps what the step before left). Titles (tooltips):
  "A subfolder named after the LoRA's base model" / "A subfolder named after the LoRA's category". **No example path, no
  preview.**
- **Models side:** the same label and a select of the enabled, non-blank `BaseModelFolders`; selected
  `DownloadFolders.ForModelsAt`; a change marks that entry `IsDefault` and clears the mark on the others through
  `EditBaseModelFoldersAsync`, exactly as `ModelFoldersSection.UseForDownloadsAsync` does (by place, and only when that
  place still holds that path). No ticks.
- **No usable folder on that side:** instead of the select: "No LoRA folder is set." / "No model folder is set." and a text
  button "Open Settings" (`NavigationManager.NavigateTo("settings")`, as `DownloadDialog.OpenSettings`). The ticks still
  show on the LoRA side.
- One folder only: the select still shows (it says where downloads go).
- The one click and the dialog need no change: both read the settings when they run (`BrowseCivitaiPage.DownloadAsync`,
  `DownloadDialog.OnInitializedAsync`). Add a page test that proves it: choose another folder in the row, click a card's
  "Download", and the request's `TargetDirectory` is under the newly chosen folder; untick "Base model folder" and the
  target has no base-model part.
- The row must not make the header wrap badly at 1,000 px: it is its own row (`.bc-target`), the select shrinks
  (`min-width: 0`, `max-width` about 420 px, ellipsis), the ticks do not wrap inside a label.
- **Doubled backslash (dialog):** `DownloadDialog.Destination` and `ModelDestination` write `@Root@Separator<em>…</em>`;
  with a folder that ends in `\` (the owner's `F:\SoftwareTest\LAB\`) this reads `LAB\\Krea 2`. Show the root without its
  trailing separators before the separator, and no separator at all when nothing follows (so a bare `F:\` still reads
  `F:\`). Display only: the real target is built with `Path.Combine` and is right. Test both destinations with a root that
  ends in a backslash, and a drive root.
- Tests (bunit, `BrowseTargetTests.cs`): options = enabled non-blank folders in order; the chosen one is selected, also when
  `LoraDownloadFolder` names a folder that is off (falls to the first enabled, as `DownloadFolders` decides); a change calls
  the store with that path; each tick saves its own flag and keeps the other; a failed save shows the sentence and the
  control goes back; the Models side lists model folders, marks `IsDefault` and has no ticks; no folder → sentence and "Open
  Settings"; nothing in the markup shows an example path; nothing is read in the static prerender.
- `CLAUDE.md` ("Browse Civitai" and "Settings: folders and keys"): the row, that it edits the same settings, that it has no
  preview on purpose.

## Task 4: a pasted link's model in SFW mode (D4, D5)

**Files:** `src/DiffusionNexus.Studio.Downloads/Civitai/Browse/BrowseVisibility.cs`,
`Components/Pages/BrowseCivitai/BrowseCard.cs`, `CivitaiCard.razor`, `BrowseCivitaiPage.razor`,
`Services/Downloads/DownloadPrompt.cs` (`DownloadAsk`), `Components/Downloads/DownloadDialog.razor`, `app.css`, tests in
`tests/DiffusionNexus.Studio.Downloads.Tests/Civitai/Browse/` and `tests/…Electron.Tests/Components/`.

- **Rule (`BrowseVisibility`):** a linked result is never hidden by the content mode. `IsShown` and `View` change together;
  `HiddenBySfw` counts only what is really hidden (0 for a link lookup). The summary comment "the content mode applies to a
  linked model too" and the tests that pin it change with it. Add
  `public static bool IsShownThoughNsfw(BrowseResult result, ContentMode mode) => result.IsLinked && result.IsNsfw && mode == ContentMode.Sfw;`
  (one place for the exception; the card and the page ask it).
- **Card (`CivitaiCard`):** new `[Parameter] bool ShownThoughNsfw`… or carry it on `BrowseCard` — choose the one that keeps
  `ShouldRender` right (a mode switch already renders the card). When it holds: the picture is `Offer.SafePictureUrl` when
  not null, shown sharp; otherwise `Offer.PictureUrl` with the class `bc-blur` on `.bc-pic`; an extra badge
  `<span class="chip nsfw">NSFW</span>` first in the badges. In NSFW mode nothing changes. Never `PictureUrl` without
  `bc-blur` in SFW mode: test exactly that.
- **CSS:** `.bc-pic.bc-blur img { filter: blur(28px) saturate(.7); transform: scale(1.25); }` (the box already clips);
  no hover or click that removes it. `.bc-card .chip.nsfw` in the look of the other chips (a muted red).
- **Tile ratio:** the page passes `AspectRatio`; for a blurred card it is the picture's own ratio (`PictureRatio`), for a
  safe picture `SafePictureRatio`, as today.
- **Line above the cards** (`BrowseCivitaiPage`, in the link notes, class `bc-link-nsfw`), when at least one visible card
  is shown though NSFW: "This model is marked NSFW on Civitai. It is shown because you pasted its link; in SFW mode its
  picture is a safe one or blurred." ("These models are…", "their pictures are…" for several.)
- **"Download {n}" from the selection:** the dialog of several filters its rows by the content mode
  (`DownloadDialog.SeveralRows`, `OnModeChanged`), which would list nothing. `DownloadAsk` gets
  `public bool ShowNsfw { get; init; }`; the page sets it when the search is a link lookup; with it the dialog of several
  neither leaves out nor unticks an NSFW row. A switch of the mode while it is open changes nothing for such an ask. The
  one-model dialog ("▾", double-click) already shows an NSFW model in SFW mode with the safe picture: test it stays so.
- **Tests:** rule: linked + NSFW + SFW → visible, `HiddenBySfw == 0`; not linked + NSFW + SFW → hidden and counted (as
  today); linked + NSFW + NSFW mode → as today. Page (bunit): a link lookup of an NSFW model in SFW mode shows one card
  with the "NSFW" badge, the line, the safe picture sharp when there is one, the blurred class when there is none, and no
  "hidden by SFW mode" line; switching to NSFW removes badge, line and blur; one click downloads it; select + "Download 1"
  opens the dialog with one tickable row and Download adds one request.
- `CLAUDE.md`: "The shell" (SFW hides, never blurs: the one exception, with the owner and the date 2026-12-21), "Browse
  Civitai" ("A link ignores the ticks, never the mode" becomes the new rule), "Downloads" (the dialog of several and
  `ShowNsfw`).

---

## Review focus (each must have a test)

1. An NSFW picture sharp in SFW mode through any path of Task 4 (safe picture null, mode switched while the card shows,
   the dialog's head, the dialog of several).
2. The row of Task 3 saving into the wrong list entry when the list holds one folder twice, or when the list changed
   between the read and the click (the edit decides against the file's list, by place and path).
3. A failed settings save leaving the select or a tick showing a value that was not saved.
4. The count of Task 2 disagreeing with the dialog's "Installed" rows for the same model.
5. A text search (not a link) in SFW mode showing an NSFW model because of the new rule.

## Out of scope

A free folder on the Browse page; recipes from a pasted picture link in SFW mode; the Downloads panel and the LoRA Viewer in
SFW mode; the dialog's "Do not sort" link; preview pictures of downloaded LoRAs (#51).

## Done means

- `dotnet build DiffusionNexus.Studio.slnx` : 0 warnings, 0 errors.
- `dotnet test DiffusionNexus.Studio.slnx --no-build` : all five projects green; report the five counts.
- `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` : green.
- Commits on the branch, one per task, message `feat: … (#63)`; nothing pushed.
