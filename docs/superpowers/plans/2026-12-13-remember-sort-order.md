# The LoRA Viewer Remembers Its Sort Order (#30) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task (the owner's rule for Opus sessions: inline; only the code review goes to a fresh subagent). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The LoRA Viewer opens with the sort order the user left it in; every change of the sort menu saves itself.

**Architecture:** One more independent key in the settings store (`loraViewerSort`). `LoraViewerPage` reads it in the one settings read it already does for the base-model filter, and writes it after the sort menu's bind.

**Tech Stack:** .NET 10, Blazor Server on Electron.NET, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-13-remember-sort-order-design.md`

## Global Constraints

- Issue #30, branch `feature/30-remember-sort-order`, **one PR**. Commit and push after each task with the `gh` account `Into-The-Latent`.
- After every task: `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings, then `dotnet test DiffusionNexus.Studio.slnx --no-build`, all green.
- No new package. Nothing from the owner's library in the repository.
- On screen: BenQ monitor only. Never close the owner's installed Studio. Restore `settings.json` byte for byte after a check that writes it.

## Review Focus

1. **The user leaves the page right after picking an order**, while the file is still being written. Expect: it is saved. Test in Task 2 (`Sort_ChangedJustBeforeLeaving_IsStillSaved`).
2. **The settings file is locked or broken.** Expect: the grid is sorted, nothing breaks, the file is left alone. Tests in Task 1 (`…never_replaces_an_unusable_file`) and Task 2 (`Sort_ASaveThatFails_StillSorts`).
3. **The first load finds no cards** (an import is about to start). Expect: the cards that arrive come in the saved order. Test in Task 2 (`SavedSort_AFirstLoadWithoutCards_AppliesWhenTheCardsArrive`).
4. **A value this build does not know** (a newer build, then back to Stable). Expect: Name A–Z, no reset notice. Test in Task 1.
5. **Two changes in quick succession.** Expect: the last one is in the file. The store's lock lets the saves through in the order they were asked for; checked in the real window in Task 3.

---

### Task 1: The settings store keeps the sort order

**Files:**
- Modify: `src/DiffusionNexus.Studio.Core/Settings/StudioSettings.cs` (record + interface)
- Modify: `src/DiffusionNexus.Studio.Core/Settings/JsonStudioSettingsStore.cs`
- Modify: `src/DiffusionNexus.Studio.Core/Library/LoraCardFilter.cs` (doc of `LoraSort`: the names are in the settings file, never rename one)
- Modify the fakes: `tests/…Core.Tests/Content/ContentModeServiceTests.cs`, `tests/…Core.Tests/Settings/UpdateChannelServiceTests.cs`, `tests/…Electron.Tests/Support/FakeStudioSettingsStore.cs`
- Test: `tests/DiffusionNexus.Studio.Core.Tests/Settings/JsonStudioSettingsStoreTests.cs`

**Interfaces:**
- Produces: `StudioSettings.LoraViewerSort` (`LoraSort`, last parameter, default `LoraSort.NameAsc`); `Task IStudioSettingsStore.SaveLoraViewerSortAsync(LoraSort sort, CancellationToken ct = default)`.
- Produces in `FakeStudioSettingsStore`: `List<LoraSort> SavedSorts`; the save honours `SaveError` and `SaveGate` as the base-model save does.

- [ ] **Step 1: Write the failing store tests**
  - `LoraViewerSort_round_trips(LoraSort sort)` for all three values: the loaded value equals it, and the file's `loraViewerSort` is `sort.ToString()`.
  - `LoraViewerSort_missing_loads_name_order`: file `{"channel":"Preview"}` → `NameAsc`, `WasReset` false.
  - `LoraViewerSort_unusable_loads_name_order_without_reset(string value)` for `"Nope"`, `"recentlyadded"`, `"1"` (texts), `1`, `null`, `{}`, `[]` → `NameAsc`, channel still `Preview`, `WasReset` false.
  - `SaveLoraViewerSort_keeps_every_other_key_as_it_was`: channel `Nope`, `loraViewerBaseModels` `["Pony"]`, `futureKey` `{"a":[1,2]}` are unchanged.
  - `SaveLoraViewerSort_never_replaces_an_unusable_file(string content)`, the same three contents as the base-model test: `InvalidDataException`, file unchanged.
- [ ] **Step 2: Run** `dotnet build` — expected: fails, `SaveLoraViewerSortAsync` does not exist.
- [ ] **Step 3: Implement** with `ReadEnum(…, missing: NameAsc, unusable: NameAsc)` and `SaveKeyAsync(…, replaceUnusableFile: false, ct)`; update the fakes (the channel service's fake throws, as for its other saves).
- [ ] **Step 4: Run** the Core tests — expected: all pass.
- [ ] **Step 5: Commit** `feat: the settings file keeps the LoRA Viewer's sort order (#30)` and push.

### Task 2: The LoRA Viewer reads and saves it

**Files:**
- Modify: `src/DiffusionNexus.Studio.Electron/Components/Pages/LoraViewer/LoraViewerPage.razor`
- Modify: `CLAUDE.md` (the settings bullet: what saves itself, what has a button)
- Test: `tests/DiffusionNexus.Studio.Electron.Tests/Components/LoraViewer/LoraViewerPageTests.cs`

**Interfaces:**
- Consumes: Task 1's `LoraViewerSort`, `SaveLoraViewerSortAsync`, `SavedSorts`, `SaveGate`, `SaveError`.

- [ ] **Step 1: Write the failing page tests**, with cards whose name order differs from their added order:
  - `SavedSort_TheViewerOpensWithIt_AndNoRenderShowsNameOrderFirst`: `LoadGate` held → no tile; released → the added order, the menu's value is `RecentlyAdded`, one settings read, nothing saved.
  - `Sort_AChange_IsSavedByItself_AndTheNextVisitOpensWithIt`: one entry in `SavedSorts`; after `DisposeComponentsAsync` a new page shows that order.
  - `Sort_ChangedJustBeforeLeaving_IsStillSaved`: `SaveGate` held, change, dispose the page, release → `SavedSorts` has the order.
  - `Sort_ASaveThatFails_StillSorts`: `SaveError` set → the tiles are in the new order and no error text is in the markup.
  - `SavedSort_AFirstLoadWithoutCards_AppliesWhenTheCardsArrive`.
  - `SaveFilter_LeavesTheSavedSortAlone`: saving the filter adds nothing to `SavedSorts` and `Settings.LoraViewerSort` stays.
- [ ] **Step 2: Run** them — expected: fail (name order, nothing saved).
- [ ] **Step 3: Implement.** The one settings read also sets `_sort` (rename `ReadSavedFilterAsync` to `ReadSavedViewAsync`). The menu gets `@bind:after`; the save passes **no** page token, because the page's token is cancelled on leaving, and swallows every failure.
- [ ] **Step 4: Run** build and the whole test suite — expected: 0 warnings, all pass.
- [ ] **Step 5: Commit** `feat: the LoRA Viewer opens with the sort order it was left in (#30)` and push.

### Task 3: Check in the real app, review, PR

- [ ] **Step 1:** Back up `settings.json`. Run the app and check: pick "Recently added" → file has `loraViewerSort`; leave the page and return; restart the app; two quick changes end with the last one in the file. Restore `settings.json` and compare the bytes.
- [ ] **Step 2:** Open the PR into `main` (`Closes #30`), CI green.
- [ ] **Step 3:** Review rounds by a fresh Opus subagent at high effort on the diff, the spec and this plan; fix, and review again until no major finding is left.
