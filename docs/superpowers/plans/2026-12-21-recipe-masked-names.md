# Recipe page in SFW mode: NSFW names are masked until opened (#69) — Implementation Plan

**Goal:** On the recipe page in SFW mode the names of NSFW models in "LoRAs and models used" are masked as the Downloads
panel masks them (#65: "Mi… NSFW"), until the user opens them with one click.

**Issue:** #69 (milestone "Downloads: LoRAs and models"). One issue, one pull request, branch
`feature/69-recipe-masked-names`. Follow-up of #65 and #66; the owner on 2026-12-21: "yes mask the names in the recipe too".

**Design it extends:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md` (add a section "#69: masked names
on the recipe page (2026-12-21)" with the decisions below) and the repo's `CLAUDE.md` ("The shell", "Recipes"). Correct
every sentence of `CLAUDE.md` this plan makes untrue. Editing both is part of the task.

## Global constraints

- Build with 0 warnings; all tests green; licence gate green. FluentAssertions 7.2.2, never 8.x. No new package, no new
  JavaScript, no new setting.
- Tests first for every rule (see it fail, then make it pass). Every bunit wait gets the 10 s patience.
- `app.css` has no compiler: after editing it, check that the braces balance.
- **No free text of a masked row** (the rule #65 ended with): a masked row shows only what the plan lists; no text is
  cleaned of names by replacing.
- Match the code around each change. Never the owner's data.

## Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | The mask is `NsfwMask` (Core, #65): `NsfwMask.Name(name)` and the "NSFW" badge. | One mask in the app. |
| D2 | **Which rows are masked** in SFW mode while the names are closed: (a) every row of an NSFW model (`Row.IsNsfw`), in every recipe; (b) in a guarded recipe (the picture NSFW or unrated, `Guarded` of #66) also every row without a rating of its own: an unlinked LoRA, a resource that failed to load. (A version the model's page does not list has its model loaded and follows (a): corrected in review round 1.) A row of a model Civitai rates safe is never masked. | (a) the owner's order. (b) those names come from the NSFW picture's own data and nobody rated them; in the library an unrated card is hidden too. |
| D3 | **What a masked row shows:** the masked name and the badge; its `title` the masked name; the checkbox's `aria-label` "Download this LoRA"; the meta line without the version's name and without a file name: "{base model} · {size}" for a linked row, nothing for an unlinked one; the type chip, the weight, the state chips, "Checking your library", the fixed notes (`UnlinkedNote`, `NotListedNote`, `CivitaiOffers.NotDownloadedYetText`); every button. Its picture is the safe one or none, as #66. | #65's rule: nothing else names it. |
| D4 | A masked row whose `Note` is a load error (free text from Civitai's answer or the client, `resource.LoadError`) shows the fixed words "Could not be loaded" in its place, with "Try again" when the row can retry. | No free text. |
| D5 | **The settings' "Checkpoint" and "VAE"** show `NsfwMask.Name(value)` (no badge) while at least one row is masked; "unknown" stays "unknown". | They repeat a model's or a file's name; the page cannot tell which row a field's text belongs to. |
| D6 | **Opening:** a button "Show the names" (`class="b rc-show-names"`) above the list, there only while something is masked. A click opens the names (`_namesOpen`). "Show the prompt" (#66) opens the names too. "Show the names" does not open the prompt. | The owner was offered: "readable after the Show the prompt click you already make". A prompt is more explicit than a name, so the smaller click never opens it. |
| D7 | `_namesOpen` goes back to false where `_promptOpen` does: another picture, and every switch of the content mode. | As #66. |
| D8 | **Texts of the page that can name a masked row** while the names are closed: the refusal line under the rows (`_refusal`: the offers' "already installed" sentences, an exception's message) is replaced by the fixed sentence "Some of them could not be added. Show the names to read why." when at least one row is masked; with no masked row it is shown as today. The notice after "Download the missing" already holds only a number. | No free text beside a masked row. |
| D9 | Ticks, the foot's count and size, "Download the missing", a row's "Download…", `WaitButton` and "Open on Civitai" act on a masked row as on any other. The download dialog names the model (after the user's click): not changed. | #66's rule: the list is complete and usable. |
| D10 | NSFW mode: nothing changes. The Recipes page (`/recipes`) is not touched. | |

## Task 1: the row

**Files:** `src/DiffusionNexus.Studio.Electron/Components/Pages/Recipes/RecipeRow.cs`, `RecipeResourceRow.razor`, tests in
`tests/DiffusionNexus.Studio.Electron.Tests/Components/Recipes/`.

- `RecipeRow` gets what a masked row needs as its own values, made where `Meta` is made (never by parsing `Meta`):
  `string MaskedMeta` ("{base model} · {size}", parts left out when unknown; empty for an unlinked row), and
  `bool HasFixedNote` (the note is one of Studio's fixed texts: `UnlinkedNote`, `NotListedNote`, the "not downloaded yet"
  text) so the row can tell a fixed note from a load error without comparing strings in the component. `bool HasOwnRating`
  (a linked row whose model was loaded: `model is not null`) for D2(b).
- `RecipeResourceRow` gets `[Parameter] bool Masked` (the page decides, D2). Masked: `.nm` is `NsfwMask.Name(Row.Name)`
  with `title` the same; the badge `chip nsfw` (shown for every masked row, also an unrated one of a guarded recipe: it is
  masked because of NSFW content); `.mm` is `Row.MaskedMeta` (the element left out when empty); the checkbox's
  `aria-label` "Download this LoRA"; the note per D4 (`const string CouldNotBeLoaded = "Could not be loaded"` in
  `RecipeRows`). Not masked: exactly today's markup (#66's badge for an NSFW row in SFW mode stays as it is when the names
  are open).
- Tests (bunit, the row alone): a masked linked NSFW LoRA: the whole markup holds neither the name, the version's name
  nor a file name (case ignored); it holds the masked name, the badge, the base model, the size, the weight, the state
  chip; the tick works. A masked unlinked row: no name, no file name, "not linked on Civitai". A masked row with a load
  error: "Could not be loaded" and "Try again", never the error's text. Not masked: today's markup (regression, in SFW and
  NSFW mode).

## Task 2: the page

**Files:** `RecipePage.razor`, `wwwroot/app.css`, the page's tests (`RecipePageTests.cs`).

- `_namesOpen`, reset with `_promptOpen` (another picture, `OnModeChanged`); `OpenPrompt` sets both; `OpenNames` sets
  `_namesOpen` only.
- One method decides D2 for a row: `IsMasked(row)` = SFW mode, names closed, and (`row.IsNsfw` or (`Guarded` and
  `!row.HasOwnRating`)). The page passes it to each row and uses it for D5, D6 and D8 (`AnyMasked`).
- The button "Show the names" in the list's head (beside the "LoRAs and models used" heading), only while `AnyMasked`.
- D5: the "Checkpoint" and "VAE" fields through one helper; the masked value has the `title` of the masked value too.
- D8: the refusal line.
- CSS: the button's place in the head; nothing else new (the badge's rule `.res .chip.nsfw` exists).
- Tests (bunit, the page; fakes as the existing #66 tests use):
  - SFW, a safe picture's recipe with one safe and one NSFW LoRA: the NSFW row masked, the safe one named; "Show the
    names" is there; the page's whole markup holds neither the NSFW model's name nor its version's name; the foot counts
    both; "Download the missing" hands two requests to the queue.
  - Click "Show the names": the name is shown with the badge (as #66), the button is gone, the prompt of a guarded recipe
    stays closed.
  - A guarded recipe: NSFW rows and an unlinked row masked, a safe model's row named; "Checkpoint" and "VAE" masked;
    "Show the prompt" opens prompts and names and both buttons go.
  - No masked row (all safe, or NSFW mode): no "Show the names" button, the fields as they are.
  - A switch to NSFW shows everything and back in SFW the names are closed again, also when they were open before;
    another picture in the same page instance closes them.
  - The refusal line with a masked row is the fixed sentence and holds no name; without a masked row it is the real text.
  - NSFW mode: markup unchanged (regression).

## Task 3: the rules text

`CLAUDE.md`: "The shell" (the exception "A recipe's LoRAs and models used": listed, and masked until opened; `NsfwMask` is
now used by two places, the panel and the recipe page, so the sentence "No other page masks" changes), "Recipes" (the
rows' bullet of #66). The design doc's new section with D1 to D10.

## Review focus (each must have a test)

1. The name, the version's name or a file name of a masked row anywhere in the page's markup while the names are closed
   (a `title`, an `aria-label`, the meta line, a note, the refusal line, the settings' fields).
2. A row masked that must not be (a safe model's), or not masked that must be (an unlinked row in a guarded recipe).
3. The names staying open in SFW mode after NSFW → SFW or after another picture; "Show the names" opening the prompt.
4. A tick, a count or a download that differs for a masked row.
5. NSFW mode's markup, or an unmasked row's markup, changed by accident.

## Out of scope

The Recipes page; the download dialog; Browse Civitai's cards; the Downloads panel; the notices' wording beyond D8; masking
the creator's name or the picture's size.

## Done means

- `dotnet build DiffusionNexus.Studio.slnx`: 0 warnings, 0 errors.
- `dotnet test DiffusionNexus.Studio.slnx --no-build`: all five projects green, twice in a row; report the counts.
- `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`: green.
- Commits on the branch, one per task, `feat: … (#69)`; nothing pushed.
