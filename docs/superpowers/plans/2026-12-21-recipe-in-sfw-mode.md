# Recipe of an NSFW picture in SFW mode (#66) — Implementation Plan

**Goal:** In SFW mode the recipe page of a picture rated NSFW (or not rated) no longer withholds the recipe. It shows it
with the picture blurred and the prompt behind a click; the list "LoRAs and models used" is complete in every recipe.

**Issue:** #66 (milestone "Downloads: LoRAs and models"). One issue, one pull request, branch
`feature/66-recipe-in-sfw-mode`. Follow-up of #63.

**Design it extends:** `docs/superpowers/specs/2026-12-18-downloads-milestone-design.md` (add a section "#66: the recipe of
an NSFW picture in SFW mode (2026-12-21)" with the decisions below) and the repo's `CLAUDE.md` ("The shell", "Recipes").
Correct every sentence of `CLAUDE.md` this plan makes untrue. Editing both is part of the task.

## Why

`RecipePage.razor` shows one sentence for such a picture in SFW mode ("This picture is rated X. In SFW mode Studio does not
show its recipe."). The user pasted that picture's link and gets nothing. The owner on 2026-12-21, on #63: "The user
should be in control of the app, not the other way around… show a warning or something, or blur the image, but definitely
show it"; asked about the recipe he chose: the picture blurred, the settings and models listed, the prompt behind a
"Show the prompt" button, so nothing explicit is on screen until he clicks.

## Global constraints

- Build with 0 warnings; all tests green; licence gate green. FluentAssertions 7.2.2, never 8.x. No new package, no new
  JavaScript (the one allowed inline handler is the `onerror` class swap), no new setting.
- Tests first for every rule (see it fail, then make it pass). Every bunit wait gets the 10 s patience the neighbouring
  tests pass.
- `app.css` has no compiler: after editing it, check that the braces balance.
- Match the code around each change. Never the owner's data: tests use temp folders and fakes only.

## Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | In SFW mode a recipe whose picture is not safe (`!recipe.IsSafe`: NSFW or unrated) is **shown, guarded**: picture blurred, prompts closed, a line saying why. The "withheld" sentence is gone. | Owner's choice. |
| D2 | The picture is blurred by CSS beyond recognition and can never be sharp in SFW mode: not draggable (`draggable="false"`, `-webkit-user-drag: none`, `user-select: none`), no click, hover or viewer that shows it. | #63's rule and its review round 2 (a drag picture is the sharp bitmap). |
| D3 | The prompt and the negative prompt are closed behind ONE button "Show the prompt". A click opens both. They close again when the page shows another picture, and on every switch of the content mode. | Owner's choice; "until you ask". A switch to NSFW and back must not leave an explicit text open in SFW mode. |
| D4 | "Copy" works while a prompt is closed (it copies the real text). | A prompt can be used without ever being on screen (recording). Copy shows nothing. |
| D5 | Everything else is shown as in NSFW mode: the settings (also Checkpoint and VAE), creator, rating, size, source note, "Open on Civitai", the star, the notices. | Owner's choice: "the settings and models listed". |
| D6 | The rows "LoRAs and models used" are complete in SFW mode, in every recipe (also a safe picture's): an NSFW model's row is listed with an "NSFW" badge, its safe picture or none, and can be ticked and downloaded. "N hidden by SFW mode" under the rows is gone. | The recipe is what the user asked for by link; "Download the missing" must download all that is missing. One rule for both kinds of recipe. Replaces #48's review-round-1 rule. |
| D7 | The Recipes page (`/recipes`, History and Kept) is unchanged: SFW mode hides an NSFW recipe there and counts it. | A list, not an item asked for by name. |
| D8 | NSFW mode: nothing changes. | |

## Task 1: the guarded recipe

**Files:** `src/DiffusionNexus.Studio.Electron/Components/Pages/Recipes/RecipePage.razor`, `wwwroot/app.css`, tests in
`tests/DiffusionNexus.Studio.Electron.Tests/Components/` (the recipe page's test file; find it).

- `Guarded` = `ContentModes.Mode == ContentMode.Sfw && !recipe.IsSafe` (one property; the markup asks only it).
- The `else if (… Sfw && !recipe.IsSafe)` branch with `rc-withheld` goes; the full page renders. `WithheldText` becomes the
  guard line, first on the page above the notices, class `rc-guarded`, `role="status"`:
  - rated: "This picture is rated {recipe.RatingLabel}. In SFW mode its picture is blurred and its prompt is closed until
    you open it."
  - not rated: "This picture is not rated. In SFW mode its picture is blurred and its prompt is closed until you open it."
  - a video post or a recipe without a picture file: the same sentence without the picture part ("… In SFW mode its prompt
    is closed until you open it."). Decide by what the page really shows.
- **Picture:** `.rc-pic` gets the class `rc-blur` when guarded; the `<img>` always carries `draggable="false"`. The element
  is keyed so that a mode switch makes a new one (`@key` of the address and the blur state, as `CivitaiCard` does since
  #63). CSS: `.rc-pic.rc-blur img { filter: blur(48px) saturate(.7); transform: scale(1.2); }` (the box already clips:
  `overflow: hidden`; the picture here is several hundred pixels wide, so the blur is stronger than a card's 28 px), and
  `.rc-pic img { -webkit-user-drag: none; user-select: none; }`. No rule may undo the filter on hover or focus. Check that
  nothing else on the page paints the picture (a background image, a link to the original, a viewer on click); if
  something does, a guarded page must not offer it.
- **Prompts:** when guarded and not opened, each of the two prompt fields shows, in place of its text, the quiet words
  "Closed in SFW mode" (class `rc-closed`), keeps its "Copy" button (D4) and has no "Show all". Above the two fields one
  button `class="b rc-show-prompt"` "Show the prompt". After the click (`_promptOpen = true`) the fields are as in NSFW
  mode. `_promptOpen` goes back to false when another picture loads (`ImageId` changes / the page's reset) and in
  `OnModeChanged`. A field whose value is "unknown" / "none given" / the zeroed-negative note has nothing to close and
  shows that word as always; with nothing to close in either field there is no button.
- Tests (bunit; a fake recipe with a known prompt, negative prompt, checkpoint and one LoRA):
  - SFW + NSFW picture: the guard line with the rating; `.rc-pic.rc-blur`; the img `draggable="false"`; the markup does
    NOT contain the prompt or the negative prompt text anywhere (assert on the page's whole markup); the settings, the
    creator and the rows are there; "Show the prompt" exists.
  - Click "Show the prompt": both texts are in the markup; the button is gone.
  - Copy while closed puts the real prompt on the fake clipboard, and the markup still does not contain it.
  - Switch to NSFW: no blur class, no guard line, prompts shown, no button. Switch back to SFW: blurred, and closed again
    even if it was opened before.
  - Navigating the same page instance to another guarded picture closes the prompt again.
  - SFW + unrated: the "not rated" sentence, guarded.
  - SFW + safe picture: no guard line, no blur, prompts open (unchanged).
  - A video post / no picture file: the sentence without the picture part.
  - NSFW mode: markup unchanged (regression).

## Task 2: the complete rows

**Files:** `RecipePage.razor` (`Rebuild`, `_hiddenRows`, the `rc-hidden` line), `RecipeResourceRow.razor`, `RecipeRow.cs`
(only if the row needs a flag it does not have), `app.css`, tests.

- `Rebuild` no longer filters by the content mode: `_rows` is every row; `_hiddenRows` and the "hidden by SFW mode" line
  go. A row's picture is already the safe one or none in SFW mode (`RecipeRows.Of(…, mode)`): keep that, and pin it with a
  test (an NSFW model with only an NSFW picture has no background image in SFW mode).
- `RecipeResourceRow`: `[Parameter] bool SafeOnly` from the page (SFW mode); a row with `Row.IsNsfw` in SFW mode shows a
  badge `<span class="chip nsfw">NSFW</span>` after the type chip. Its tick, state, "Download…", `WaitButton`, "Open" work
  as for any row. If the row has its own render check, the mode is part of it.
- The counts follow: the foot ("{n} LoRAs · size"), "Download the missing" and its label count the NSFW rows that are
  ticked; ticking, `TickedRows` and `DownloadMissingAsync` must not still skip them (read every place that used the
  filtered list).
- CSS: `.res .chip.nsfw` in the look of `.bc-card .chip.nsfw`.
- Tests: SFW mode, a recipe (safe picture) with one safe and one NSFW LoRA, both missing: both rows listed, the NSFW one
  with the badge and without an NSFW picture, both ticked by default as the page ticks missing LoRAs, the foot counts 2,
  "Download the missing" hands two requests to the queue; no "hidden by SFW mode" text. The same for a guarded recipe.
  NSFW mode: no badge, markup unchanged.

## Task 3: the rules text

`CLAUDE.md`: "The shell" (the exceptions to "SFW hides, never blurs": add this one; owner, 2026-12-21), "Recipes" (the two
bullets "SFW mode and an NSFW (or unrated) picture" and "SFW mode and an NSFW model in a safe picture's recipe" are
rewritten to the new rules). The design doc's new section with D1 to D8. If `main` meanwhile holds a second exception for
the Downloads panel (#65, built in parallel), do not try to match it: this branch only states its own.

## Review focus (each must have a test)

1. The prompt or negative prompt text anywhere in a guarded page's markup before the click (also in a `title`, an
   `aria-label`, a "Show all" remainder, a notice).
2. The picture sharp in SFW mode by any path: missing blur class, a second element with the picture, a viewer, a drag, an
   element reused across a mode switch.
3. The prompt staying open in SFW mode after NSFW → SFW, or after going to another picture.
4. A count that disagrees with the rows after D6 (the foot, the button's number, what is handed to the queue).
5. NSFW mode's markup changed by accident; a safe picture's recipe changed apart from D6.

## Out of scope

The Recipes page (`/recipes`), its cards and its "hidden by SFW mode" notes; the Downloads panel (#65); Browse Civitai; the
search box's row "Open its recipe"; a "Show the picture" button; masking names.

## Done means

- `dotnet build DiffusionNexus.Studio.slnx`: 0 warnings, 0 errors.
- `dotnet test DiffusionNexus.Studio.slnx --no-build`: all five projects green, twice in a row; report the counts.
- `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check`: green.
- Commits on the branch, one per task, `feat: … (#66)`; nothing pushed.
