# DiffusionNexus Studio, slice 3: one SFW / NSFW switch for the whole app

Date: 2026-12-07. Status: draft, for the owner's approval.

## Intent

**The old app's problem.** It grew a separate "Show NSFW" toggle in almost every module. The owner's
draft for fixing that there (`Little-God1983/DiffusionNexus#629`, inventory of 2026-10-12) lists:
- four module toggles with three different defaults and two different rules for what is remembered;
- one global setting that no module reads any more;
- the gallery pitfall: a hidden filter that silently dropped thousands of images.

Building one switch into that app now would have led to more inconsistencies.

**What this slice does.** Studio has no real modules yet, so the switch is built **before** them: one
app-wide mode that every module, now and later, must follow.

- Owner decisions, 2026-12-07:
  - **one switch, no per-module overrides**;
  - SFW / NSFW comes **before** the shared selection model (slice 4).
- Slice 4 will rely on one rule from this slice: **what SFW mode hides is never shown, selected, sent
  or opened.**

## Goals

- **One switch:** one mode, SFW or NSFW, for the whole app, switched in the header from every page.
- **Start setting:** the mode the app starts in is a setting.
- **One rule:** every list, search result and viewer in Studio decides "visible or not" through one
  shared rule. A module never has its own NSFW toggle.
- **Nothing hidden silently:** wherever SFW mode hides items, the page says how many, e.g.
  "3 hidden by SFW mode".
- **Proof on today's pages:** the mock dataset pages and the search follow the mode.

## Non-goals (this slice)

- **No per-module toggles or overrides.** That is the owner's decision; slice 4 and every later module
  inherit it.
- **No blur mode.** SFW hides; see "Approaches".
- **No PIN or confirmation** to leave SFW mode (my call: a desktop app on the owner's own PC; it can
  come later if someone asks).
- **No content rating of real files** (Civitai levels, image tagger, user ratings). Those come with the
  modules that own the files. This slice fixes only the rule they must follow (see "What NSFW means").
- **No real Settings page.** The start setting lives in the switch's own menu (see below).
- **No app log entry.** Studio has no app log yet; the switch gets one when the log arrives.

## Anti-goals (a failure even if it technically works)

- **Something NSFW visible in SFW mode.** This covers lists, search results, the version menu, a
  viewer's ← →, and a deep link such as `/datasets/x` typed or reached through Back.
- **Items disappearing without a trace.** A page that hides items says so and gives the count.
- **A second switch.** A module-level "Show NSFW" or "Hide NSFW" control, of any kind.
- **Starting in NSFW mode by surprise.** A fresh install, or a settings file that cannot be read,
  starts in SFW.
- **Losing the user's place.** Switching modes keeps the user on the same page wherever that page is
  still allowed; it never resets their dataset or step.

## Approaches considered

- **A. One mode service plus one shared visibility rule (picked, my recommendation).**
  - A Core service holds the mode, raises a change event and saves it.
  - One small helper, used by every list, answers "visible?" and "how many hidden?".
  - Pages ask the helper; they never compare flags themselves.
- **B. The mode as a cascading Blazor value that each component interprets.** Less code now, but every
  module would write its own "is this hidden" logic again, which is the old app's problem. Ruled out.
