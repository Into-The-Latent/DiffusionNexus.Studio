# One search box for the whole app (#29) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task (the owner's rule for Opus sessions: inline, no subagents; only the final code review goes to a fresh subagent). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One search box in Studio's header narrows the page it is on and lists matching pages, datasets and LoRAs from everywhere; the LoRA Viewer's own box and the Ctrl K panel go.

**Architecture:** A singleton `LoraCardList` holds the LoRA cards for both the LoRA Viewer and the search. `SearchIndex` answers in groups, one per `ISearchSource`. A per-window `PageSearch` connects the header's `AppSearchBox` with the page that can be narrowed.

**Tech Stack:** .NET 10, Blazor Server on Electron.NET 0.7.0, xUnit 2.9.3, bunit 2.15.2, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-13-one-search-box-design.md` (approved 2026-12-13). Read it first; it fixes all copy and the key table. This plan does not repeat its reasons.

## Global Constraints

- Issue #29, branch `feature/29-one-search-box`, **one PR**. Commit and push after each task. `gh` and push account: `Into-The-Latent` (`gh auth switch --user Into-The-Latent`).
- After every task: `dotnet build DiffusionNexus.Studio.slnx` with **0 warnings**, then `dotnet test DiffusionNexus.Studio.slnx --no-build`, all green.
- No new package. FluentAssertions stays 7.2.2.
- `wwwroot/shell.js` stays the only JavaScript file. Shell CSS stays in `wwwroot/app.css`.
- No database context outside `DiffusionNexus.Studio.Data`. The content mode is applied only through `ContentRules`.
- Library pages make no library call in the static prerender (`RendererInfo.IsInteractive`).
- Numbers on screen through `LibraryText.Number` / `LibraryText.Count`. Straight quotes in the copy.
- Nothing from the owner's library (names, pictures, paths) in the repository, tests included. The mockup under `.superpowers/` stays uncommitted.
- On screen: BenQ monitor only (`BNQ7F05`). Never close the owner's installed Studio; a second instance quits at once, so ask the owner to close it.
- Long scripts go into a file; Read before Edit/Write.

## Review Focus

1. **A LoRA read that fails once** (database locked during an import). Expect: the list says "LoRAs cannot be searched: …", and the next focus or batch recovers. Tests in Tasks 1 and 3 (`AFailedRead_IsRetried…`, `Loras_AFailedRead_SaysWhy`).
2. **Text typed, then a sidebar click within the 200 ms wait.** Expect: the new page is not narrowed by the old text. Test in Task 4 (`TypingThenLeaving_WithinTheWait_NarrowsNothing`).
3. **A LoRA picked in the list that is gone or hidden by SFW when its page takes it.** Expect: nothing selected, no note, its name nowhere. Test in Task 6 (`APick_OfACardThatIsGoneOrHidden_IsDropped`).
4. **Odd text:** only spaces, quotes, `<b>`, `[krea`. Expect: spaces are an empty search; the rest is shown as typed and matched literally. Test in Task 4 (`OddText_IsShownAndMatchedLiterally`).
5. **Fast typing while the server lags.** Expect: no character lost or put back. bunit cannot show it; checked in the real app in Task 8 (typing with no delay between keys), and Task 4 fixes the binding that makes it hold.

## File structure

```
src/DiffusionNexus.Studio.Core/Library/
  LoraCardFilter.cs             (modify) Matches, MatchesName, Apply's always-shown card, Summarize
src/DiffusionNexus.Studio.Data/Library/
  LoraLibrary.cs                (modify) CardsChanged
src/DiffusionNexus.Studio.Electron/
  Services/Library/LoraCardList.cs        the shared list (ILoraCardList, LoraCardSnapshot)
  Services/Library/LoraSearchSource.cs    the LoRAs of the search
  Services/SearchIndex.cs       (rewrite) groups, sources, PageSearchSource
  Services/PageSearch.cs                  box <-> page, per window
  Components/Layout/AppSearchBox.razor    the one box
  Components/Layout/SearchResultList.razor   the list under it
  Components/Layout/SearchNote.razor      "7 of 1,815 LoRAs match …"
  Components/Layout/MainLayout.razor      (modify)
  Components/Layout/SearchPalette.razor   (delete, Task 4)
  Components/Grid/SelectableGrid.razor    (modify) ScrollToAsync
  Components/Pages/LoraViewer/LoraViewerPage.razor   (modify)
  Components/Pages/LoraViewer/LoraSearchBox.razor    (delete, Task 5)
  Components/Mockups/DatasetList.razor, DatasetHeader.razor, Mockups/MockDatasetSearchSource.cs (modify)
  wwwroot/app.css, wwwroot/shell.js       (modify)
tests/… as named per task
```

---

### Task 1: The shared card list

**Files:**
- Modify: `src/DiffusionNexus.Studio.Data/Library/LoraLibrary.cs`
- Create: `src/DiffusionNexus.Studio.Electron/Services/Library/LoraCardList.cs`
- Modify: `Services/HostServiceCollectionExtensions.cs` (`AddSingleton<ILoraCardList, LoraCardList>()`), `tests/…Electron.Tests/DependencyInjectionTests.cs` (add to `PageServices`)
- Modify: `tests/…Electron.Tests/Support/FakeLoraLibrary.cs`: `CardsChanged` with a `RaiseCardsChanged()`; its `VerifyFilesAsync` and `RemoveMissingFilesAsync` raise it when they end, as the real one does
- Test: `tests/…Electron.Tests/Services/Library/LoraCardListTests.cs`, `tests/…Data.Tests/Library/LoraLibraryTests.cs`

**Interfaces:**
- Consumes: `ILegacyImportService` (`BatchCommitted`, `Changed`), `ImportRunWatcher.TakeEnded()`, `IStudioDatabase` (`Status`, `Error`, `Changed`).
- Produces:
  ```csharp
  // ILoraLibrary: raised on any thread when a check or a cleanup ended, before its task completes; also after a cancel or a failure.
  event Action? CardsChanged;

  public sealed record LoraCardSnapshot(IReadOnlyList<LoraCard>? Cards, string? Error, bool IsReading);

  public interface ILoraCardList
  {
      LoraCardSnapshot Current { get; }       // safe from any thread; Error: the last read failed
      event Action? Changed;                  // after every change of Current
      event Action? OutOfDate;                // the cards a reader holds are old: call GetAsync again
      Task<IReadOnlyList<LoraCard>> GetAsync(CancellationToken ct = default);
  }
  ```

**Rules the tests pin:**
- `GetAsync` answers at once when the last read succeeded and nothing made it out of date since. Otherwise it returns the first read that **starts after the latest out-of-date mark known at the call**, so a page opened during an import waits for one read, not for the import. It throws that read's exception. `ct` cancels the waiting, never the read.
- While the library is opening it waits for `Ready`; `Unavailable` throws `InvalidOperationException(Database.Error)`.
- Out of date after `BatchCommitted`, a run's end (`ImportRunWatcher`, used under the list's lock) and `CardsChanged`. Once anybody has called `GetAsync`, a mark starts a read at once, also after a failed one; before that it starts none. `OutOfDate` is raised after the mark, so a handler's `GetAsync` never gets the old cards.
- Events are raised outside the lock, each handler guarded, as `LegacyImportService.Raise` does.

- [ ] **Step 1: Write the failing tests.** `LoraCardListTests` uses `FakeLoraLibrary`, `FakeLegacyImportService`, `FakeStudioDatabase`:
  - `Nothing_IsRead_BeforeSomebodyAsks`: create the list, raise a batch and a run end → `CardReads == 0`.
  - `TwoReaders_ShareOneRead`: gate held, two `GetAsync` → `CardReads == 1`; both get the same instance; a third call after it adds no read.
  - `OpenedWhileTheLibraryOpens_ReadsOnceReady`: `Status = Opening`, `GetAsync` pending and `CardReads == 0`; `SetStatus(Ready)` → completes.
  - `AnUnavailableLibrary_Throws_WithItsReason`.
  - `[Theory] OutOfDate_ReadsAgain` for batch, run end, check, cleanup → `CardReads == 2`, `OutOfDate` raised once, `Current.Cards` the new instance.
  - `MarksDuringARead_EndInExactlyOneMore`: three batches while the gate is held → after release `CardReads == 2`, `MaxConcurrentCardReads == 1`.
  - `AReaderDuringEndlessBatches_WaitsForOneReadOnly`: a mark after the call's read started does not make the call wait for the next read.
  - `AFailedRead_IsRetried_ByTheNextCall_AndByTheNextBatch`: `Current.Error == "database is locked"`; then without the error both ways give cards and `Error` null.
  - `ACancelledReader_DoesNotCancelTheRead`.
  - `AThrowingHandler_DoesNotStopTheOthers`.

  In `LoraLibraryTests`: `CardsChanged_IsRaised_AfterACheck_ACancelledCheck_AndARemoval`, and not by `GetCardsAsync`.
- [ ] **Step 2: Run them.** `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter "FullyQualifiedName~LoraCardList"` → does not compile.
- [ ] **Step 3: Implement** `CardsChanged` (a `finally` in `LoraLibrary.VerifyFilesAsync` and `RemoveMissingFilesAsync`) and `LoraCardList`.
- [ ] **Step 4: Build, all tests green.**
- [ ] **Step 5: Commit** `feat: one shared list of LoRA cards (#29)`.

---

### Task 2: The LoRA Viewer reads the shared list

**Files:**
- Modify: `Components/Pages/LoraViewer/LoraViewerPage.razor`
- Test: `tests/…/Components/LoraViewer/LoraViewerPageTests.cs`, `LoraDetailPanelTests.cs` (register `ILoraCardList` as the real `LoraCardList` over the fakes)

**Interfaces:**
- Consumes: `ILoraCardList` (Task 1).
- Produces: nothing new. The page behaves exactly as before.

- [ ] **Step 1: Write the failing tests** in `LoraViewerPageTests`:
  - `ASecondVisit_ReadsNoCardsAgain`: render, dispose, render → `_library.CardReads == 1`, tiles shown.
  - `AVisit_AfterACleanup_WaitsForTheNewCards`: visit; change `_library.Cards`; hold `Gate`; `RaiseCardsChanged()`; new visit shows "Loading" and no old tile; release → the new tiles.
- [ ] **Step 2: Run them** → both fail (2 reads; old behaviour has no list).
- [ ] **Step 3: Implement.** `LoadAsync` calls `Cards.GetAsync(_lifetime.Token)` instead of `Library.GetCardsAsync`. The subscription to `Import.BatchCommitted` is replaced by `ILoraCardList.OutOfDate` with the same handler (`Post(ReloadAsync)`). `OnImportChanged`, the missing-files read, `ReloadAsync` and the saved filter stay as they are.
- [ ] **Step 4: All existing tests of the page pass unchanged,** except the registration and tests that count `BatchCommittedSubscribers` on the page (the list holds that one now). `BatchCommitted_DuringAReload_EndsInOneMoreReload_NeverTwoAtOnce` and `SavedFilter_AFirstCardLoadThatFails_ThenOneThatWorks_AppliesIt` must pass as written. If another test needs a changed assertion, stop and re-read the spec: the behaviour must not change.
- [ ] **Step 5: Commit** `refactor: the LoRA Viewer reads the shared card list (#29)`.

---

### Task 3: The search answers in groups

**Files:**
- Modify: `Core/Library/LoraCardFilter.cs`; rewrite `Services/SearchIndex.cs`; modify `Mockups/MockDatasetSearchSource.cs`
- Create: `Services/Library/LoraSearchSource.cs`; register it in `HostServiceCollectionExtensions` as `ISearchSource`
- Modify: `Components/Layout/SearchPalette.razor`: the smallest change that compiles and works (it lists all groups' `Shown` flat, the group's heading in place of the kind). Task 4 deletes it.
- Test: `tests/…/Services/SearchIndexTests.cs`, `tests/…/Services/Library/LoraSearchSourceTests.cs`, `SearchPaletteTests.cs`, `MockPagesTests.cs`, `DependencyInjectionTests.cs`, `tests/…Core.Tests/Library/LoraCardFilterTests.cs`

**Interfaces:**
- Consumes: `ILoraCardList`, `IStudioDatabase`, `ViewerPicture` (existing record `(string? Url, int? PlaceholderHue)`), `LibraryImageUrls.Thumb`.
- Produces:
  ```csharp
  // LoraCardFilter: one rule for the list and the page. text is trimmed; empty matches everything.
  public static bool Matches(LoraCard card, string? text);      // name, trigger word or file name
  public static bool MatchesName(LoraCard card, string? text);

  public enum SearchKind { Pages, Datasets, Loras }             // declaration order = order on screen

  // ItemKey: LoraCard.Key for a LoRA, null otherwise. Picture null: the grey icon, when the group has pictures.
  public sealed record SearchEntry(string Title, string Href, bool IsNsfw = false, ViewerPicture? Picture = null, string? ItemKey = null);

  // Message: why the source cannot answer now; then Entries is empty.
  public sealed record SearchAnswer(IReadOnlyList<SearchEntry> Entries, string? Message = null);

  public interface ISearchSource
  {
      SearchKind Kind { get; }
      string? HomeHref { get; }                                 // "datasets", "lora-viewer"; null for Pages
      bool HasPictures { get; }
      SearchAnswer Find(string text, ContentMode mode);         // every match with its NSFW verdict, in display order
      void Prepare() { }                                        // the box got the focus
      event Action? Changed { add { } remove { } }              // the answer may differ now
  }

  public sealed record SearchGroup(SearchKind Kind, string? HomeHref, bool HasPictures, int Count, IReadOnlyList<SearchEntry> Shown, string? Message)
  { public bool HasMore => Count > Shown.Count; }

  public sealed record SearchResults(IReadOnlyList<SearchGroup> Groups, int HiddenCount);

  public sealed class SearchIndex(IEnumerable<ISearchSource> sources)
  {
      public const int PerGroup = 3;
      public event Action? Changed;
      public void Prepare();
      public SearchResults Find(string? query, ContentMode mode);   // blank: no groups
  }

  public static class SearchKinds
  {
      public static string Heading(SearchKind kind);   // "Pages", "Datasets", "LoRAs"
      public static string Noun(SearchKind kind);      // "pages", "datasets", "LoRAs"
  }
  ```

- [ ] **Step 1: Write the failing tests.**
  - `SearchIndexTests` (replaces the flat ones; keep the cases for case, surrounding spaces, Licences, no Training): groups in the order Pages, Datasets, LoRAs whatever the registration order; a group without matches is absent; 3 matches → 3 shown, `HasMore` false; 4 → 3 shown, `Count` 4, `HasMore` true; Pages show all (`"e"` gives more than 3); SFW removes hidden entries before the count and the cap, and `HiddenCount` adds over the groups; blank → no groups, `HiddenCount` 0; a message keeps its group with `Count` 0.
  - `LoraSearchSourceTests`: finds by name, trigger word and file name; name matches first, each part A–Z; `Href == "lora-viewer"`, `ItemKey == card.Key`; `Picture` is `PictureId`'s thumb URL in NSFW and `SafePictureId`'s in SFW, null when that is null; `Loras_WhileTheLibraryOpens_SaysSo` ("Opening your library…"); `Loras_BeforeTheFirstRead_SayLoading` ("Loading LoRAs…"); `Loras_AFailedRead_SaysWhy` ("LoRAs cannot be searched: database is locked"), also for an unavailable library with its error; `Prepare_AsksForTheCards` (one read; a failure there never throws); `Changed` is raised when the list or the database changes; old cards are still searched while a new read runs.
  - `LoraCardFilterTests`: `Matches` agrees with `Apply` for name, word, file name, case and spaces.
  - `MockPagesTests`: "anime" gives the dataset group with "Anime Girl" and a `PlaceholderHue` equal to the first image of its newest version visible in the mode (V3 in SFW); "portraits" in SFW: no group, hidden 1.
- [ ] **Step 2: Run them** → do not compile.
- [ ] **Step 3: Implement.** `LoraCardFilter.Apply` uses `Matches`.
- [ ] **Step 4: Build, all tests green.**
- [ ] **Step 5: Commit** `feat: the search answers in groups and finds LoRAs (#29)`.

---

### Task 4: The one box in the header

**Files:**
- Create: `Services/PageSearch.cs` (registered `AddScoped`), `Components/Layout/AppSearchBox.razor`, `Components/Layout/SearchResultList.razor`
- Modify: `Components/Layout/MainLayout.razor`, `wwwroot/app.css`, `wwwroot/shell.js`
- Delete: `Components/Layout/SearchPalette.razor`, its styles ("Search palette (Ctrl K)" block, `.bar .search-box`), `SearchPaletteTests.cs`
- Test: `tests/…/Services/PageSearchTests.cs`, `tests/…/Components/AppSearchBoxTests.cs`, `ShellTests.cs`; rename `Support/LoraSearchBoxCollection.cs` to `SearchDelayCollection.cs`

**Interfaces:**
- Consumes: `SearchIndex`, `SearchResults`, `SearchKinds` (Task 3).
- Produces:
  ```csharp
  /// Per window. Connects the header's box with the page that can be narrowed. Runs on the window's dispatcher.
  public sealed class PageSearch(NavigationManager navigation) : IDisposable
  {
      public string Text { get; }                  // what the page filters by, trimmed; "" for none
      public SearchKind? Narrows { get; }          // what the page in front can narrow; null: no list
      public event Action? Changed;                // Text, Narrows or Pick changed
      public IDisposable Register(SearchKind kind);
      public void SetText(string text);
      public void Clear();
      public void Open(string href, string text = "", string? pick = null);
      public string? Pick { get; }                 // a picked item's key for the page to take
      public string? TakePick();                   // returns and forgets it
  }
  ```
  - **The order of events must not matter:** on navigation the new page may register before or after `LocationChanged` reaches this class. Both paths call one private method that compares the current path (base-relative, without query and fragment, case ignored) with the last one seen; on a change it sets `Text` and `Pick` from the hand-over meant for that path, or clears them, and forgets any hand-over.
  - `Open` with another path stores the hand-over and navigates; with the path already open it sets `Pick` (if given), keeps `Text`, and does not navigate.
  - Disposing a registration clears `Narrows` only while it is still the current one.
  - `AppSearchBox`: parameter `bool Disabled`; method `Task FocusAsync()`; `internal static Func<CancellationToken, Task> Delay` and `DefaultDelay` (200 ms), taken over from `LoraSearchBox` with its comment.
  - `SearchResultList`: parameters `SearchResults Results`, `string Text`, `SearchKind? Narrows`, `int Marked` (−1: none), `EventCallback<SearchRow> OnOpen`; `public sealed record SearchRow(SearchGroup Group, SearchEntry? Entry)`, `Entry` null for "Show all". `static IReadOnlyList<SearchRow> Rows(SearchResults results)` gives the keyboard's order.

**Decisions:**
- Markup: wrapper `div.app-search` (class `narrowing` while `Narrows` is set and the text is not blank), `input.app-search-input` of **`type="text"`** (a search type brings its own ✕ and Esc), `button.app-search-clear`, `div.app-search-list`. The list uses the mockup's look: headline in small capitals with the count, "also on this page" right, 30 px pictures, the matching part in `<mark>`, "Show all N LoRAs" in the accent colour.
- The input is bound with `@bind:get` / `@bind:set` / `@bind:event="oninput"`, never `value` + `@oninput`: only a bind tells the renderer that the browser already shows the text, so a late answer cannot put an older text back.
- `@onmousedown:preventDefault` on the list keeps the focus in the input, so a click on a row arrives before a blur closes the list.
- The box keeps the typed text itself; after the wait it calls `SetText`. When `PageSearch.Text` becomes something the box did not send (clear, hand-over, navigation), it takes that text and drops its running wait. Enter, ✕, Esc's clear and a pick end the wait at once.
- On focus the box calls `SearchIndex.Prepare()`. While open it answers again on `SearchIndex.Changed` and `IContentModeService.Changed` (marshalled).
- `shell.js`: Ctrl K calls `FocusSearch`, replacing `OpenSearch`; new `focusSearch(element)` focuses and selects; the Ctrl+Shift+N exception names `app-search-input` instead of `palette-input`.
- ARIA: `role="combobox"`, `aria-expanded`, `aria-controls`, `aria-activedescendant`; the list `role="listbox"`, rows `role="option"`, `aria-selected`.

- [ ] **Step 1: Write the failing tests.**
  - `PageSearchTests`: `Leaving_ClearsTheText`; `AQueryStringChange_KeepsIt` (`datasets/x?step=captions`); `ShowAll_HandsTheTextToTheOpenedPage_WhicheverComesFirst` (register before and after the location event); `AHandOverForAnotherPage_IsDropped`; `Open_OnTheSamePage_SetsThePick_AndKeepsTheText`; `TakePick_ReturnsItOnce`; `AnOldRegistrationsDispose_DoesNotUnregisterTheNewPage`.
  - `AppSearchBoxTests`, with a fixture that registers `Narrows` or not:
    - placeholders "Search LoRAs…", "Search datasets…", "Search Studio…"; "Ctrl K" while empty, ✕ while not;
    - blank or only spaces: no list, `Text` stays "";
    - `Typing_OpensTheList_AtOnce_AndNarrowsAfterTheWait`; `Typing_OnlyTheLastTextCounts` (moved from `Search_TypingFast_OnlyTheLastTextCounts`);
    - headings with counts, "also on this page" only for the narrowed kind, "Show all 7 LoRAs", no "Show all" for exactly 3;
    - `[Theory]` one case per row of the spec's key table, on a page with and without a list, "Show all" included, both ends;
    - a click on a page entry navigates; on a LoRA calls `Open("lora-viewer", "", key)`; on "Show all" `Open("lora-viewer", text)`; "Show all" of the narrowed kind closes the list and applies the text at once;
    - Tab or a click outside closes the list and keeps the text; focus opens it again;
    - SFW: "1 match hidden by SFW mode", "3 matches hidden by SFW mode"; a switch while open answers again and keeps the text;
    - "Nothing found" for no groups, also above the hidden line; not while a group carries a message; the results replace the message by themselves;
    - `TypingThenLeaving_WithinTheWait_NarrowsNothing`;
    - `OddText_IsShownAndMatchedLiterally` for `"`, `<b>`, `[krea`.
  - `ShellTests`: the box after the content switch; `FocusSearch` focuses it, and does nothing with a docked viewer open, where the box is disabled; a key in the box does not render `MainLayout` (render count).
- [ ] **Step 2: Run them** → do not compile.
- [ ] **Step 3: Implement** service, box, list, layout, styles and script. Box width: `flex: 0 100 360px; min-width: 140px`; list `width: max(100%, 320px)`, right-aligned, `max-height: 70vh`, `z-index: 41`.
- [ ] **Step 4: Build, all tests green.** `grep -rn "palette" src/DiffusionNexus.Studio.Electron --include=*.razor --include=*.cs --include=*.css --include=*.js` outside bin/obj finds nothing.
- [ ] **Step 5: Commit** `feat: one search box in the header (#29)`.

---

### Task 5: The LoRA Viewer is narrowed by the box

**Files:**
- Create: `Components/Layout/SearchNote.razor`
- Modify: `LoraViewerPage.razor`, `Core/Library/LoraCardFilter.cs`, `wwwroot/app.css`
- Delete: `LoraSearchBox.razor` and the `.lv-search` styles
- Test: `LoraViewerPageTests.cs`, `LoraDetailPanelTests.cs`, `tests/…/Components/SearchNoteTests.cs`, `LoraCardFilterTests.cs`

**Interfaces:**
- Consumes: `PageSearch` (Task 4), `LoraCardFilter.Matches` (Task 3).
- Produces:
  ```csharp
  // alwaysShow: the key of a card that passes the query and the base models whatever they are (Task 6 sets it).
  public static IReadOnlyList<LoraCard> Apply(IEnumerable<LoraCard> cards, string? query, IReadOnlySet<string> baseModels, LoraSort sort, string? alwaysShow = null);

  // cards: the visible ones. HiddenByFilter: matches the base models hide, without the always-shown card.
  public sealed record LoraSearchSummary(int Total, int Matches, int HiddenByFilter, bool AlwaysShownIsFiltered);
  public static LoraSearchSummary Summarize(IReadOnlyCollection<LoraCard> cards, string? query, IReadOnlySet<string> baseModels, string? alwaysShow = null);
  ```
  - `SearchNote`: parameters `string Text`, `int Matches`, `int Total`, `SearchKind Kind`, `RenderFragment? Middle` (between the sentence and "Clear search"). Copy: `7 of 1,815 LoRAs match "cyber"`, `1 of 5 datasets matches "cyber"`, `None of the 1,815 LoRAs matches "xyz"`, then ` · Clear search` (a button, `PageSearch.Clear()`).

**Decisions:**
- The page is registered (`SearchKind.Loras`) while it shows the grid, "Loading" or "Opening"; not on an import surface or an error. Set in `OnAfterRender`, only when it changes.
- The page renders on `PageSearch.Changed` only when its text or pick differs from what it last used.
- "· 4 hidden by the base-model filter · Show them" is `SearchNote`'s `Middle`; "Show them" calls the existing `ClearBaseModels`. The note shows only while a text narrows the page; the filter alone stays without a note, as today.
- With tiles on screen the note is a line of `.lv-notes`. Without any it stands centred between the selection bar and the grid. **The grid stays rendered, empty:** it is what takes hidden items out of the selection.

- [ ] **Step 1: Write the failing tests.**
  - `LoraCardFilterTests`: `Summarize` for no text, matches, a filter hiding some and all; `[Theory] TheGrid_AndTheSummary_Agree`: `Apply(...).Count == Matches − HiddenByFilter`.
  - `SearchNoteTests`: the copy above, singular and thousands under a German locale.
  - `LoraViewerPageTests`: move the `input.lv-search` tests to `PageSearch.SetText`; add `TheNote_SaysWhatMatched_AndClears`, `NoMatch_SaysSo_InPlaceOfTheCards_AndEmptiesTheSelection`, `TheFilterHidesMatches_TheNoteSaysHowMany_AndShowThemUnticks_NotTheSavedFilter`, `TheFilterHidesEveryMatch_TheLineStandsInPlaceOfTheCards`, `AnImportSurface_CannotBeNarrowed`, `TheListAndTheNote_CountTheSame` (real `SearchIndex` + `LoraSearchSource`, both modes), `AHandedOverText_NarrowsTheFirstGrid`.
  - `Typing_AndSelecting_RenderNoTile_OnlyNewCardsDo`: keep its tile and grid assertions; the header part now checks `BaseModelFilter`'s instance.
- [ ] **Step 2: Run them** → fail.
- [ ] **Step 3: Implement.** `Header` keeps its one stable fragment.
- [ ] **Step 4: Build, all tests green;** `grep -rn "LoraSearchBox\|lv-search" src tests --include=*.razor --include=*.cs --include=*.css` finds nothing.
- [ ] **Step 5: Commit** `feat: the search box narrows the LoRA Viewer (#29)`.

---

### Task 6: A picked LoRA is selected and in view

**Files:**
- Modify: `Components/Grid/SelectableGrid.razor`, `wwwroot/shell.js`, `LoraViewerPage.razor`
- Test: `tests/…/Components/Grid/SelectableGridTests.cs`, `LoraViewerPageTests.cs`

**Interfaces:**
- Consumes: `PageSearch.Pick` / `TakePick()`, `Apply(…, alwaysShow)`, `Summarize(…, alwaysShow)`.
- Produces: `public ValueTask ScrollToAsync(TItem item)` on `SelectableGrid`: calls `dnShell.scrollToTile(root, index)` with the item's index in `Items`; does nothing for an item not in `Items`. `shell.js`: `scrollToTile(root, index)` takes the index-th direct `.sgrid-tile` child and `scrollIntoView({ block: 'center' })`.

**Decisions:**
- The page takes a pick only once it has its cards. The key must be among the visible cards; otherwise the pick is dropped.
- A taken pick becomes the page's always-shown key. After the render that contains the tile: `Selection.Click(card)`, focus on the grid, `ScrollToAsync`.
- The key is forgotten with the next pick, a changed text, a ticked or unticked base model and "Unselect all". A reload keeps it by key. The ticks never change.
- While the filter would hide it, the notes carry a line of its own: `"Neon Alley" is shown although the base-model filter hides it` (the spec's note, with the name in front).

- [ ] **Step 1: Write the failing tests** in `LoraViewerPageTests`:
  - `APick_FromAnotherPage_SelectsTheCard_AndScrollsToIt` (pick waiting before the page opens; cards gated, taken after the read);
  - `APick_OnThePage_KeepsTheSearch`;
  - `APick_TheFilterHides_IsShown_WithItsNote_AndTheTicksStay`; with 4 hidden matches and one picked the search note says "3 hidden by the base-model filter";
  - `[Theory] ThePickedCard_LeavesAgain` for changed text, a tick, another pick;
  - `APick_OfACardThatIsGoneOrHidden_IsDropped` (unknown key; an NSFW card in SFW: name not in the markup);
  - `SfwSwitchedOn_HidesThePickedCard_AndItsNote`.

  In `SelectableGridTests`: `ScrollTo_CallsTheScript_WithTheItemsIndex`, `ScrollTo_AnUnknownItem_DoesNothing`.
- [ ] **Step 2: Run them** → fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Build, all tests green.**
- [ ] **Step 5: Commit** `feat: a LoRA picked in the search is selected and in view (#29)`.

---

### Task 7: The sample Datasets page, the narrow header, the documents

**Files:**
- Modify: `Components/Mockups/DatasetList.razor`, `Components/Mockups/DatasetHeader.razor`, `LoraViewerPage.razor` (header class), `wwwroot/app.css`, `CLAUDE.md`, `docs/superpowers/specs/2026-12-08-lora-library-design.md`
- Test: `MockPagesTests.cs`

**Interfaces:**
- Consumes: `PageSearch`, `SearchNote`, `SearchKind.Datasets`.

**Decisions:**
- `DatasetList` registers `SearchKind.Datasets`, filters the visible datasets by name ("contains", case ignored, as its source) and shows `SearchNote`. "New dataset" is hidden while narrowed. No match: the note in place of the tiles.
- The header gives way under `@media (max-width: 1140px)` with the sidebar open (`.app:not(.collapsed)`): elements with the class `gives-way` disappear. On the LoRA Viewer that is the title, on a dataset page the "Datasets ›" link. A dataset's name shrinks with an ellipsis. Correct the 1140 if the check in Task 8 measures another width.

- [ ] **Step 1: Write the failing tests** in `MockPagesTests`: `Datasets_AreNarrowedByTheSearchBox_WithTheNote`, `Datasets_NoMatch_SaysSo`, `Datasets_TheListAndTheNote_CountTheSame` in both modes.
- [ ] **Step 2: Run them** → fail. **Step 3: Implement.** **Step 4: Build, all tests green.**
- [ ] **Step 5: Documents.**
  - `CLAUDE.md`, "The shell": replace the Ctrl K palette with the one box (`AppSearchBox`, `SearchIndex` groups, `PageSearch`), the rule **"one search box; a page with a list registers for narrowing and never draws its own"**, the `@bind` rule, what `shell.js` holds now; the header example is the base-model filter instead of a search box.
  - `CLAUDE.md`, "Library data": `ILoraCardList` is the one reader of `GetCardsAsync`; what makes it out of date; whoever adds a way to change cards raises `CardsChanged`.
  - The LoRA library design: a pointer to this feature's design at the non-goal "LoRAs in the Ctrl K search".
- [ ] **Step 6: Commit** `feat: the Datasets page is narrowed too, the header fits 1,000 px (#29)`.

---

### Task 8: The real window, the PR, the review

**Files:** fixes only, each with a test where a test can show it.

- [ ] **Step 1: Prepare.** Ask the owner to close his installed Studio if it runs. Back up `%LocalAppData%\DiffusionNexus.Studio\settings.json` and compare its bytes at the end. Check `contentMode` is SFW before any screenshot; take none in NSFW mode.
- [ ] **Step 2: Start the build on the BenQ.** In `src/DiffusionNexus.Studio.Electron/bin/Debug/net10.0/win-x64/.electron` run `node_modules\electron\dist\electron.exe main.js --unpackedelectron --remote-debugging-port=9333`, with a watcher started before it that moves this build's windows (matched by exe path) to the BenQ. Drive it with playwright-core over `connectOverCDP`. Close it by its own window handle.
- [ ] **Step 3: Check, and write each result into the PR's table:**
  1. Typing a 10-letter word with no delay between keys, five times: the box holds exactly that word each time.
  2. One key with all ~1,800 cards: the list answers within 100 ms, the grid within 150 ms after the wait.
  3. A click on a list row over the header's drag area opens it; the window does not move.
  4. LoRA Viewer and a dataset page at 1,000 px, sidebar open and collapsed, with the base-model badge on: no overlap (compare the bounding boxes of the header's children).
  5. Ctrl K from the grid, from a caption field, with the base-model panel open, and with the image viewer docked (nothing happens).
  6. From Settings: pick a LoRA far down the list → its card is selected and in view; again with a saved base-model filter that hides it.
  7. "Show all" from Datasets: the number in the list, in the note and the tiles agree.
  8. Right after a start: focus the box and type at once → "Opening your library…" or "Loading LoRAs…", then results without another key.
  9. Ctrl+Shift+N with text in the box: focus and text stay.
- [ ] **Step 4: Open the PR** into `main`, "One search box for the whole app (#29)", `Closes #29`, with what the owner can try and the table of step 3. CI green.
- [ ] **Step 5: Code review** by a fresh Opus subagent at high effort that gets the diff, the design and this plan. Verify each finding, fix the confirmed ones, repeat up to three rounds. **Do not merge:** that needs the owner's explicit go.

## Out of scope

The non-goals of the spec; the sort order (#30); any change to the base-model filter's panel; the Gallery; deleting branches; a release.