- **C. Per-module toggles kept in sync with a global switch** (the #629 draft). Ruled out by the owner:
  no overrides.
- **Hide or blur in SFW mode.**
  - **Hide (picked, my recommendation):** it fits the slice 4 rule "hidden = not selectable", and it
    needs no new rendering.
  - **Blur (not picked):** friendlier for screen sharing, but a blurred item is still in the list, so
    it could be selected and sent without being seen.
  - **What answers #629's gallery pitfall:** the "N hidden by SFW mode" note, not blurring.

## Decided

### The mode and the rule

- `ContentMode` (Core): `Sfw`, `Nsfw`.
- `IContentModeService` (Core, singleton):
  - `ContentMode Mode { get; }` and `event Action? Changed`;
  - `Task LoadAsync(ct)`: reads once, like `ShellSettings`;
  - `Task SetModeAsync(ContentMode mode, ct)`: takes effect at once, then saves. A failed save is
    ignored: the mode still applies for this run;
  - `StartMode StartMode { get; }` and `Task SetStartModeAsync(StartMode, ct)`.
- `StartMode`: `Sfw`, `Nsfw`, `AsLeft`.
  - **Default `AsLeft`** (my call).
  - **The very first start is SFW**, because there is no "left" mode yet.
- `ContentRules` (Core, static) is the one rule:
  - `bool IsVisible(bool isNsfw, ContentMode mode)`, which is `mode == Nsfw || !isNsfw`;
  - `VisibleSet<T> Filter<T>(IEnumerable<T> items, Func<T, bool> isNsfw, ContentMode mode)`, returning
    the visible items plus `HiddenCount`.

  Every list in Studio filters through it. **A module decides only what `isNsfw` is for its items,
  never what to do with it.**

### What NSFW means (the rule future modules follow)

This slice only writes the rule down; its first real use is in the modules that bring real content.

- **Mock dataset versions:** carry their own NSFW flag. A dataset is visible in SFW mode when at least
  one of its versions is SFW.
- **Civitai images and models** (when they arrive), as decided by the owner for the old app on
  2026-10-23 (#631):
  - PG and PG-13 count as safe;
  - R, X, XXX and Blocked count as NSFW;
  - an **unrated Civitai** item is NSFW;
  - an **unrated local or user** item is safe;
  - a rating the user set replaces Civitai's.
- **Gallery images rated by the tagger** (when they arrive): the module decides which tagger ratings
  count as NSFW. The "N hidden by SFW mode" note makes a too-strict choice visible instead of silent.
- **Derived content inherits the flag** (my call): a copy, a new dataset version made from another,
  or an image sent on from an NSFW item starts out NSFW. The user can clear the mark afterwards.
  Without this rule, "+ New version from V1" (V1 NSFW) would create an unmarked V4 with V1's
  pictures, which SFW mode would then show.

### Saving

- **Settings file keys:** two new keys, `contentMode` (`"Sfw"`/`"Nsfw"`, the mode it was left in) and
  `startMode` (`"Sfw"`/`"Nsfw"`/`"AsLeft"`).
- **Store methods:** `SaveContentModeAsync` and `SaveStartModeAsync`, each writing only its own key,
  as the channel and the sidebar do.
  - Like the sidebar save, neither may replace an unusable file. Only a channel save may.
- **Loading:**
  - a missing `startMode` loads as `AsLeft`; a `startMode` that is there but unusable loads as `Sfw`
    (changed in review: an unreadable start setting must never start NSFW by surprise);
  - only exact names count (`"1"` or `"Sfw, Nsfw"` are unusable);
  - a missing or invalid `contentMode` loads as `Sfw`;
  - neither counts as a reset.
- **The mode at start:**

  | `startMode` | Mode at start |
  |---|---|
  | `Sfw` | SFW |
  | `Nsfw` | NSFW |
  | `AsLeft` | the saved `contentMode`, or SFW when there is none |

### The switch

- **Where:** in the header, left of the search box, on every page.
- **What it is:** a pill showing the current mode: "SFW" (teal outline) or "NSFW" (red outline,
  `#c94a4a`), so the mode is obvious at a glance.
- **A click on the pill** opens a small menu:
  - **SFW** and **NSFW**: the current one ticked. Picking one switches.
  - **When Studio starts:** SFW · NSFW · As I left it, with the current one ticked.
- **Keyboard:** **Ctrl+Shift+N** toggles the mode (my call; N for NSFW, and not taken in Chromium or
  Electron). It works on every page through `shell.js`, next to Ctrl K.
- **Tooltip:** "SFW hides NSFW content everywhere in Studio".

### What follows the mode in this slice

- **Dataset list:**
  - shows datasets with at least one visible version;
  - card counts use the visible versions, and a card that lost versions says so in its meta line
    ("2 versions · 1 hidden"), so a version does not vanish without a trace (my call);
  - "N datasets hidden by SFW mode" under the cards when whole datasets are hidden.
- **Dataset page:**
  - The version menu lists visible versions only, with "N versions hidden by SFW mode" under them
    when N > 0.
  - The page opens on the highest visible version.
  - **The open version becomes hidden** (the user switches to SFW, or marks the open version NSFW
    while in SFW): the page moves to the highest visible version and shows "V1 is hidden by SFW mode".
  - **No visible version left** (also reached by a deep link or Back): the page shows "This dataset
    is hidden by SFW mode", with "Back to datasets" and a "Switch to NSFW" button.
    - The button is the same switch, not a separate control.
- **Search** (my call: filtered centrally, so every future search source follows the mode without
  its own code):
  - `SearchEntry` gets `IsNsfw` (default `false`). A source marks its entries; a mock dataset with no
    visible version is `IsNsfw = true`. Pages are never NSFW.
  - `SearchIndex.Find` filters through `ContentRules` before taking the first results and returns
    the hidden count with the results.
  - The palette shows "N hidden by SFW mode" under the results when N > 0. For "No results", it
    still says how many were hidden.
- **Mock data:**
  - a fourth sample dataset whose only version is NSFW, so SFW mode visibly hides a whole dataset;
  - `AddVersion` copies the NSFW flag of the version it copies (the rule under "What NSFW means").
- **Train step:** unchanged. It shows the open version's NSFW flag.

### Tests

- **Core:**
  - `ContentRules` truth table and `HiddenCount`;
  - the start table above;
  - save and load of both keys;
  - invalid values;
  - a sidebar or channel save keeps both keys;
  - a mode save never replaces an unusable file.
- **bunit:**
  - **header:** the pill shows the mode and switches; the menu ticks; the start setting saves;
  - **dataset list:** hides the NSFW-only dataset and shows the hidden note;
  - **version menu:** hides V1;
  - **the open version becoming hidden** moves the page and shows the note;
  - **deep link** to a hidden dataset shows the hidden page and its "Switch to NSFW" button;
  - **search:** hides the NSFW-only dataset in SFW (with the hidden note) and finds it in NSFW;
  - **new version:** a version made from an NSFW version is NSFW;
  - **dataset card:** a card that lost versions in SFW mode says how many.
- **On screen** (BenQ, own window only): the pill in both modes and its menu, the dataset list in both
  modes, and a hidden dataset page. Screenshots go to the owner.

### Delivery

- One issue in `Into-The-Latent/DiffusionNexus.Studio` ("One SFW / NSFW switch for the whole app") and
  one PR from `feature/sfw-nsfw-switch` into `main`.
- Up to three review rounds.
- No new packages.
- `CLAUDE.md` gets the rule: **every list filters through `ContentRules`, and no module adds its own
  NSFW toggle.**

## Left to the builder

- The pill's exact look within the colours above, and the menu's layout.
- The wording of the notes, in plain language, as long as they give the count.
- The name and content of the fourth sample dataset (a neutral name).
