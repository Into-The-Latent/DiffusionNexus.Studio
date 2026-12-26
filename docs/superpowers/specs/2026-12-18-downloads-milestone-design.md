# Downloads: LoRAs and models (milestone 1) — design

Date: 2026-12-18 · Issues: #42 to #49 · Status: approved by the owner on 2026-12-17/18 through a clickable mockup and the
decisions below. He authorised building the whole milestone without further sign-off.

## Why

Studio cannot get a LoRA or a model by itself; that still needs the old app's Browse Civitai tab. The owner wants all of it in
Studio, "but structured smarter: we will download models and LoRAs in many places, so this needs to be solid."

In the old app five places downloaded, each with a partial copy of the same steps, and each copy missed a different one (the queue
never told the library, the dialog never applied the collision rule, the detail panel never checked the hash). It took several
rounds to bring them together. Studio starts with one system.

Success: a link pasted on any page ends as a card in the LoRA Viewer; later pages (Workflows, Captioning, Training) get their
models by asking the same system, without a queue, a dialog or a transfer of their own.

## Goals, non-goals, anti-goals

- **Goals:** everything the old Browse Civitai tab does (search, link paste, version pick, queue, waitlist, recipes, more versions
  from the LoRA Viewer), plus checkpoints, VAEs and text encoders from Civitai and Hugging Face.
- **Non-goals:** Caption, Crop and scale, Upscale, the LoRA Sorter, the Installer Manager (their places are decided below, their
  issues come later). Building a ComfyUI workflow from a recipe. The same result order as civitai.com.
- **Anti-goals:** a second queue, dialog, panel or transfer anywhere. A file under a model's name that is incomplete or failed its
  hash. A guessed value shown as if it were known. An API key in a page, a log line, a URL or an error message.

## What the owner decided

| Topic | Decision |
|---|---|
| Scope | Everything, as one milestone of eight issues, each one PR that can be tried on screen. |
| Transport | Extend the Installer SDK's `FileDownloader` (pause, continue after a restart, a key header) and publish it as SDK 2.8.0. Studio references the SDK. |
| Start | A download begins as soon as Download is pressed, also for a ticked selection. There is no Start button. Two at a time by default. |
| Where the list lives | One Downloads panel, opened from the footer on every page, beside the page. Not a page of its own. |
| Sidebar | Train (Datasets, Training) · Models (LoRA Viewer, Browse Civitai) · Images (Gallery, Image Comparer) · Create (Recipes, Image Editor, Workflows) · foot (Installer Manager, Updates, Settings). The group "Library" goes. |
| Later tools | Caption, Crop and scale, Upscale: one screen each under Workflows, opened also from a dataset's side panel and the Gallery's "Send to". LoRA Sorter: a button in the LoRA Viewer, with the folder rule of #42. Installer Manager stays at the foot. |
| Merging | Up to five review rounds per PR, fewer when a round has no big findings; what is left after five becomes a bugfix issue. |

## Approaches for the transport

1. **Extend the SDK's downloader (chosen).** It already fetches one file over up to eight far-apart connections and handles
   stalled ones (measured on Hugging Face: one connection 0.1 to 18.5 MB/s, eight 26 to 27 MB/s on a 31 MB/s line). Missing:
   pause, continuing after a restart, a key. Fixes are made once for the installer, the old app and Studio. Cost: an SDK release
   first, and Studio's CI needs the package feed token.
2. **Copy it into Studio.** Studio could start at once, as it did with the updater code. Every later fix is made twice.
3. **The old app's own transfer.** One connection, no pause, the unfinished file is deleted, and the file gets its final name
   before its hash is checked. Not good enough for a 12 GB checkpoint.

## The mockup

`.superpowers/brainstorm/downloads-mockup/index.html` on the owner's PC (git-ignored: it holds pictures of his library). One
button per issue. It is the reference for layout and wording wherever an issue is silent.

## How it is built

```
pages (Browse, search box, LoRA Viewer, Recipes, later Workflows …)
        │  DownloadRequest (source, files, kind, who asks)        one way in
        ▼
IDownloads ── queue, persistence, space check, dedupe ──► IDownloadSource (Civitai · Hugging Face · link)
        │                                                  └─► SDK FileDownloader (parts, pause, resume, key)
        ▼
IDownloadKind (LoRA · checkpoint · VAE · text encoder …): the folder, and what happens when the file is there
```

- **One way in.** A page hands over a request and may follow it. No page opens a connection, writes a file or keeps a list.
- **Sources are exchangeable**, and so are kinds. The queue knows neither Civitai nor LoRAs.
- **One gateway for all Civitai calls**: paced, cached for a while, aware of "too many requests". Ported from the old app's
  `DiffusionNexus.Civitai` (client, gateway, tolerant models) with its tests; that project has no package references.
- **A file gets its real name only when it is complete and its SHA-256 is right.**
- **Settings come first (#42):** every download reads the folders, the folder rule and the keys from one place.
- **Projects:** `DiffusionNexus.Studio.Civitai` (the port) and `DiffusionNexus.Studio.Downloads` (queue, sources, kinds; references
  the SDK). Core stays free of both. The library's write side stays in `DiffusionNexus.Studio.Data`.

## The issues

| Issue | Delivers | Plan |
|---|---|---|
| #42 | Settings: LoRA folders, model folders, folder rule, the two keys | `plans/2026-12-18-settings-folders-and-keys.md` |
| SDK | `FileDownloader`: pause, resume, key header, hash before the final name (2.8.0) | in the SDK repo |
| #43 | The download system, a pasted Civitai link, the panel and the footer | written when #42 and the SDK are in |
| #44 | Browse Civitai, and the new sidebar groups | |
| #45 | LoRA Viewer: newer and other versions | |
| #46 | Models from Civitai and Hugging Face | |
| #47 | Waitlist | |
| #48 | Recipe from a picture link | |
| #49 | Recipes page | |

Each issue's text holds its scope, its rules and its "done when". This document holds what is common to them.

## Left to the builder

Class layout inside the two new projects, the persistence format of the queue, test seams, CSS. Each issue's plan decides them.

## As built

(Filled in as the issues land: deviations and rulings.)

### #42 Settings: folders and keys (2026-12-18)

- **The Civitai key is tried against `/api/v1/me`, not the public model list.** Measured: `models?limit=1` answers 200 for a
  made-up key (it cannot tell a wrong key from none); `/me` answers 401 for a made-up key and for none, under `Bearer` and the
  old app's `ApiKey` alike. Not measured: that `/me` answers 200 for a real key. So a rejected key can still be saved with
  "Save it anyway"; the state line then says "It was not accepted when it was tried". Hugging Face's `whoami-v2` answers 401 for
  a made-up token, as planned.
- **The key is sent as `Authorization: Bearer`.** The old app's client sends `ApiKey <key>`; both gave the same answers.
- **The key box is not bound:** it has no `value` attribute, only `@oninput`, so neither a saved nor a typed key is in any
  rendered HTML. After a save a new box (`@key`) empties it. Typing again after a rejection takes "Save it anyway" away: it goes
  with the text that was tried.
- **Remove** is offered for a saved key and also for one that cannot be read on this PC.
- `FolderListEdit.CanAdd` has an overload with `out string other`: the listed folder a refusal names. The same folder wins over a
  folder it is inside, and that over one it contains.
- `DownloadFolders.ForLoras` answers the chosen folder as the list spells it.
- `DpapiKeyProtector` is registered through a factory with an `OperatingSystem.IsWindows()` check, for the platform analyzer.
  `System.Security.Cryptography.ProtectedData` 10.0.16.
- The model folders' empty state is the one line "No folder for downloads yet."; the plan named none.
- The remove dialogs carry the plan's sentence only, not the folder's path.
- **Review round 1:**
  - The folder lists change only through the store's `EditLoraFoldersAsync` / `EditBaseModelFoldersAsync` (one
    read-change-write on what the file holds), not through a save of the whole list: a section that opened before an import
    wrote the import's folders away. The sections read the settings again on a new phase of the import and on
    `WindowFocus.Returned`; Accounts reads its keys again on a new phase.
  - A change that was queued is saved also after the page was left, and the look at the folders (`IFolderReachability`, a
    new seam) is never awaited by a save. A key being tried when the page is left is still stored when it works: Save was
    pressed.
  - Rows are matched by their place, and only if that place still holds the clicked path.
  - An entry with an empty path stays and shows as "(empty entry)"; only a null path is refused by the store.
  - A key DPAPI cannot protect shows "The key could not be stored: Windows could not protect it."
  - The import section no longer counts LoRA folders, base model folders and keys under "Settings in Studio that came from
    DiffusionNexus".
  - **Not fixed, on purpose:** unknown fields inside a list entry are dropped when the list is rewritten; no build writes
    any.
- **Review round 2:**
  - An entry with a blank path is never a download folder (`DownloadFolders`, also by choice or `isDefault`); the sections
    mark by `ForLorasAt` / `ForModelsAt`.
  - A key holds only printable ASCII without blanks (`ApiKeys.IsPlausible`). Anything else is `KeyVerdict.NotAKey` without a
    request ("This does not look like a key: it holds a character a key cannot have."), with no "Save it anyway", and
    `ApiKeys.SaveAsync` refuses it. `ApiKeyCheck` answers `NotChecked` for any other failure of building or sending the request.
  - New singleton `ModelFolderChanges`; both folder sections read the file again when their list changed elsewhere (also by a
    section that was left), never on their own raise.

### #43 The download system (2026-12-18)

- **No `IDownloadSource`.** The diagram above names one; the plan decided against it: a request is plain data with
  `DownloadAuth`, and the queue reads the key when a transfer starts.
- **The transport is the SDK's 2.8.0** (`SdkFileTransport`), from GitHub Packages through `nuget.config` and
  `GITHUB_PACKAGES_TOKEN`; the workflows map `PACKAGES_READ_TOKEN` to it. New packages through it: CommunityToolkit.Mvvm 8.4.2
  (MIT), Serilog 4.4.0 and Serilog.Sinks.File 7.0.0 (Apache-2.0), System.CodeDom and System.Management 10.0.13 (MIT).
  Dependabot gets no registry entry for the feed, as in the installer repo.
- The queue's class is `DownloadQueue` (a class `Downloads` would clash with the namespace `DiffusionNexus.Studio.Downloads`).
- `DownloadsSnapshot` has a third member, `Notice`: the panel's sentence about a list that was set aside.
- `OfferAnswer` has a fourth member, `RetryAfter`, for "Civitai asks to wait a moment"; `OfferProblem.LibraryNotReady` is new.
- The Downloads project references Data as well (the LoRA handler and the offers use `ILoraLibrary`).
- A handler's sentence, or its exception, makes the queue hand the job over again at the next start (generic, not LoRA-only).
- 403 without a key is `NeedsKey` (the plan named 401 only); a failure without a status is diagnosed: the folder is gone →
  `FolderUnusable`, the drive under 200 MB → `NoSpace`, the part kept → `Connection`, else `Other` with the transport's sentence.
- The collision rule never hands out a name that holds other content, also not the `{stem}_{version id}` one the old app reused.
- "Not enough room on D: …": the drive's colon is the sentence's own.
- The "New" mark follows the queue (a LoRA job done in this session without a handler sentence), not a call from the handler.
- **Thumbnails of downloaded LoRAs are left for their own issue:** none is fetched; the pictures show through the picture
  endpoint's redirect to Civitai. (Built since, with #51: the pictures the cards show are kept on this PC, fetched in the
  background after the download. Plan: `docs/superpowers/plans/2026-12-26-lora-preview-pictures.md`.)
- The layout's notice ("N downloads added") sits above a page's own (`Toast Class="shell"`), so both can show at once.
- Status mapping, checked with real SDK results: 401/403 without a key → NeedsKey, with one → Refused; 404/410 → Gone;
  5xx and 429 with the part kept → Connection; no status, part kept → Connection (or NoSpace / FolderUnusable when the drive is
  full or the folder gone); HashMismatch → Damaged; anything else → Other with the SDK's sentence.
- **The check in the running app** (headless, scratch folders, anonymous): a link on the Datasets page → "Civitai link" →
  dialog → the file (9.1 MB) under its real name with Civitai's SHA-256, no part left, the card with "New", its pictures and
  details. A 243 MB file stopped by killing the process at 120 MB went on by itself after the start and ended with the right
  hash; the second run fetched only the rest. The same link again: "Installed", not tickable. A version Civitai gives only with
  a key: "Civitai wants a key for this download. Add one in Settings." with "Open Settings". No key in the data folder;
  `downloads.json` was valid JSON after the kill. At 1,000 px the open panel and the header do not overlap.
  It found three faults, fixed in four commits: the "New" mark missed a LoRA that arrived before the viewer was first
  opened; a row kept a failed job's "running" line (Blazor does not render an unchanged child, and the row took what it showed
  after the render); and a failed job counted as "Downloading" in the dialog.

### #43 review round 1 (2026-12-18)

- A job being removed is marked in the step that cancels its run, so it is never started, resumed or counted again; its part
  goes only once its run has ended.
- A file that arrived is marked (saved) before its handler runs: closing Studio meanwhile never downloads it a second time.
- A name counts as free only when neither it nor its `.part` / `.part.json` exists (a foreign part file is never cut to
  nothing); the collision suffix is made safe; every path is checked to lie in its folder right before the transfer.
- Free space and the drive's name follow junctions (Windows asked for the folder itself).
- Long names are shortened so the part's state stays within 240 characters; the list is written durably.
- A file saved outside the LoRA folders is not called "In your library" (row and dialog say so); a hand-over that failed is
  tried again when the library opens and on "Add it to the library", and "Clear list" keeps it; a handed-over job drops its
  payload; the "New" mark also follows the Civitai page (`DownloadRequest.CivitaiModelId`); the panel's counts follow a mode
  switch; "Civitai asks to wait a moment." stays while the one retry waits, for every link typed meanwhile.

### #43 review round 2 (2026-12-18)

- A hand-over holds no transfer slot, cannot be paused, and a removal waits for it; the pump runs after every state change
  (`Raise()`), not only after a transfer.
- An add with the key of a job being removed waits for the removal, then applies the same-key rule to what came of it.
- Names are cut between whole characters; a lone surrogate never comes out of `DownloadNames.Safe`.
- The search box answers from its cache first, also while Civitai asks to wait, and never looks up a cached link after it.
- Free space is asked for the real folder (junction followed) through the `DriveSpace.Ask` seam.
- The row of a job being handed over shows "Adding it to your library" with no bar, Pause or Cancel; an open hand-over can be
  removed from the list (nothing deleted), and one whose file is gone closes with a sentence; the panel reads the LoRA folders
  once and follows their changes; the "New" mark by page needs the file in the card's own folder.

### #43 review round 3 (2026-12-18)

- **The removal is saved before it stops anything.** `StoredJob.Removing` is written durably before the run is cancelled or
  the part deleted; a job loaded with it is never started or shown as a download (the start deletes its part and forgets it,
  or keeps it failed with the same sentence when the part cannot go). A removal is done only when the list without the job is
  on the disk; when that save fails, the job stays: "It was removed, but the list of downloads could not be saved: …" (no longer
  since #102: the mark makes the removal certain, the job stays gone and the save is tried again). When
  the mark cannot be saved, nothing is removed: "It could not be removed: …" (a transfer stops as a pause would, its part kept).
- **A removal runs to its end in the background**; the caller's token ends only its wait. Removals are registered in
  `_removals` until they have ended; "is this key being removed?" and "add the job" are one step under the lock, and the add
  waits on the running removal's task with its own token (it could spin before, on a removal that had ended).
- **A job is tied to its file, not its path.** `DownloadJob.FileSize` / `FileSha256` record what arrived. A done job is "still
  there" only with a file of that size at its path (an add); a hand-over (at the start, retried, or by an add for a job whose
  hand-over is open) also checks the hash, and closes with "The file is no longer there: …" for another file.
- **A kill between the transfer's rename and the "arrived" save:** at the start a job not marked arrived, whose stored name
  holds a file with no `.part` beside it, is checked in the background (shown as being handed over): the request's SHA-256,
  else its size, makes it the job's own (arrived, handed over, done); with neither known it is a stranger's file, as before.
- **A drive that is not there is not "gone":** a missing file on a drive or share that cannot be reached (`DriveSpace.IsReachable`,
  junctions followed) keeps the hand-over open, "The drive is not there right now: {root}"; also for a job loaded as arrived.
- **"Running" counts transfers:** the queue's line, the footer and the drive lines leave hand-overs out (nothing of them is
  "left"); the queue's line adds "{n} being added to your library".
- **No file-system call under the queue's lock;** `Current` reads the published snapshot without the lock. A pause keeps the
  bytes it counted, and what the part holds is read after the lock.
- **The guarantees are tested as a whole** (`DownloadQueueGuaranteeTests.cs`): 40 seeds × 200 random calls (half killed and
  started again from the saved list), and a kill at every save of a scenario, each save started with the disk right after it
  and right before the next save. Against the queue before this round they fail (the cancelled-token removal, two files
  renamed but not marked, a removal that downloads again from zero). New queue behaviour must pass both.
- Two older tests failed when run alone (`Changed_IsRaisedForEveryStateChange`, `Restart_PausedStaysPaused`): they waited for
  the published state and asserted what the later save or event sets; a cold first save takes ~300 ms. They now wait for the
  event or the saved list.

### #43 review round 4 (2026-12-18)

- **The transport's rename window:** the SDK renames `X.part` to `X`, then deletes `X.part.json`. A kill between leaves the
  complete file with a lone state file: only an unfinished `X.part` now rules out "my finished file"; the job's own name is
  verified as usual and the leftover deleted. For any other job a name with any of the three files stays taken.
- **No disk under the lock, enforced:** every disk, network, key or settings question goes through `Disk(what)`; the test
  project's guard (`DiskUnderLockGuard`) throws when one comes while the lock is held. The offline-share sentence of a retried
  hand-over was built under the lock (`DriveSpace.RootOf` asks the disk): it is built before now. Under the lock there is only
  memory work: the list operations, `Shown`, `Stored`, `Publish`, `Paused`, `WithPart`, `Knows`, `AddOne` on facts read
  before, string building, `Clock.GetUtcNow`, and creating (never starting) tasks and token sources.
- **A pause is saved when pressed** (the list stores the transfer as paused before it has stopped); closing keeps a pause.
- **Three answers for a job's file:** its own, not its own, not right now (drive away, file in use). "Not right now" keeps a
  hand-over open with a sentence and keeps a done job on an add; it is never "gone".
- **The add compares the recorded hash** when the size matches.
- **Earlier copies are reused:** with a hash, every existing candidate name (plain, suffixed, numbered up to the first gap) is
  looked at for the same content before a free name is taken.
- **Only checked hashes are recorded.**
- **The panel:** a failed row's "Remove" asks when bytes would be deleted; "waiting" is queued jobs, paused ones are named; a
  file checked at the start reads "Checking the file" (`DownloadJob.Checking`) and is counted neither as running nor as added.
- **Found by the stronger tests:** a removal asked again while a first one, which had given up (its mark could not be saved,
  or its part could not go), was still ending: the second replaced the first's completion, and the first caller never got an
  answer. Each removal now owns its completion (`Removal` records in `_removals`).
- **The guarantee tests were rebuilt** on a disk-backed fake transport (parts and state files as the SDK keeps them), keys of
  their own content with shared names and one without a hash, real kills (the old queue's transport is cut), a comparison
  before and after each kill, refused saves, and a replay of every kill point (after each disk change and save) for a scenario
  and three random seeds. Against the queue of round 3 they fail (files downloaded again in the rename window, second copies).
  What still depends on timing: the thread pool's interleaving between the random steps (a yield, or about 15 ms now and then).

### #53 the review's leftovers (2026-12-18)

The fifth review of #43 found seven small faults and four holes in the guarantee tests; all fixed in one PR.

- **A retried hand-over is a run:** `RetryAsync` marks the job `HandingOver` with its run (a `TaskCompletionSource` task)
  under the lock before it looks at the file, and clears both at its end. "Remove" pressed meanwhile waits for it, so an add
  of the same key can no longer hand the file over a second time. A done job stays a finished row while it is retried:
  `Shown` does not show it as being handed over, or the queue's line would count "1 being added" for a row its list does not
  hold.
- **A file held at the start is not a stranger's:** `VerifyAtStartAsync` uses the three answers of `CheckFileAsync`. One that
  cannot be read right now fails the job with the existing sentence ("The file is in use by another program right now: …",
  or the drive's) and keeps its name; "Try again" and the next start look again. `CollisionPolicy.ResolveAsync` looks at the
  job's own stored name first and never passes it over when its file cannot be read (`CollisionResolution.InUse`; the queue
  fails the job with the same sentence).
- **"The drive is not there right now" goes** on a handed-over done job when an add finds its own file again.
- **Each candidate is hashed once** per naming: the scan remembers what it compared, and the loop does not read it again.
- **A second Remove** of a job being removed waits for that removal's end, whatever came of it.
- **"Cancel download" answered late:** the panel reads the job again; one that finished meanwhile, or whose file is being
  added to the library, is not removed (the dialog said its bytes would be deleted, and there are none to delete).
- **"· checked"** reads `FileSha256`, the hash Studio compared, not the request's.
- `Disk(…)` before a file's hash, the handler call and `DownloadFailure.DriveOf`; `FilesBroken` allows two done keys of one
  content on one file.
- **Found by the stronger tests:** the save that held a job's chosen name was refused, then Studio was killed between the
  transport's rename and its state delete. The list knew no name; the folder held the complete file with a lone
  `.part.json`, which made that name "taken", and the file was downloaded again under the next name. The scan for an earlier
  copy now lets only a part, a name another job holds or a folder rule a copy out: a transfer always has its part and never
  writes over a file, so a lone state beside a complete file is a kill's leftover.
- **The guarantee tests remember what the user asked:** each kill point carries the pauses (not continued since) and the
  removals of jobs with bytes; a fresh queue must neither run nor queue a paused job, nor bring a removed one back to fetch
  it from zero. A kill point is taken right after each Pause, with the transfer still unwinding in the scenario
  (`DiskTransport.CancelsWaitFor`). The random runs meet a drive that is away (an empty folder keeps the file's name taken,
  as nothing could be written on a drive that is away), a file another program holds, and one it replaced (asked for again
  before the queue settles); after a kill, files left complete are held now and then while Studio starts, and the replay does
  the same once more for such kill points. The test's handler takes a file it cannot read now as "not in the library yet".
  Against the review's four mutations (the removal's mark not saved, a drive away read as "gone", an add that answers with
  the done job whatever its file holds, a pause not saved when pressed) the guarantee tests now fail, the scenario each time.
  The Downloads tests take about 38 s (31 s before).
- **The review of #53** found four more small points:
  - **A file held only a moment** (a virus scanner lets go 200 ms later) left a failed row at the start. A file that is there
    but cannot be read is now read again, ten times `DownloadsOptions.HeldFileRetry` (200 ms) apart, before it is "not right
    now": in `CheckFileAsync` (the start, a retried hand-over, an add, "Try again") and for the job's own name in
    `CollisionPolicy.ResolveAsync` (`ownRetry`). The wait honours the caller's token and is never under the lock; a drive
    that is away is answered at once. The tests shorten the pause.
  - **"Try again" recognises its own file by the start's rule:** a file under the job's stored name with no part beside it is
    checked by its hash, else its size, before the collision rule (which knew only the hash): a size-only request killed in
    the rename window and failed at the start no longer fetches its file again under a second name. A request with neither
    keeps the old behaviour.
  - **Tests that read the list** wait out a save and read again for a moment (`ReadPatiently`, `SettledListAsync`):
    `TheFile_HoldsNoKey` failed once in ten runs while a save moved a new list into place.
  - **A killed queue does nothing in the guarantee tests:** its handler returns at once and reads nothing, and its list
    writes are refused (its transport was already cut: no part, no rename, no delete).
  - **The replay's gap:** an add of a key kept clearing the pause of that key's job. It now keeps the pause of a job that is
    paused at that moment (an add never continues a paused job); the scenario asks for a paused key again. No fault of the
    queue showed; an add that continued a paused job fails the scenario and a random kill seed.
  - **A flake under load was the test's, twice over** ("…'s file was only away, and the add made a new job"). The drive-away
    step moved the files before it made the drive unreachable, so an add still under way from the step before found a file
    missing on a drive that was there, and rightly made a new job; and it chose done jobs whose file another program had
    replaced, which such an add rightly forgets. Both were made certain on a copy (an add placed in each window gives the
    message every time) and gone with the fix: the drive is away before its files go, and only files that are their job's
    own are taken away. The queue was right in both.


### #44 Browse Civitai (2026-12-18)

- **The client reads a page item by item** when the whole page cannot be read: the models that read stay, the rest is
  counted in `CivitaiPagedResponse.Unreadable`, and the cursor is kept (Review Focus 2). The plan expected the page to throw
  and be counted; a whole page has no number of models to count. A body that is not JSON still throws. Two ported client
  tests that showed the payload in the message now use the single-model endpoint.
- `BrowseSearch.LoadNextAsync` takes `Func<CivitaiModel, bool>` (the plan: `BrowseResult`): the search holds no installed
  snapshot, the session judges. A batch counts **its own** new visible cards towards the 50; the old app counted all
  loaded ones, so its "Load more" was one page whatever the filter hid.
- `BrowseSearch` takes the catalog's names (for "every base model is no filter"); `BrowseView` carries the text note
  (`Note`), so `BrowseVisibility.View` takes the text. `BrowseSorter` is its own file (the old sorter's cases for an unknown
  sort word, a null model and the in-place reorder have nothing to test here).
- **No automatic top-up after a tick change** (the old `MaybeTopUpVisibleResults`): a tick never asks Civitai; the page
  says how many it hides, with "Show them", and "Load more" is there (Review Focus 4).
- `CivitaiLinkLookup` is ported without its log lines (Studio has no log for it). Its status line shows under the link's
  card, or alone when there is none. An image link says it is not a model link (recipes come with #48).
- The saved filter is `BrowseFilterSetting` in Core (words); `BrowseFilterSettings` in the Downloads project maps it, and an
  unknown word there is no saved filter. The store refuses an empty word or name before writing.
- `ModelOffer` got `DownloadCount`, `ThumbsUpCount`, `PictureRatio`, `SafePictureRatio`, `IsVideoOnly`; `ICivitaiOffers`
  got `OfferFor`. `CivitaiOffers.NewestFirst` and `StateOf` are shared with `BrowseVisibility`, so a card's badge and the
  dialog's state are one rule.
- The page: filter changes search at once (only the text waits, 200 ms on top of the box's); coming back puts the results'
  text back into the box (`PageSearch.Restore`, new); the scroll place is kept by `shell.js` (`keepScroll`), per window,
  not by the session. "Open on Civitai" sits at the picture's top left beside the checkbox, on hover. A video-only model
  shows its still frame, and "Video preview" when that fails to load. "Download {n}" is always in the selection bar (off
  at 0).
- **The Civitai rows live in `CivitaiSearchSource`**, the last group: "Search Civitai for …", and for a model link "Show it in
  Browse Civitai" under the link's dialog row (in its own group, not in `CivitaiLinkSearchSource`, which stays as #43 built
  it). `SearchEntry.HandOver`, `SearchIndex.Find(…, page)` and `PageSearch.Path` are new; `PageSearch.SetText` lets a model
  link through on Browse only.
- The layout empties the box only after a link's dialog (on Browse the box holds the search), and reports the dialog's
  additions (`DownloadPrompt.Added`), which clear Browse's selection. `DownloadAsk.Several` and
  `DownloadPrompt.Ask(offers, askedBy)` carry several models; one model is that model's own dialog.
- `BaseModelFilter` has no save part without `OnSave`: Browse saves its whole filter with its own button.
- The catalog's cache is `StudioPaths.CivitaiCacheFolder` (`cache\civitai`), not the old app's `%LocalAppData%\DiffusionNexus\Cache`.
- The route page came with the sidebar entry in the first commit: the shell test wants a page for every entry.
- **The check in the running app** (headless, scratch folders, anonymous, SFW mode, a counting handler in a build made
  for the check only): the page opened with 104 cards from two pages (96 hidden by SFW mode); the sidebar showed Train,
  Models, Images, Create; at 1,440 and 1,000 px, with the panel open, nothing overlapped (the toolbar wraps to two rows at
  1,000 with the panel). "pixel art" gave 81 cards and the note; "Most downloaded" and SDXL 1.0 sent `sort=Most Downloaded`
  and `baseModels=SDXL 1.0` and changed the cards. **Civitai refused every anonymous download (11 LoRAs, 5 to 75 MB, old and
  new): "Civitai wants a key for this download."** So the one click was seen up to the toast, the footer ("N failed") and the
  panel's sentence with "Open Settings"; a file arriving, the card turning "Installed" and the LoRA Viewer having it were
  not seen in the running app (the page test covers the card). Three selected cards gave "Download 3" and the dialog of
  several; a model link on Browse showed its card with "Your link" and the note; on Datasets the same link offered the
  dialog row and "Show it in Browse Civitai", which opened Browse with the card. Leaving for the LoRA Viewer and coming
  back sent no request (counted) and showed the same cards.

### #44 review round 1, the logic (2026-12-18)

- **Whole answers:** a body that is JSON but holds `null` where a list belongs (`"modelVersions": null`, `"files": null`,
  `"images": null`, a `null` item, `"items": null`) threw a `NullReferenceException` out of a batch: the search ended without
  a word, and a bad model in the list ended the window's circuit on every render (the gateway kept the page two minutes).
  Now the client makes every model and version whole (`CivitaiWholeAnswers`), a batch never throws (anything but its
  cancellation is "Civitai's answer could not be read." with "Try again"), a model that cannot be judged is left out and
  counted (`Judge` answers null), the session observes its loads and the page's rebuild shows a problem instead of throwing.
- Metadata that does not read keeps its cursor (read on its own); a cursor that cannot be read is a failure, not the end.
- The tag query is asked once per search, when the first batch has finished, also after a failed try; what has loaded is
  sorted also when a batch ends with a problem.
- An unreadable model is counted once per id (the client passes the ids of the items it could not read).
- **The text note of the plan was wrong.** It said "With a search text Civitai ignores the period and the base models"; the
  measurement ported with `PageSize` shows Civitai filters each relevance window by base model afterwards, and the base
  models are still sent. The note now says "With a search text Civitai orders by relevance. The sort order you chose is
  applied here, to what has loaded.", and with base models ticked also "Base models are filtered page by page, so a page can
  bring few results." Nothing about the period: it was never measured.

### #44 review round 1, the page and the shell (2026-12-18)

- **A link could download a checkpoint as a LoRA.** The guard of #43 lived only in the single-model dialog. Now
  `RequestsAsync` refuses a model that is not a LoRA (`OfferRefusedException` with #43's sentence; for several models the
  dialog never ticks such a row, and a call per model would refuse it), and the card says "Not a LoRA" with its button off.
- **While the library opened every card offered "Download"** for LoRAs the user has (the session started with "nothing
  installed" and kept it when the read failed). "What is installed" now has three answers (known, not yet, cannot be); the
  cards and "Download {n}" offer nothing until it is known, a library that failed says its sentence, the session reads again
  when the library opens, and `RequestsAsync` refuses while it is not open. The dialog judges a handed-over offer again
  (`RefreshAsync`), as it judges a link.
- Only the dialog of several clears the selection; "Download {n}" opens it also for one model.
- A text handed over while the first start still read was lost; the start now searches the text current when it finishes.
- `keepScroll` takes the search's number: an old search's place is never put onto a new list.
- The tests pin Review Focus 1 for a new text, a filter change and a link: the running batch's token is cancelled, its late
  answer never shows, and "busy" is the new search's.

### #44 review round 2 (2026-12-18)

- **A LoRA installed meanwhile could be downloaded again.** `RequestsAsync` read the library only to see that it was open and
  judged with the caller's offer, made from the session's old snapshot (a page that came back showed its cards while a new read
  still ran). It now judges the asked versions with that read (`CivitaiOffers.IsInstalled`, the offers' own rule): the one
  version asked for refuses with `OfferProblem.AlreadyInstalled` ("{name} {version} is already in your library."), of several
  the installed ones are left out and named (`OfferRequests.AlreadyInstalled`). The page's one click shows the sentence and
  reads the library again; the dialog adds nothing then, says which, unticks them and judges its rows again, so its button
  names what a click adds (the plan had no rule for that case; this keeps "a count equals the list it names").
- **What is installed is one value** (`InstalledAnswer`, replaced in one step): the knowledge and the snapshot were two
  fields written one after the other on the thread pool. `InstalledIs` and `LibraryProblem` are gone; the page builds the
  cards and the notes from the one value it read.
- **"Still opening" only while the library opens:** it also showed beside "could not be opened".
- **A failed read with the library open stayed "Checking your library" for good** (the database never changes its status
  again, so nothing read again). It is tried again three times (250 ms, 500 ms, 1 s), then the new answer Unreadable says
  "What is installed could not be read: {reason}" with "Try again". A fourth knowledge value rather than reusing Unavailable:
  Unavailable is the library's own failure and has no "Try again".
- **A cursor of `true` or `false` read as the end.** The converter now fails on any token but text, a number and `null`; the
  item-by-item path makes that "Civitai's answer could not be read." The ported converter tests had no case for an odd token.
- **The dialog read the library once per model, twice** (opening and adding) and said "Asking Civitai" while it did.
  `ICivitaiOffers` has the plural `RefreshAsync(offers)` and `RequestsAsync(picks)`, one read each; the waiting line says
  "Checking your library" unless a link is looked up.
- **The box and the results could disagree after a start** when a text was typed during the start and the page was left and
  opened again with an empty box: the old page's continuation searched the typed text afterwards. Every path now ends with
  `SearchTheBoxText`, which compares with the box as it is (and is skipped for a page that went or a text still in its wait).
  The race the review named (a text handed to a start that had just taken its own, inside `Begin` on the thread pool) has no
  point a test can hold; the test holds the start and changes the text in that gap through the page instead.

### #45 LoRA Viewer versions (2026-12-18)

- **"Newer" is plain code** (`NewerVersion.Of` in `Downloads/Civitai/`, tested without Blazor): Civitai's order (the offers'
  newest first) within one base model, case ignored; a free or queued version above an installed one of its base model, and
  no installed one of that base model above it. A base model whose installed version Civitai no longer lists announces
  nothing; early access, paid and versions without a file or a base model never.
- `ICivitaiOffers.FindAsync(int modelId)` shares one private method with the link (same catch blocks, same
  `LibraryNotReady` rule); an id of 0 or less is `NotFound` without a call. No version is linked, so the offer's
  `LinkedVersionId` is the newest, as for a link without a version.
- `DownloadAsk.Folder` (init) and `DownloadPrompt.Ask(offer, askedBy, folder)` (blank is none): the dialog starts in that
  folder with sorting off and says "Beside the version you have." while both are as asked; after "Sort into subfolders" or
  another folder its usual sentences apply.
- **`LoraCivitaiVersions`** sits in the panel's detail branch under the base-model chips, above the version select: the
  banner (`div.lv-update`), a click's failure (`p.dl-error`), and the block "On Civitai" (`section.lv-civitai`, five rows,
  then "Show all {n}"). It injects `ILoraLibrary` as well, for `CardsChanged`. A new card cancels the question and drops a
  late answer; a new instance with the same key asks nothing; a refresh that answers a problem keeps the rows. The styles
  are the mockup's `.upd` and `.ver` as `.lv-update` and `.lv-ver`; the row chips share `.dl-ver .chip`'s rules.
- **The panel reads its detail again quietly on `CardsChanged`** and keeps the selected version by id. The version select's
  options are keyed by the version id: without the key Blazor rewrote the options in place when a new version came before the
  selected one, and the browser showed the new version selected while the panel showed the old one's files (found in the
  running app; bunit's markup cannot show a DOM selection, so the check in the app is its test).
- **The check in the running app** (headless, a scratch data folder and LoRA folder, anonymous, SFW mode): `epi_noiseoffset`
  (SD 1.5; v2-pynoise 19.5 MB, v2 77.7 MB, v1 39.1 MB). Civitai let the anonymous client download. The link of v2 through the
  search box and the dialog put v2 into the library; its panel showed the local part, then "Asking Civitai", then the three
  rows and the banner "A newer version is on Civitai: v2-pynoise" with "Download · 19.5 MB". At 1,440 and 1,000 px (sidebar
  open, panel 351 px) nothing overflowed. The click turned the button to "Downloading…" (which opens the panel), the footer
  showed the download, and without a reload the banner went, the row said "Installed", the select listed both versions as
  installed with v2 still selected, and both files lay in the same folder. "Download…" on v1 opened the dialog with v1 ticked,
  that folder and "Beside the version you have." A LoRA without a Civitai page cannot enter a scratch library without
  Civitai or the old app's database, so that case is covered by the tests only, as is a failing Civitai.

### #45 review round 1 (2026-12-18)

- **"Try again" could ask Civitai twice** (Blazor Server keeps a removed button's handler until the browser acknowledges the
  render): it does nothing while a question runs, and each time is a question of its own (a fresh cancellation), so an older
  answer that arrives late is dropped and never replaces good rows.
- **The test for Review Focus 1 could not fail** (one gate for both lookups: the first answer always landed first). The fake
  has a gate per lookup (`FakeCivitaiOffers.IdGates`); the first card's answer now arrives after the second card's rows.
  With the `IsCurrent` check removed (in a scratch copy) it fails.
- **Every queue or library event was a full read of the library**, side by side. The block judges again one read at a
  time, with at most one more after it (`BrowseSession.RefreshInstalledAsync`'s rule); the last event's state still shows.
- **With no LoRA folder in the settings** the dialog started beside a file said it "will not show in the LoRA Viewer", but
  then the library counts every file. The note now follows `LoraFolderMatcher`: none for no list or an empty list; a list
  whose folders are all off claims nothing, so there it stays.
- **The open panel kept the card instance of the double-click.** After a reload the page hands the panel the reloaded
  instance (same key); the panel keeps its state and focus and reads its detail again quietly with it, so a model row a
  download added to the card lists its version. The quiet read always uses the current card.
- Added tests: Review Focus 2 with a version inserted before the selected one (value, files and strip kept; the options'
  `@key` itself is seen only in the running app), and Review Focus 4 (with Civitai failing or asking to wait, the local
  part is whole).

### #46 Models and Hugging Face (2026-12-18)

- **`ModelKinds`, `ModelKindGuess` and `ModelFileHandler`** live in `Downloads/Models/` (namespace `…Downloads.Models`). That
  namespace hid the Browse tests' helper `Models(…)` (a `using static`), which is now `ModelList(…)`; the tests of the new
  folder are in `tests/…Downloads.Tests/Models/`. The queue has a `ModelFileHandler` per model kind (one that answers null):
  without one it ends a job "nothing in this build takes this kind of file". The queue's logic is unchanged.
- The proposal's word rule: a word counts when no letter of it touches a letter outside it (digits, `-`, `_`, `.` separate),
  so `t5xxl` is `t5` and `clipboard` is not `clip`; the folders of a path are read before the file name, each in the rules'
  order (text encoder, VAE, diffusion model, checkpoint). (Review round 1 of #54: a file name has no checkpoint rule any
  more, and its `clip` names a text encoder only as CLIP-L/G/H; folders keep these words.)
- **Civitai's enums got `fp8` (`CivitaiFloatingPoint`) and `GGUF` (`CivitaiFileFormat`), appended.** The tolerant converter
  reads an unknown word as the enum's first value, so an fp8 file was labelled "fp16" and a GGUF file "SafeTensor": a file
  label would have said a false thing. Other unknown words (nf4, e4m3, …) still read as the first value.
- `VersionOffer.Files` and `FileOffer` as planned; a LoRA lists its primary file (state = the version's). A model's file is
  Installed when a finished job has its key, InQueue while one is queued, else its version's state (Installed and InQueue of
  the version, which are its primary's, do not pass to the other files). `CivitaiOffers.FinishedKeys(snapshot)` is shared with
  Browse; `CivitaiOffers.IsModelType` says which Civitai types are models; `ModelStateOf` is `StateOf` for models.
- `NotDownloadedYetText` for "Other"/"Unknown" says "Studio does not download this type yet." (the plan's template would read
  "This is an other."). `CivitaiOffers.NoKindText` holds "Choose what kind of model this is.".
- **The LoRA Viewer's panel** offers "Download…" for a model's free version too, and opens its dialog without the "beside"
  folder (Review Focus 1): a model never goes into the LoRA folder of the card. The banner stays LoRA-only.
- The dialog: the kind select is `div.dl-kind` (its "could not tell" line `span.why`); a model's files are `label.dl-file`
  rows (not `.dl-ver`, so the version list stays the versions). "Change folder…" for a model opens the folder picker at once
  (the LoRA folders' menu would offer LoRA folders). The dialog of several is a models' dialog when its list has a model and
  no LoRA; a row of another sort there keeps the chip "Not a LoRA". Its "Goes to" for models has "Change folder…" as well.
- Browse: `BrowseTypes` got `AllModels`, `Checkpoint`, `Vae`; the side is the type (`BrowseFilter.IsModels`, `AllOf`). The
  session takes `IDownloads` (what is installed of a model). A model card is never "Checking your library" and never off
  because the library failed; its tooltip says "{version} into your folder for models". "Download {n}" counts a model only
  with a proposal (`BrowseCard.CanDownloadWithOthers`), so the count equals what the dialog can tick.
- **Hugging Face:** `HuggingFaceLink` (the port's `GetFileName` and `NormalizeResolveUrl` with their tests, plus `KindOf` and
  `Parse`) reads the link's text itself: `Uri` would fold a `..` away. A segment that decodes to `.`, `..`, empty or one with
  a slash is no file (the link is then a "repository" one). hf.co links are not read as file links. The HEAD's size is
  `X-Linked-Size`, and `Content-Length` **only for a 200**: measured, the redirect of an LFS file has `Content-Length: 1050`
  (its body), which would have been shown as the size. Its client is built in `AddStudioDownloads` on a
  `SocketsHttpHandler { AllowAutoRedirect = false }` with a 15 s timeout.
- The search box's group for a Hugging Face link is its own kind, `SearchKind.HuggingFaceLink` ("Hugging Face link"), placed
  right after the Civitai link (a shared kind would have headed an HF row "Civitai link"). The row reuses
  `SearchEntry.Model` (`CivitaiModelRef`, the link), so the box opens the dialog as for Civitai. `PageSearch.SetText` lets no
  HF link narrow a page, and `CivitaiSearchSource` offers no "Search Civitai for" an HF link (found in the running app).
- The dialog's Hugging Face branch: "Asking Hugging Face" while the HEAD runs; a problem is its sentence, with "Open on
  Hugging Face" for one that needs the terms accepted; the head is the file name and "{repository} · Hugging Face · {size}"
  ("Size not named"), then Kind and Goes to as for a model; the foot shows "–" for an unknown size.
- **The check in the running app** (headless, a scratch data folder with a scratch LoRA folder and model folder, no key, SFW
  mode). The model folder was written into the scratch settings file and shown by the Settings page ("Downloads go here"):
  its "Add folder…" needs Electron's folder picker, which a headless run does not have. Browse → "Models": 60 cards of
  checkpoints and VAEs (39 hidden by SFW mode), the type select "All model types", "Checkpoint", "VAE"; at 1,440 and 1,000 px
  with the sidebar and the panel open nothing overflowed. The VAE "Z-Image Turbo VAE" (159.9 MB; Civitai let the anonymous
  client download it, other VAEs asked for a login): one click, the toast "… is downloading to models\vae", the row
  "v1.0 · ZImageTurbo · SafeTensor · VAE · from Browse", done "Saved · checked · …", the file in `…\models\vae\` with
  Civitai's size, the card "Installed", nothing in the LoRA folder or the LoRA Viewer. After "Clear list" one more click on
  the card finished in about 4 s without a second file (the queue's hash rule). The dialog of "RealVisXL V5.0" listed its
  newest version's fp16 (ticked) and fp32 files with "fp16 · full · SafeTensor" and sizes, the kind "Checkpoint" and
  `…\models\checkpoints`; nothing was downloaded. The Hugging Face link of `comfyanonymous/flux_text_encoders`
  `clip_l.safetensors` gave the row "Download clip_l.safetensors from Hugging Face", the dialog with the name, "234.7 MB",
  the proposal "Text encoder" and `…\models\text_encoders`; it ran in the same panel ("… · Hugging Face · Text encoder ·
  from a link") and ended "Saved · checked" in `…\text_encoders\`. A FLUX.1-dev file link without a key showed the
  "accepted its terms" sentence with "Open on Hugging Face" (not clicked); the repository link showed "This link points to a
  whole repository. Paste the link of one file." It found one fault, fixed: the Civitai group offered "Search Civitai for"
  a Hugging Face link.

### #46 review round 1 (2026-12-18)

- **B1, a model's other files:** in the dialog a model's version can be ticked while any of its files is free; ticking it
  ticks its first free file (the primary when free). The file rows of a ticked version show every file; an Installed or
  InQueue file shows its chip and cannot be ticked. A version without a free file shows its chip as before. A version that
  can be ticked shows no chip of its own: its file rows say what each file is. LoRAs unchanged.
- **S1, a LoRA folder as a model's target:** allowed. A model's or a Hugging Face file's target (after the kind's subfolder)
  that is an enabled LoRA folder or inside one gets "This folder is inside one of your LoRA folders. Programs that read it
  may list the file as a LoRA." (`dl-outside`), also when the settings' model folder lies inside a LoRA folder. No refusal in
  `RequestsAsync`. The plan's constraint and `CLAUDE.md` now say: by the settings a model never goes into a LoRA folder; a
  folder the user picks is taken as it is, and the dialog says when it is inside a LoRA folder.
- **S2:** a model's file asked for again is refused "{name} {version} is already downloaded."
  (`CivitaiOffers.AlreadyDownloadedText`); LoRAs keep "… is already in your library.".
- **S3, a model's own file** (`ModelFile`): the first of the version's model files, the primary when it is one. State, size,
  name, the one click, the proposal and a request without chosen files use it; a version without a model file is NoFile; a
  primary ZIP is never downloaded as the model.
- **S4, the proposal:** `clip_vision` or `vae_approx` anywhere in the path or name, and `incl` / `including` in the name,
  propose nothing; the GGUF fallback proposes nothing for a name with `qwen`, `llama`, `gemma`, `mistral`, `instruct`, `vl`
  or `llm`.
- **S5, labels:** `CivitaiFileMetadata` keeps the words Civitai sent (`FpWord`, `SizeWord`, `FormatWord`, read with the
  tolerant string converter); `Fp`, `Size`, `Format` read from them exactly as before (an unknown word as the enum's first
  value), and `FpIsKnown` / `SizeIsKnown` / `FormatIsKnown` tell a label to leave an unknown word (nf4) out.
- **S6:** the type's word only for TextualInversion, Hypernetwork, AestheticGradient, Controlnet, Upscaler and MotionModule;
  every other type reads "Studio does not download this type yet.".
- **S7:** the Models side does not say "Your library is still opening: installed LoRAs are not hidden yet.".
- **S8:** the dialog finds a Hugging Face file in the queue by its key (`IHuggingFaceOffers.KeyOf`, the one place it is
  made) when the offer arrives and on every queue change: finished → "This file is already downloaded.", queued, running
  or paused → "This file is downloading.", Download off; a failed or removed job lets it be downloaded again.
- **S9, what the library holds of a model:** `FindAsync`, `RefreshAsync` and `RequestsAsync` read the library for models
  too; a model's file is installed when its version id or its SHA-256 is in it. A library that is not open is "nothing
  known" (`HeldNowAsync`), never a refusal or a wait; `OfferFor` uses the caller's snapshot, and Browse judges a model card
  with the session's snapshot. A version id the library holds makes every file of that version Installed; a SHA-256 only
  its own file.
- **S10, a wrong Hugging Face key: nothing changed.** Measured on 2026-12-18 with a made-up token (`hf_` and 30 random
  letters) on a public file (`comfyanonymous/flux_text_encoders`, `clip_l.safetensors`): the HEAD answered 302 with the
  file's headers, as without a token. Hugging Face does not refuse a wrong token on a public file, so there is no second
  try without it to build.
- **S11, links:** `hf.co` is read like `huggingface.co` (requests still go to huggingface.co); a pull request's revision
  (`refs%2Fpr%2F{n}`, or `refs/pr/{n}` followed by more path) is a revision, kept encoded in `ResolveUrl`; any other
  `refs` revision is no file; `/datasets/` and `/spaces/` links are `HuggingFaceLinkKind.Other` with "This link is to a
  dataset or a space. Studio downloads model files." (the search row and `FindAsync`).
- **Tests the review asked for:** the container's `HuggingFaceOffers` client answers a local 302 as it is and never asks
  the second host, with its 15 s timeout (Review Focus 4); `SdkFileTransportRedirectTests` runs the real transport against
  two local servers (70 MB, parts), with and without a refused part that makes the SDK renew the link: the key reaches the
  first host and never the second; a queue run with `Auth = HuggingFace` answered 403 with a key fails with Hugging Face's
  refusal sentence (Review Focus 3). These passed at once: they pin what already held.
- **Accepted as they are:** the card tooltip "{version} into your folder for models"; the heading "Hugging Face link";
  "Studio does not download this type yet."; a 429 or 5xx from Hugging Face reads "Hugging Face could not be reached.".
  **Known limit:** a model whose file was deleted on disk stays "Installed" until its row is removed from "Finished" (what
  is installed of a model is the queue's list, not the disk).

### #46 review round 2 (2026-12-18)

- **BIG 1, a library read that fails while the library is open.** `CivitaiOffers.ReadLibraryAsync` is the one read: "not
  open" (`InvalidOperationException`) keeps the library's sentence, any other failure (a `SqliteException` of a locked
  file, an `IOException`) is "Your library could not be read right now. Try again in a moment." (`LibraryUnreadableText`),
  and only the caller's cancel goes on as an exception. A model takes a failed read as "nothing known" (`HeldNowAsync`,
  `RefreshAsync`, `RequestsAsync` without a LoRA pick); a LoRA is refused (`OfferRefusedException`, `LibraryNotReady`) or
  answered `LibraryNotReady` with the sentence, also in a call that mixes a LoRA and a model.
- **The handlers:** `DownloadDialog`'s three click handlers (`DownloadAsync` for one model or LoRA, `DownloadSeveralAsync`,
  `DownloadFileAsync` for a Hugging Face file) catch every exception and show "The downloads could not be added: {message}"
  (before: three listed types). Browse's one click for a LoRA (`DownloadAsync`) and for a model (`DownloadModelAsync`) keep
  their refusal (toast with its sentence) and "folder gone" (the dialog) paths, and every other exception is the toast "The
  download could not be added: {message}" (before: two listed types). `LoraCivitaiVersions`' banner already caught every
  exception ("The download could not be added: …" under the banner, the rows judged again). The dialog's opening and
  refresh already turned any exception into "Civitai could not be reached.".
- **SMALL 1:** the library's version id marks only the version's own file (`ModelFile`); another file is installed by its
  own SHA-256 or its own finished job.
- **SMALL 2:** a model's file is Installed, InQueue, else Paid or EarlyAccess by its version's access, else Free; an
  early-access or paid version's other files never read Free and cannot be ticked.
- **SMALL 3:** `InstalledVersion.FileId` (null for a LoRA). A refused model file's sentence names the file when its version
  has more than one model file ("{name} {version} · {file} is already downloaded."). The dialog shows each sentence once,
  unticks only the refused files (a LoRA: its version), and adds the free ones with the same click when at least one request
  came back; then it reports them as added like any click (the layout closes it and says how many were added).
- **SMALL 4:** a folder rule wins over "bundled" (`checkpoints/…_incl_clips…` is a checkpoint); a GGUF's language-model
  words take the proposal away only without a whole part `image` (Qwen-Image GGUFs are diffusion models); `mmproj` is a
  language-model word.
- **SMALL 5:** `HuggingFaceOffers.KeyOf` writes the repository in lower case; the path keeps its case.
- Left as it is: `SdkFileTransportRedirectTests` and its 70 MB (the SDK's part threshold is internal).

### #46 review round 3 (2026-12-18)

- **F1, proposals for real file names** (`ModelKindGuess`): in the file name a rule word right after a digit does not
  match (`sd_xl_base_1.0_0.9vae` is no VAE; folder names keep the old rule); `with`, `baked` or `no` right before `vae` is a
  bundled file; `visual` is no kind; a `checkpoint-<digits>` folder is not the Checkpoint rule. `FromFile` and
  `FromCivitai` take the file's size (`long? sizeBytes`; the Hugging Face offer passes its HEAD's size, the Civitai offer its
  own file's): a VAE proposal is dropped when the size is known and above 2 GB (`LargestVae`); nothing else uses it. The
  reviewer's 46 real names are `ModelKindGuessTests.RealNames`; before the fix five of them failed (`sd_xl_base_1.0_0.9vae`,
  `sd_xl_refiner_1.0_0.9vae`, `…_visual_fp16`, `Realistic_Vision_V5.1-inpainting_with_vae`,
  `checkpoint-1000/pytorch_lora_weights`).
- **F2:** the library's version id marks the version's own file only when none of the version's model files is held by its
  hash; when one is, only the files whose own hash is held count.
- **F3:** the dialog's `OnAdded` carries `DownloadsAdded(Count, LeftOut)`, and so do `DownloadPrompt.ReportAdded` and its
  `Added` event (Browse uses the count). After a partly refused click the layout's notice reads "{n} downloads added." (1:
  "1 download added.") and the left-out sentences, each once; without any it is as before. A click that adds nothing leaves
  the dialog open with its error lines.
- **F4:** `LibraryNotOpenException : InvalidOperationException` (Data, `Library/`) is what `LoraLibrary`'s "unless ready"
  guard throws, with the same sentences. `CivitaiOffers.ReadLibraryAsync` keeps the text of that type only; any other
  failure (a disposed context's `ObjectDisposedException`, another `InvalidOperationException`) is
  `LibraryUnreadableText`. `BrowseSession.ReadInstalledAsync` shows the library's sentence as "Unavailable" only for that
  type; any other failure is tried again and then "What is installed could not be read: {reason}" as before (round 2 of
  #44 decided that line names the reason). `LoraDownloadHandler` is unchanged: its row line "The file is saved, but Studio
  could not add it to the library: {reason}" names any failure's reason by design (#43), it does not present it as "not
  open". The LoRA Viewer's block shows the offers' answer, so it follows `ReadLibraryAsync`.

### #46 review round 4 (2026-12-18)

- **BIG 1, a Civitai "Checkpoint" that is only a diffusion model:** `ModelKindGuess.FromCivitai` takes the base model of the
  version whose file is judged (`CivitaiOffers.Offer` passes the newest version with a model file) and proposes Checkpoint
  only for a whole-checkpoint family (`IsWholeCheckpointFamily`: the name starts, case ignored, with `SD 1`, `SD 2`, `SDXL`,
  `Pony`, `Illustrious` or `NoobAI`, except `Pony V7`, which is AuraFlow-based). A GGUF stays a diffusion model, a VAE a VAE; anything else proposes nothing, so
  Browse's one click opens the dialog, its "Kind" starts at "Choose what it is…", and the dialog of several cannot tick the
  row. Of the bundled catalog's names the rule covers SD 1.4, SD 1.5, SD 1.5 LCM, SD 1.5 Hyper, SD 2.0, SD 2.0 768, SD 2.1,
  SD 2.1 768, SD 2.1 Unclip, SDXL 0.9, SDXL 1.0, SDXL 1.0 LCM, SDXL Distilled, SDXL Hyper, SDXL Lightning, SDXL Turbo,
  Pony, Illustrious and NoobAI; every other name (Pony V7, SD 3 and SD 3.5 …, Stable Cascade, SVD, Flux, Qwen, Wan, Hunyuan,
  Chroma, HiDream, LTXV, ZImage, Anima, Kolors, Playground, PixArt, AuraFlow, Lumina, Mochi, CogVideoX, Other, …) gets none.
  The test fixture's checkpoint is now SDXL 1.0 (it was ZImageTurbo, which proposes nothing now).
- **BIG 2:** `vit` and OpenCLIP (`open` right before `clip`, any separators) are no kind.
- **SMALL 1:** a folder is the Checkpoint rule only when its whole name is `checkpoint` or `checkpoints`; round 3's
  training-step rule is folded into it, and the round-3 row `checkpoints-1000/model.safetensors` now proposes nothing.
- **SMALL 2:** `ModelKinds.FileEndings` and `IsModelFile` are the one list of model file endings; `CivitaiOffers.ModelFiles`
  and `FromFile` use it, and a file that is not a model file gets no proposal.
- **SMALL 3:** `LargestVae` is 4 GB.
- **The reviewer's 171 names** are `ModelKindGuessTests.RealNamesRoundFour`, with what Studio proposes; a comment names
  ComfyUI's folder where Studio proposes nothing. 15 rows failed before and pass now. Two rows keep an answer the reviewer
  marked wrong, because the decisions keep it: `ace_step_transformer/diffusion_pytorch_model.safetensors` proposes
  DiffusionModel (the `transformer` folder rule stays), and `anything-v4.5-vae-swapped.safetensors` with an unknown size
  proposes Vae (only the size can tell it from a VAE).
- The two test classes that start local `HttpListener`s run one after the other (`LocalListenersCollection`) and never take
  one port twice: the container-client test failed once in a full run while the 70 MB transfer test ran beside it.

### #54 the kind of each version (2026-12-18)

The fifth and last review of #46 found one big fault and four small ones; all fixed in one PR.

- **A kind per version** (the big one): the kind was worked out once per page, from the newest version, so a page with an
  SDXL version (newest) and an older Flux version proposed "Checkpoint" for both, and a pasted link (or the LoRA Viewer's
  "Download…") to the Flux version opened with "Checkpoint" and Download on. `VersionOffer.ProposedKind` is now the
  version's own file's, judged with its own base model (`CivitaiOffers.ProposalOf`, in `ModelVersionOffer`).
  `ModelOffer.ProposedKind` stays and is the newest version's: the cards, Browse's one click and the dialog of several use
  only that version, and still open the dialog when it has no proposal.
- **A kind per file:** `FileOffer.ProposedKind` is each file's own (a GGUF beside a checkpoint is a diffusion model; on a
  Flux page the GGUF is proposed while the safetensors is not). `RequestsAsync` without a chosen kind takes each asked
  file's own proposal (a version's own file proposes the version's kind) and refuses the call when one has none, with the
  existing "Choose what kind of model this is." and before the library is read. The kind and the target are now per file.
- **The dialog's "Kind"** starts at the proposal the ticked files share; when they differ or one has none it starts at
  "Choose what it is…", with Download off and "Studio could not tell what kind of model this is.". It follows the ticks
  (a version, a file, a refused file unticked) until the user picks a kind; from then on it stays the user's
  (`DownloadDialog.FollowTicks`, `_kindChosen`). With nothing ticked it stays as it was; at the opening it is the linked
  version's own proposal. No new sentence. (Review round 1 of #54: the pick holds only until a file of another proposal is
  ticked, and differing proposals get a sentence of their own.)
- **The files of a version:** on a Checkpoint page, `CivitaiOffers.ModelFiles` leaves out a file whose Civitai type
  (`CivitaiModelFile.Type`) is `VAE`, `Negative`, `Config`, `Training Data` or `Archive`, case ignored: ticked, a version's
  VAE went into `checkpoints`. A VAE page keeps its files. (Review round 1 of #54: Civitai has more file types, and the
  ones that are no model are left out on every page; see that section.) `ModelFiles`, `ModelFile`, `IsDownloaded` and `ModelStateOf` take
  the page's type (`BrowseVisibility.Judge` passes it). In this repository only `Model`, `Training Data` and `Archive`
  occur as file types; the other three names are the issue's, not checked against Civitai (no call to it was made).
- **`ModelKindGuess.LargestVae`** is 3,500,000,000 bytes: a whole SD 1.5 checkpoint is 4,265,146,304 bytes ("4.27 GB"),
  under 4 GiB, so the old limit let it be proposed as a VAE by its name. Wan 2.2's VAE (2.82 GB) stays a VAE. (Review
  round 1 of #54: by its name alone a VAE ends at 1.5 GB; Wan 2.2's 2.82 GB `.pth` stays a VAE only in a `vae` folder.)
- **`ella`** is no kind (`ella-sd1.5-tsc-t5xl.safetensors`, an adapter, was a text encoder).
- **A clear name in a checkpoints folder:** a file name that clearly names a text encoder or a VAE wins over a folder named
  `checkpoint` or `checkpoints` (`checkpoints/t5xxl_fp16`, `checkpoints/sdxl_vae`: the review's two "WRONG?" rows, decided
  in the issue). "Clearly" is the file name's own rule word (after a digit it does not count), not a bundled file, and for
  a VAE not a size above `LargestVae` (review round 1 of #54: `LargestVaeByName`, and `clip` only as CLIP-L/G/H); a name
  that says a diffusion model stays a checkpoint there. Any other folder still
  wins over the name.
- **The review's extra names** are `ModelKindGuessTests.RealNamesRoundFive` (78 file names: real ones and made-up edge
  cases, sizes in bytes). Rows that keep or get another answer than the review's table: `big_vae.safetensors` at 3.9 and
  4.1 GB propose nothing (the table was written for the 4 GiB limit); `checkpoint.safetensors` stays Checkpoint (the table
  wants none; the file name's checkpoint rule of #46 is not part of the issue; review round 1 of #54 decided for none).
- **Tests:** `CivitaiOffersModelKindTests` and `DownloadDialogModelKindTests` (the real offers in the dialog) from the
  reviewer's scratch tests, turned around; `ACheckpointOfAWholeFamily_ProposesCheckpoint_ByTheVersionItsFileComesFrom` has
  versions of two families (`CivitaiFixtures.Checkpoint(olderBaseModel:)`); `ModelRequests_WithChosenFiles_AskForThoseFiles`
  sends the GGUF to `diffusion_models`; Browse's one click on a page of two families. `FakeCivitaiOffers` takes each file's
  proposal as the real offers do.

### #47 Waitlist (2026-12-18)

- **`CivitaiWaitlist`** (not `Waitlist`: a class of the namespace's name, `…Downloads.Waitlist`, would hide it from its own
  callers) implements `IWaitlist` as planned. Its options (`WaitlistOptions`: file, clock, the old list's place, a hook that
  refuses saves for tests) are internal; `AddStudioDownloads` builds it by hand, as the queue. Every change, check and
  download waits for the start (and begins it when nothing did), so no change can write over a file that was not read yet.
- **The old app's list is found by the library import's rule:** `OldAppFileBeside(ILegacyImportService.ResolveSourcePathAsync())`,
  the folder above the database's (`…\DiffusionNexus\Data\Diffusion_Nexus-core.db` → `…\DiffusionNexus\civitai-waitlist.json`).
  A scratch `DIFFUSIONNEXUS_STUDIO_DATA` alone does not move the old database's default (it never did for the import), so a
  test run names a scratch `legacyDatabasePath`. An old status Studio does not know reads as Waiting. An own file that cannot
  be read counts as "old list read" (Studio writes its file only after reading the old one), so the old list never brings
  back what was removed since.
- **The notes:** the old app's follow note ("This version is gone; the same file is now on Civitai as …") is recognized as
  a follow note too. A followed file that was gone again and is checked once more keeps one " That one is gone too.". A file
  followed to a version the list got during the same check is Gone with "… which is already on your waitlist." instead of a
  second entry. Where Civitai names no model name for the followed version, the note says "model {id}".
- `OfferPick.Sha256`: the file by that hash is taken only when it has its own address (the version's address downloads the
  primary's bytes); its hash also counts for "installed", and the payload's file is that file
  (`CivitaiLoraMapper.ToLora(model, version, file)`).
- "Download" asks for the model with the gateway's cached model dropped (`InvalidateModel`): a followed version may be new
  to an older cached answer. "No LoRA folder" is found with `TargetDirectoryAsync` before the requests are made, not from an
  exception's text.
- **Texts not in the plan:** "The waitlist could not be read. Its file is kept." (start) and "The waitlist could not be read
  and was set aside." (after the first change); "It is no longer on the waitlist." (a Download whose entry went meanwhile);
  "The download could not be added: Civitai no longer lists this version." / "… Civitai lists no file for it."; "It is
  still in early access: no end date named." (the plan's "… no end date named." read with its first half); the footer
  part's tooltip "Show the waitlist". After "Download all free ones" the sentences of those that stayed show once each above
  the rows (the rows' own sentence belongs to their own button).
- SFW mode hides an NSFW entry in the tab as it hides an NSFW job ("N hidden by SFW mode"), and the tab's count and the
  footer's "now free" count only what shows: the panel's rule for every list.
- `TimeProvider` is registered once (`TryAddSingleton(TimeProvider.System)` in `AddStudioDownloads`); the rows, the button
  and the Browse page's toast read "now" from it. A row's "Free in 5 hours" is worked out when it renders: it does not count
  down by itself while the panel stays open (the clock renders it when a date passes).
- **The check in the running app** (headless, a scratch data folder with a scratch LoRA folder, a scratch
  `legacyDatabasePath` and a scratch `waitlist.json` with `"oldAppRead": true`; no key; SFW mode). The LoRA Viewer showed
  "No DiffusionNexus library found at E:\Temp\…\oldapp\Data\Diffusion_Nexus-core.db": the import's rule named the scratch
  path, and that folder was never created. Browse (Newest, every "Show" tick on) had two early-access cards; "Maystorm -
  Marvel Comics (Anima)" read "Wait 7 days" with the tooltip; the click toasted "… v1.0 is on the waitlist: free in 7 days"
  with "Show", the button turned "On the waitlist", the badge stayed; "Show" opened the tab with "Waitlist 1", "1 LoRA",
  "Check dates" and the row "v1.0 · Anima", "Free in 7 days". At 1,440 and 1,000 px with the sidebar and the panel open
  nothing overflowed. "Check dates" read "Checking…" and was off, then on again; the row kept its date and `lastCheckedAt`
  was set. With the scratch date set to yesterday, after a restart the footer said "1 now free"; its click opened the tab
  ("1 free" in green) with "Free now · 87.6 MB" and "Download"; the click read "Checking with Civitai…", nothing was queued,
  the row said "Free in 7 days" and "It is still in early access: free in 7 days.", and the file had Civitai's date again.
  An entry for epi_noiseoffset v2-pynoise (model 13941, 19.5 MB, free) dated yesterday: "Download" queued it ("from
  Waitlist"), it left the list, and it ended "In your library · checked" in `…\loras\SD 1.5\Tool`. "Remove from the
  waitlist" emptied the list; after a restart it stayed empty.

### #47 review round 1 (2026-12-18)

- **A removed old entry could come back** (big): the unreadable `waitlist.json` was moved aside before the new list was
  written; a write that then failed left no file, `oldAppRead` was lost, and the next start read the old app's list again.
  The file is now **copied** aside (`CopyAside`, once per start) and the atomic write replaces it; a failed write leaves the
  original in place, so the next start still finds it unreadable and reads nothing of the old list.
- **An old entry could show an NSFW picture in SFW mode** (big): the old app stored the version's first picture whatever
  its rating and marked an entry NSFW only for a page without a safe picture. `WaitlistFile` keeps the picture only for an
  entry marked NSFW; any other shows its icon. A check that Civitai answers fills a missing picture with
  `CivitaiOffers.PictureOf(version, isNsfw)` (`CivitaiNsfw.SelectPreview` on the answer, small as the offers make it): never
  an NSFW one for an entry that is not NSFW; a gone version leaves it empty.
- **"Download all free ones" downloaded what SFW mode hid:** the panel calls `DownloadAsync` for each free entry it shows,
  in its order. `DownloadAllFreeAsync` stays on the interface for callers without a mode.
- **Where the old list is:** `CivitaiWaitlist.OldAppFile(databasePath, ownDataFolder, localAppData)` (was
  `OldAppFileBeside`). The old app's folder is the one above a database in a `Data` folder, else
  `%LocalAppData%\DiffusionNexus` (the old app writes its list there whatever its database's place). **A run with a data
  folder of Studio's own** (`StudioPaths.HasOwnDataFolder`, the same rule `StudioPaths` uses for the folder,
  `IsOwnDataFolder`) **never reads the list from that usual place**, whatever its settings say (compared as full paths,
  case and trailing separators ignored): the first order of the rules let the `Data` rule find the owner's list through
  the default database. A scratch `…\Data\…` database still gives the scratch folder above it. A test run needs no scratch
  `legacyDatabasePath` for this; the scratch `waitlist.json` with `"oldAppRead": true` stays as a second guard for checks.
- **The time left counts down:** the tick compares `(VersionId, State, WaitText.Left)` and raises `Changed` when the words
  changed (at most once a minute, in the last hour); `WaitlistRow` renders again when the words it would show differ
  (`ShouldRender` compares entry, busy, sentence and words), `WaitButton` when its text differs.
- **The one-call guard follows a followed file:** a download call runs on a `TaskCompletionSource` registered under its id;
  the step that applies a follow registers it under the new id too, so a click on the new row joins it. Every id is freed
  before the callers hear the answer.
- **The sentences:** `WaitlistDownload` has `VersionId` (the entry's after the call). The panel owns the calls (`Busy`,
  `Said`, `OnDownload` on `WaitlistRow`) and shows a sentence under the row of that id, for one "Download" and for "Download
  all free ones" alike, until that entry changes; none for Gone and Paid. The combined notice above the rows is gone.
- Added: Review Focus 6 whole (twenty entries, some refused with "too many requests", some held: never more than three in
  flight, each ends with a state, dates kept, the button free again). Accepted as they were: the green "{n} free"; a
  followed file refused as already installed leaves the list; an old list that cannot be read counts as read.

### #47 review round 2 (2026-12-18)

- **"Download all free ones" showed no busy state after the first row:** the panel renders the moment a row's call is
  registered (after an await nothing else did), and the button is off and reads "Downloading…" while its run lasts, also
  once fewer than two are free.
- **A card's "Wait 5 hours" did not count down:** the time shows only for a version that is not on the list, and the tick
  raised `Changed` only for entries that are. `IWaitlist.Ticked` is raised on every tick of the one-minute clock (not on
  the UI thread; it asks nobody, saves nothing); `WaitButton` renders again on it when its text differs. `Changed` keeps its
  rule.
- **Where the old list is, once more:** a normal run always reads `%LocalAppData%\DiffusionNexus\civitai-waitlist.json`
  (looking beside a backup database in another `Data` folder found nothing there and then counted the list as read for
  good). The `Data` rule applies only in a run with its own data folder, which still never reads the usual place.
- **Odd spellings:** in a run with its own data folder a database path that is not plain and local gives no old list: two
  separators at its start (`\\server\…`, `\\?\…`, `\\.\…`, `//…`), relative (`old\…`, `C:old\…`, `\old\…`) or
  blank. A junction to the usual place is accepted as it is (only someone writing a test run's settings can make one).
- **The test of "copied aside once" could not fail for what it named:** it now makes the write fail after the copy for three
  saves (a folder where the temp file goes) and asserts one `.unreadable` file and the original in place, then a working
  write with still one copy. With `_setAsidePending = false;` removed (in a scratch copy) it fails: three copies.

### #48 Recipe (2026-12-18)

- **Carried over, not rewritten:** the old app's readers, scan, tracer, matcher, merge, status, store and loading service
  are in `Downloads/Recipes/` with their tests (also the tracer's three test files, the zTXt test of `PngChunkReader` and
  three of the A1111 parser's tests). Every ported test passed unchanged in its expectations. Left behind: the Distiller's
  formatter, so one assertion of `ComfyUiPromptTracerCustomSamplerTests` (the A1111 label) and the two round-trip tests;
  the store test's log assertion (Studio has no log). `ImageGenerationData` and `LoraInfo` are internal here.
- **Where the logic differs from the old code:** the log lines are gone; `RecipeStore` has no `DefaultRoot` (the old app's
  own folder); `RecipeStatus.Compute` takes `InstalledLoras` and judges a version by the offers' rule
  (`CivitaiOffers.IsInstalled`: the version id or its downloadable primary file's SHA-256; the old index took any file's);
  `HasFileHashPrefix` moved onto `RecipeStatus`. The service's picture download writes into a file it opens before the
  request (it opened it after the status check), and a failed request deletes the staging folder as before.
- **`ICivitaiSiteClient`** (Civitai project): two clients, the page data's never redirected. A picture address is taken when
  it is https and the name before the top-level one is "civitai" (stricter than `CivitaiLinkQuery`, which also takes
  `civitai.example.com`). Its sentences: "The address is not one of Civitai's picture addresses." and "Civitai did not send
  the picture within 2 minutes." (they show inside "Could not download the original image file (…).").
- **`Recipes`**: the loads are shared per picture with a count of callers; one caller's cancel does not stop another's
  load. The reason in "Could not refresh … ({reason}). Showing the saved copy." is the problem's sentence without its full
  stop. `Recipes.RetryFailedAsync` writes through `RecipeStore.Update`, so a recipe deleted meanwhile is not brought back.
- **The search box:** `SearchEntry` has a `Detail` (the row's quieter second text, `.sr-detail`). The picture row is in the
  "Civitai link" group (the mockup said "Civitai picture"), is marked first on every page, and choosing it clears the
  search (`PageSearch.Clear`) and opens `/recipe/{id}`. A picture link never narrows a page (`PageSearch.SetText`),
  also on Browse Civitai.
- **The page:** the right column has "LoRAs and models used" above "Generation data", as the mockup has it. "Size" is the
  picture's size as Civitai names it. A prompt over 300 characters shows four lines and "Show all". An empty negative
  prompt (image 65653762 writes "Negative prompt: " with nothing after it) reads "none given". "Open on Civitai" opens the
  recipe's own address (civitai.red for an NSFW picture, as the app opens NSFW pages). Texts not in the plan: "This
  picture is not rated. In SFW mode Studio does not show its recipe." (an unrated picture; "rated unrated" read badly),
  "No file" (a version without a file), the offers' "This is a textual inversion. Studio does not download these yet." for
  a resource that is neither a LoRA nor a model Studio downloads, the foot's "Checking your library" while the library
  opens and the library's own sentence (with "Try again" when it could not be read) when it cannot be known, the refusal
  of several versions installed meanwhile ("… is already in your library." each, nothing added). The page uses the real
  offers in its tests (the fake's `OfferFor` throws).
- **The check in the running app** (headless, a scratch data folder with a scratch LoRA folder, a scratch
  `legacyDatabasePath` and a scratch `waitlist.json` with `"oldAppRead": true`; no key; SFW mode; safe pictures only):
  the example 143992601 is rated PG and showed in SFW mode: "Open its recipe · Picture 143992601 on Civitai" in the "Civitai
  link" group, Enter opened the page and emptied the box; the five LoRAs with weights 3, 0.5, 1, 0.65, 1, the checkpoint
  with its own "Download…", the source note "… (settings text; LoRA weights from the ComfyUI workflow)", the zeroed negative.
  At 1,000 px with the sidebar and the panel open the two columns overflowed; fixed with a container query (one column
  under 760 px of page). Pasted again: the saved copy in 0.06 s with "Asking Civitai", the fresh one 0.2 s later. Image
  65653762 (two Flux LoRAs, 40 MB): "2 downloads added"; one LoRA needed a key ("Civitai wants a key for this download.")
  and went back to "Missing", the other ended "Installed". Image 69852268 (one 8.4 MB SDXL LoRA, a paid checkpoint with
  "Paid" and "Open on Civitai", an unlinked LoRA): "1 download added", the row turned "Downloading", then "Installed" without
  a reload, and the foot "Nothing left to download". Image 152581876 (a re-saved file): the no-data sentence with
  "… still comes from Civitai, so the LoRAs can be downloaded.", the LoRA with "weight unknown".

### #48 review round 1 (2026-12-18)

- **A model never waits for the library:** `RecipeRows` marks only a LoRA's row "Checking your library"; a model Studio
  downloads is judged at once with nothing of the library and the queue's finished downloads (the offers' rule), while the
  library opens, is unavailable or cannot be read, so its "Download…" is there.
- **SFW mode and an NSFW model in a safe picture's recipe:** `RecipeRow.IsNsfw` is `CivitaiNsfw.IsCardNsfw(model)`; the page
  filters the rows through `ContentRules.Filter` and says "{n} hidden by SFW mode" under them. The hidden ones are neither
  rendered, ticked, counted nor downloaded. When every row is hidden the box stays with that line (not "Civitai lists no
  resources"). A failed resource and an unlinked LoRA stay.
- **The picture's address:** `IsPictureAddress` takes https on `civitai.com`, `civitai.red` and names under them, case
  ignored; no IP address, trailing dot, user part or port other than 443.
- **Redirects, measured** (2026-12-18, anonymous, no key, redirects not followed, headers only) on the picture addresses of
  143992601, 69852268 and 65653762, as the API names them (`image.civitai.com/…/original=true/….jpeg`): each answered **301**
  to `https://blobs-b2.civitai.com/file/blobs-managed-public/…`, which answered 200 with the file (image/png 2.4 MB,
  image/jpeg 224 KB, image/png 8.3 MB). Only Civitai's own host, so the rule is the plan's first branch: the pictures'
  handler has `AllowAutoRedirect = false`, the client follows 301, 302, 303, 307 and 308 by hand, every hop checked by
  `IsPictureAddress` ("Civitai sent the picture's address on to another site."), at most 5; the sixth is refused with
  "Civitai sent the picture's address on too many times." (a sentence the coordinator did not give). A relative `Location`
  is taken against the hop's address.
- **The size:** at most 200 MB (`CivitaiSiteClient.PictureLimit`). A `Content-Length` above it is refused before the body is
  read; the copy goes chunk by chunk and stops before the chunk that would pass it. Both say "the picture is larger than
  200 MB" inside "Could not download the original image file (…)."; the service deletes the staging folder as for any failed
  download. The limit is a constructor argument so the service's tests use a small one (the sentence names 200 MB all the
  same).
- A prompt that was read and is empty reads "none given", one not read "unknown" (as the negative prompt).
- Accepted as they are (coordinator): "The download could not be added: {message}"; the foot's "Download" when nothing can
  be downloaded; civitai.red for an NSFW picture's "Open on Civitai"; the long prompt's four lines; the one column when
  narrow; `RecipeStatus` judging by the version id or the primary file's hash.

### #49 Recipes page (2026-12-18)

- **The groups:** the shared grid draws them (`SelectableGrid.HeadingBefore`, owner's choice after the first stop): a heading
  across the row before a group's first card, never an item (since review round 1 the heading and its cards are a
  `role="group"` labelled by it), so one grid and one selection model span the day groups. A
  grid without the parameter renders byte for byte as before (`WithoutHeadings_TheGridIsAsBefore`). The selection model
  could not be shared by several grids (each grid's `SetItems` replaces the visible list), which is why.
- **The list is plain code** (`RecipeList`, `RecipeDateGrouper`); `RecipeList.Missing` takes "now" (early access is judged
  by `TimeProvider`). `OldAppRecipesResult` carries `CopiedIds` (the page is told of each) and `OwedIds`.
- **The old app's folder rule is one method**, `OldAppFolder.Find`, used by the waitlist (`CivitaiWaitlist.OldAppFile`,
  name and tests unchanged) and the recipes (`OldAppRecipes.OldRoot`).
- **Owed recipes** (owner, after Task 1): the marker `old-app-recipes-read` lists, one per line, the ids still to bring over
  (since review round 1: written before the first copy, each id taken off as it is settled; a copy that failed for a passing
  reason stays on it); the next start tries only those and drops one the old folder no longer has. An empty marker: done.
  Since review round 2 the first marker also leaves out `old-app-recipes-not-wanted`, the ids deleted or saved in Studio
  while there was no marker yet.
- **A newer Studio's recipe** has the broken card's title "Recipe could not be read" and the byline "Made by a newer
  version of DiffusionNexus Studio". A broken recipe whose folder is gone is dated "now".
- **Small pictures:** `RecipePreviews` makes them `DatasetPreviews`' way (SkiaSharp, 480 px WebP) in `cache\recipes`,
  served by `/recipes/pictures/{id}?size=thumb`; no small picture is a 404, never the original.
- **The day changes:** `RecipesSession` relabels and regroups at local midnight (one `TimeProvider` timer) and when the page
  is shown, without reading the store.
- **Opening:** the card's title (a tile tool, with the star) opens the recipe on a click, a double-click on the tile opens
  it too; the grid's clicks select. One `TileTool` per card holds both buttons.
- **Texts not in the plan:** the confirm button of both questions is "Delete"; "1 of them is an NSFW recipe that SFW mode
  hides." (the singular of the plan's sentence); "Download missing LoRAs" without a number while the library is not known
  (its title then "Checking your library"); "No picture" also on an unreadable card; the page's first read shows the
  library pages' "Loading"; a failed keep or delete the service did not say itself reads "Could not change the recipe: …" /
  "Could not delete {N recipes}: …"; the recipe page's star problem uses the same sentence. The search note is the shared
  one ("1 of 6 recipes matches …").
- **The check in the running app** (headless, a scratch data folder, a scratch `legacyDatabasePath`
  `E:\Temp\studio49\oldapp\Data\Diffusion_Nexus-core.db`, a scratch `waitlist.json` with `"oldAppRead": true` and the
  marker in the scratch `Recipes` before the first start; no key; SFW mode; pictures rated PG only): six pictures from
  `images?nsfw=None` (152024191, 152001647, 151923281, 152113885, 151947708, 152099386) each opened their recipe ("←
  Recipes") and the page listed them under "Today · 6 recipes" with status lines; two more (13147295, 28785255) were pasted
  for small LoRAs. Starred two: "★ Kept 2", and after a restart all eight there with the same two kept. "velvet" (a prompt
  word) and "Zoom Slider" (a LoRA name) narrowed to one card each; clearing brought all back. Opened from Kept: "← Back to
  Kept" with "★"; Back gave the Kept view. A recipe opened from History at 376 px of scroll came back at 284 px: the
  cards' `content-visibility` estimate; removed, it came back at 376 px. "Download missing LoRAs (3)" for the two SD 1.5
  recipes (Add More Details shared): "3 downloads added", the panel with the three rows, and both cards turned "Ready: all
  LoRAs are here" without a reload. "Clear history…": "Delete all 6 recipes in History? This frees 12.4 MB. Kept recipes
  are not touched."; after Yes "History 0", "★ Kept 2", "2 recipes · 19.9 MB on disk". A made-up old app folder with two
  of the cleared recipes (one marked kept) came over at the next start (History 1, Kept 3, the kept one kept), the marker
  empty, and the made-up folder's names, sizes and write times were unchanged.

### #49 review round 1 (2026-12-21)

- **Deleted recipes came back (F1, F2).** The marker was written only at the end of the copy: an import that did not finish
  (closed, crashed, cancelled) left none, and the next start copied everything again, a recipe deleted meanwhile too; an
  owed id pasted and deleted in Studio came back as well. **The marker is now the one truth of what is still to bring
  over:** at the first start the ids of the old folder that Studio does not have are written to it **before** anything is
  copied (a first marker that cannot be written copies nothing: "no marker" means "nothing copied yet"); each id leaves it
  the moment it is settled (copied, already there, no `recipe.json`, old folder gone); a copy that failed for a passing
  reason stays on it. An interrupted run leaves a marker that names exactly the rest. **A delete takes its ids off the marker
  first** (`RecipeStore.Delete`, the store owns the folder the marker lies in); one the marker names that cannot be taken off
  is not deleted and the delete says why (since round 2 without a path: "Studio could not update its list of old recipes
  right now. Try again in a moment."; and while there is no marker yet the delete puts its ids on a not-wanted list, see
  round 2). One static lock (`OldAppRecipes.MarkerGate`) guards every read-change-write of the marker (since round 2 a lock
  file across processes too); the importer's "still on the marker? target there? move the staged folder in, take the id
  off" is one step under it, so a delete in between wins. Files are never copied under it.
- **A half-failed delete left a broken card (F3).** `Directory.Delete` removed `recipe.json` and stopped at a picture another
  program held. **A delete now moves the folder aside first** (`.staging\{id}-{guid}`, one rename on the same volume: all or
  nothing), then deletes it there. A move that fails leaves the recipe whole and says why (since round 2 the move is tried
  patiently, and an open file is said without a path). A moved-aside folder that cannot
  be deleted is gone for the user (deleted, its bytes freed, never listed or counted: `.staging` is no picture id) and the
  store's day-old cleanup removes it at a later start.
- **A failed first read said "No recipes yet" (F4).** `RecipesSession.ListProblem` holds why the last read failed; `HasList`
  means a read succeeded. A first read that failed shows only "The recipes could not be read: {reason}" with "Try again"
  (no cards, no counter, no History/Kept numbers); a later one keeps the last good list and shows the line above it.
- **The numbers did not add up in SFW mode (F5).** The counter still names every recipe and their size (the disk's truth;
  "Clear history…" deletes hidden ones too) and, when the mode hides any in either view, ends "· {n} hidden by SFW mode":
  History + Kept + hidden is its number, with or without a search. The per-view hidden line stayed as it was (since round 2
  it names its view: "1 NSFW recipe in History hidden by SFW mode").
- **A star click during another action was lost (F6).** While the page is busy every star is disabled (`RecipeCard.Busy`,
  part of its `ShouldRender`).
- **One scroll place for both views (F7).** `keepScroll`'s second argument is the place's key, its third the list's identity
  (a new identity starts at the top; Browse Civitai's search number). The key is now `recipes-{view}`. That alone was not
  enough in the running app: History at 376 px, then the short Kept list on the **same** element, clamped `scrollTop` to 0
  and the browser's scroll event wrote 0 into History's place before the page's call for Kept arrived (measured headless:
  back to History at 0). So each view has a scroll element of its own (`@key` on `.rp-scroll`); measured: back at 376 px.
  `shell.js` is unchanged.
- **"Download missing LoRAs (2)" could add 1 (F8).** The picks took a model's first snapshot, which may not list a version
  another recipe's newer snapshot asks for. `RecipeList.Picks` builds one pick per model from the snapshot with the most
  versions (the first on a tie) plus the versions the others list that it lacks: the picks ask exactly the button's number.
- **The star test could not catch a star that selects (F9, mutation M16).** The kept card left History and the selection with
  it. The test now holds the store's read, so the card is still there when it checks that nothing is selected; the
  mutation "the star click also selects the tile" fails it.
- **Nothing showed the import, and the page did not grow during it (F10).** `OldAppRecipes.CopyAsync` takes `copied`
  (per id, after it left the marker) and `starting` (once, only when the marker names something to bring over);
  `IRecipes.IsBringingOldRecipesOver` and `BringingOldRecipesOverChanged` say it, true from the start of the copy until it
  ends, whatever way. The page shows "Bringing over the recipes of the old DiffusionNexus…" in its notes line meanwhile, and
  History never says "No recipes yet" then (since round 2 the session says it until a read that began after the end has
  landed). The session's reads stay coalesced. Headless (200 made-up recipes, the last with
  a 2 GB picture): the line stood while the page went 156, 172, 178, 187, 196 cards, never "No recipes yet", then 197 in
  History and 3 kept, the marker empty, the made-up folder unchanged.
- **`role="heading"` inside `role="listbox"` (F11).** With `HeadingBefore`, a heading and the tiles up to the next one are a
  `div.sgrid-group` with `role="group"` and `aria-labelledby` its heading (`id` unique per grid); the heading has no role;
  `.sgrid-group { display: contents; }`, so the layout is the grid's (headless: the heading spans the row, the group's
  display is `contents`). Tiles before the first heading stay directly in the grid. Keyboard, range and Ctrl+A work on the
  model, not the DOM; `shell.js`'s `scrollToTile` counts tiles inside groups too. A grid without headings renders byte for
  byte as before (`WithoutHeadings_TheGridIsAsBefore`). (Round 2: the group's `@key` is `GroupKeyBefore`'s name when the
  page gives one, so a heading's count can change without rebuilding its tiles.)

### #49 review round 2 (2026-12-21)

- **A recipe deleted before the first marker came back (G1).** A first start that failed before its marker (the old app's
  place could not be asked, the disk refused the marker) left no list to take an id off: a recipe pasted and deleted in
  Studio (an id the old app also has) was recorded nowhere, and the next start copied it back. **While there is no marker, a
  delete puts its ids on `old-app-recipes-not-wanted`** in Studio's recipes folder (one id per line, the marker's reading
  rules, added, never twice), under the same locks as the marker; one that cannot be written keeps the recipes and the
  delete says why. The first marker leaves those ids out; once it is written the list is deleted (one that cannot go harms
  nothing: with a marker it is neither read nor written, and a later start deletes it). With a marker nothing changed.
  The delete's and the save's call is `OldAppRecipes.KeepAway` (it replaced `TakeOffBeforeDelete`).
- **A delete failed while the picture was being read (G2).** The rename of round 1 meets Windows' rule that no folder with
  an open file in it is renamed, also one opened sharing delete (the picture endpoint, a preview, a virus scanner). The move
  is tried with `AtomicFile.Patiently` (five tries, 60 ms apart; since round 3 every folder once, then the held ones
  together in rounds). One that still fails on a sharing violation or no access
  keeps the recipe whole and says "Could not delete 1 recipe: a file of it is open in another program. Try again in a
  moment." (`RecipeStore.HeldReason`; "2 recipes: a file of them is open …" when every one that stayed was held; mixed
  reasons kept the first one, until round 3 gave each reason its own sentence). A list that cannot be changed says "Studio
  could not update its list of old recipes right now. Try again in a moment." (`OldAppRecipes.ListProblemText`). No delete
  sentence names a path any more (round 3 found two that still could, and closed them).
  The test makes "a moment later" without a clock: the store's seam `MovingAside` closes the reader before the second try.
- **A star or a search rebuilt every card of its day group (G3).** The group's `@key` was the heading's text, which holds
  the count. The grid has `GroupKeyBefore` beside `HeadingBefore`: the page passes the group's name ("Today", "This week",
  "October 2026"), so a new count renders the heading and only the cards that changed. Without it the heading's text is the
  key, as before; a grid without headings renders byte for byte as before.
- **Two "hidden by SFW mode" numbers on one screen (G4).** The counter (both views) stays; the note under it names its
  view: "1 NSFW recipe in History hidden by SFW mode", "2 NSFW recipes in Kept hidden by SFW mode".
- **The star test was flaky (G5).** bunit's `Click()` does not wait when the renderer is still busy with a render a read
  started on the pool, so a look right after it can see the page before the click. The star test, and the round-1 tests
  that looked right after a click (`WhileADeleteRuns_…`'s dialog, `DownloadMissing_TwoSnapshots…`'s button), wait for what
  the click did (`WaitForAssertion`). The star test still fails for a star that selects (checked: three of three).
- **"No recipes yet" flashed at the end of the import (G6).** The last recipe's read was on its way when the store's flag
  dropped, and the page rendered the list from before it. `RecipesSession.IsBringingOldRecipesOver` stays true after the
  store's flag dropped until a read that began after the drop has landed (a failed read too); that read raises `Changed`
  once. The page has no rule of its own for it. (Round 3: the property no longer reads the store's flag at all.)
- **Two Studios could undo each other's marker change (G7).** `MarkerGate` is one process's lock; the stable and a dev build
  share the folder. Every read-change-write of the marker and of the not-wanted list (the importer's "still on the marker?
  target there? move in, take off" included) also holds the lock file `old-app-recipes.lock`, opened sharing nothing for the
  step and asked with `AtomicFile.Patiently` (a quarter of a second at most; since round 3 about a second for a delete or
  a save, which ask only when a list names their ids). Order: the store's lock, `MarkerGate`, the
  file; the importer never takes the store's lock. A delete that cannot have the file keeps its recipes and says the
  sentence of G2; an import step leaves its id owed; a first start copies nothing. The lock file stays in place and is no
  recipe (it is a file, the store lists folders). Tested with a second handle in this process.
- **A paste raced the importer (G8).** `RecipeStore.Save` of a recipe Studio does not have yet calls `KeepAway` first, before
  it looks at the folder: an owed id leaves the marker (or, without one, goes on the not-wanted list), so Studio's own copy
  wins and the importer's check under the locks skips the id. A list that cannot be changed does not stop the save (then the
  narrow race of before remains). Several round-1 tests now pass by the save alone; the delete's own take-off has its own
  test with a folder written without a save.
- **The marker was written without a flush (G9).** The marker and the not-wanted list are written with
  `AtomicFile.WriteAllText(…, durable: true)` (`OldAppRecipes.WriteIds`), as the downloads' list.
- **Test gap (M4).** A marker that cannot be read keeps every recipe the delete was asked for and says why
  (`Delete_WhenTheMarkerCannotBeRead_KeepsAll_AndSaysWhy`). Mutations checked against the new tests: the unreadable marker
  read as "names none" (M4), a delete without a marker that records nothing, a first marker that ignores the list, no lock
  file in the delete or in the import step, a save that keeps nothing away, a delete without patience: each fails them.

### #49 review round 3 (2026-12-21)

- **A save that failed kept the old recipe away for good (H1).** `RecipeStore.Save` of a new recipe keeps its id away before
  the write (round 2, G8); when the write then threw, the new folder went but the id stayed off the marker (or on the
  not-wanted list), so the old app's copy, with its Kept flag and date, never came over, and nothing said so.
  `OldAppRecipes.KeepAway` now answers what it changed (`KeptAway.TakenOff`, `KeptAway.Listed`), and a failed save of a new
  recipe gives exactly that back under the same locks (`OldAppRecipes.PutBack`: onto the marker, or off the not-wanted
  list), after its folder went. A put-back that fails is swallowed; the save's own failure is what the user is told. This is
  the one way an id returns to the marker after the first one. A delete is unchanged.
- **Mixed reasons said "a file of it" for several recipes (H2).** `Recipes.DeleteAsync` kept the first reason with the total
  count. Now one sentence per reason, each with the number of recipes that have it, the open files first, joined by a
  blank: "Could not delete 1 recipe: a file of it is open in another program. Try again in a moment. Could not delete 1
  recipe: it could not be removed from disk. Try again in a moment."
- **A delete sentence could still name a path, and a recipe already gone was "could not delete" (H3).** A folder another
  Studio deleted between the listing and the rename was retried for 240 ms and then reported with the raw text of
  `DirectoryNotFoundException` (its path). A folder that is not there any more is now no failure and is not retried: it is
  not counted as deleted by this call (`RecipeDelete.Deleted` comes from the store's own count) and frees nothing. Every
  other disk error of the rename that is not an open file says `RecipeStore.NotRemovedReason` ("it could not be removed
  from disk. Try again in a moment.", "they …" for several), never the error's text; so does `Recipes.DeleteAsync` when the
  store throws, and the page's catch. Now no sentence of a delete names a path or an error's own text.
- **The rename's patience was per folder, under the store's lock (H4).** Twenty held recipes took 5.9 s, and a paste waited
  that long; 200 would take a minute. The delete now tries every folder once, then only the held ones together, in at most
  four more rounds (wait 60 ms, try each still held folder once): about a quarter of a second plus the work, whatever the
  number. A folder whose file closes during a round goes in that round. The seam `MovingAside` now gets the folder's id
  (its meaning is the same: before each attempt), so the tests check the order of the rounds, not the clock.
- **Every delete and every paste of a new picture needed the lock file (H5).** `KeepAway` took the lock before it looked at
  the marker, so for a new user with an empty marker any program holding `old-app-recipes.lock` refused every delete and
  delayed every paste by about 260 ms. `KeepAway` now first reads the marker under `MarkerGate` alone: when it is there and
  names none of the ids, it returns at once and the lock file is not asked. Only when the marker names one of them, when
  there is no marker (the not-wanted list is needed), or when it cannot be read, does it ask for the lock and decide again
  from a fresh read under it. The unlocked read is safe: an id is put on the marker only by the first marker and by H1's
  put-back of a failed save, never for a recipe Studio holds.
- **While another Studio imported, about one delete in ten that needed the lock was refused (H6).** The importer takes the
  lock once per recipe; a delete asked for a quarter of a second. A delete or a save now asks about a second
  (`OldAppRecipes.KeepAwayLockAttempts`, 17 asks 60 ms apart; `RecipeStore.LockAttempts` lets a test that holds the lock
  throughout ask fewer times); the importer's own patience stays five asks. With H5 only deletes and pastes of ids a list
  really names contend at all.
- **"No recipes yet" could still flash at the end of an import (H7).** The store dropped its flag and only then called the
  session's handler, which starts the tail; a render in between saw neither. The page reads one state only, the session's
  own: `RecipesSession.IsBringingOldRecipesOver` is true from the moment the session learns the store brings over (its
  handler, or the store's flag at its start, looked at after the handler is in place and ignored once an end was seen) and
  false only when the tail's read has landed or failed. It never reads the store's flag after that. An import with nothing
  to do still never shows the line (the store raises nothing).
- **Tests that could not fail (H8).** New tests, each seen red under its mutation and green again after it was undone:
  the tail ends only with a read begun after the end (`read >= last`, and "any landed read"), and a failed read ends it
  (`RecipesSessionTests`, which had one test and now holds the tail's rules without the page); the property ignores the
  store's flag (the round-2 form of the property); the importer's take-off holds the lock file
  (`WhileAnotherStudioHoldsTheLock_ASettledIdStaysOnTheMarker_AndTheNextStartTakesItOff`); the lock is asked more than once
  (`ALockHeldForAMoment_IsWaitedFor`, `TheLockIsAskedForAboutASecond_ThenTheDeleteSaysWhy`); a save keeps its id away
  before it looks at the folder (`ASave_KeepsItsIdAway_BeforeItLooksAtTheFolder`, through the seam `RecipeStore.AskingLock`).
  The new delete, put-back and unlocked-read rules were checked the same way (per-folder patience, no rounds, a vanished
  folder as a failure, the error's text, the held ones not first, the count of `there`, the page's `ex.Message`, no
  unlocked read, no put-back: each fails a new test). `WhileAnotherStudioHoldsTheLock_ADeleteKeepsTheRecipe_AndSaysWhy` now
  deletes an owed id: an id no list names no longer needs the lock (H5).

### #54 review round 1 (2026-12-21)

- **F1, a Checkpoint page's other files (the big one):** Civitai's file type (`CivitaiModelFile.Type`) has more values than
  the five #54 left out; on real Checkpoint pages the reviewer saw `Model`, `Pruned Model`, `VAE`, `Negative`, `Config`,
  `Training Data`, `Archive`, `Other`, `Text Encoder`, `UNet`, `Diffusion Model`, `Enhancement LoRA`, `CLIPVision` and
  `Workflow`. `FromCivitai` never looked at it, so on an Illustrious page (Civitai 1307857, version 3345155) the UNet alone
  and the CLIPs alone, typed `Other`, were proposed as Checkpoint with Download on. `FromCivitai` now takes the file's type
  (`FromCivitai(type, fileType, fileName, sizeBytes, baseModel)`), case and surrounding blanks ignored: `Model`,
  `Pruned Model` or no type keep the page's rule; `Diffusion Model` and `UNet` are diffusion models, `Text Encoder` a text
  encoder, `VAE` a VAE (size-checked; a Checkpoint page still does not list it); every other type (`Other`, one nobody
  knows yet) is listed with no proposal. The types that are no model of the four kinds (`Negative`, `Config`,
  `Training Data`, `Archive`, `Enhancement LoRA`, `CLIPVision`, `Workflow`: `ModelKindGuess.NotAModelFileTypes`) are left
  out on every page. **F7:** `AVaePage_KeepsItsFiles` pinned a VAE page proposing `EasyNegative.safetensors` (Negative) and
  `dataset.safetensors` (Training Data) as VAEs; it is now `AVaePage_KeepsItsModelFiles_AndLeavesOutWhatIsNoModel`.
- **F3, whole checkpoints named "VAE" or "clip" (the second big one):** `FromFile` proposed real SD 1.5 checkpoints as a VAE
  (`A-Zovya_Photoreal-V3-VAE-pruned`, 2,299,959,484 bytes; `Unyielding Grimoire + VAE pruned`; `Cuteyukimix-NeoChapter-VAE.ckpt`)
  or a text encoder (`Babes_1.1_clip_fixed`, 3.85 GB), and since #54 also inside a `checkpoints` folder. The file name's
  rules are narrower than a folder's now: a VAE by its name alone (no folder says VAE) ends at
  `ModelKindGuess.LargestVaeByName` = 1,500,000,000 bytes (in a checkpoints folder the folder decides again; a size not
  known is judged by the name as before; `LargestVae` stays the hard limit for every VAE proposal); `clip` names a text
  encoder only as CLIP-L, CLIP-G or CLIP-H (`ClipStem`: `clip` as a part of its own, one `-`, `_`, `.` or nothing, then
  `l`, `g` or `h` with no letter after it; review round 2: `h` no longer). The checkpoints-folder override uses exactly these two rules. **Acceptance
  check:** the 2,298 `Model` / `Pruned Model` file names of the reviewer's Civitai listing, with their sizes, at the root
  and in `checkpoints/`: before 13 were a VAE or a text encoder, now 5, and those five are real VAEs and text encoders
  that Wan Video pages ship as type Model (`Wan2_1_VAE_bf16`, `Wan2_1_VAE_fp32`, `wan_2.1_vae`, `umt5-xxl-enc-bf16`,
  `umt5_xxl_fp8_e4m3fn_scaled`): their proposals are right. **Accepted:** real VAEs above 1.5 GB named only by their file
  get no proposal at a root (`Wan2.2_VAE.pth` 2,818,839,170 bytes, `hunyuanvideo15_vae_fp16` and `LTX2_video_vae_bf16` at
  about 2.4 GB in `RealNamesRoundFour`); in a `vae` folder they are VAEs. `clip_vae.safetensors` is a VAE now (its row
  became `clip_l_vae`, which keeps testing the rules' order).
- **The word "checkpoint" in a file name** proposes nothing (decided in this round): in machine learning it means
  saved weights (`checkpoint.pth`, `last-checkpoint.ckpt`, `sam2/checkpoint.pt`). Only a folder whose whole name is
  `checkpoint` or `checkpoints` proposes Checkpoint. `my-checkpoint-v2.safetensors` and `RealNamesRoundFive`'s
  `checkpoint.safetensors` were Checkpoint.
- **OpenVINO:** `openvino` joins the words that are no kind (`vae_decoder/openvino_model.bin` was a VAE).
- **F4, a kind chosen by hand:** it stuck for good, so the kind chosen for a pasted older Flux version went with the SDXL
  version ticked after it, into `diffusion_models`. `DownloadDialog.DropAChoiceOfAnotherKind`: a tick of a file whose own
  proposal is another kind drops the choice, and the ticks decide again; a file of the same or no proposal keeps it (review round 2: one of no proposal drops it too). While
  two or more of the ticked files' proposals differ (a file without one never counts), the line under "Kind" says "The
  ticked files are of different kinds ({kinds in the select's order and wording}). Tick one kind at a time, or choose one
  kind for all." instead of "Studio could not tell what kind of model this is."; Download stays off, and a kind chosen then
  holds for all ticked files.
- **F5, mutations no test caught:** the case-sensitive type comparison (now caught by F1's tests), the refusal before the
  library is read (`AModelFileWithoutAKind_IsRefused_BeforeTheLibraryIsRead`), the dialog opening at the page's proposal
  (`TheDialog_OpensAtTheLinkedVersionsOwnProposal_WhenNothingCanBeTicked`: the line is not dead, it shows while nothing of
  the linked version can be ticked) and Browse judging a card as a VAE page
  (`AModelCard_IsJudgedByTheFilesItsPageTypeLists`); each test fails with its mutation applied. **Left:** no test can catch
  "no `FollowTicks` in `LeaveOutAsync`": Download is on without a choice only while the ticked files share one proposal,
  and unticking refused files leaves a part of them (or none, which keeps the kind), so the call changes nothing reachable.
- **F6, the documents:** `RealNamesRoundFive` is 78 file names, real ones and made-up edge cases (`big_vae`, a folder only
  named like `checkpoints`, a trailing blank, a `.part`, a config), not 78 real ones. Two sizes are the real ones now:
  `Wan2.2_VAE.pth` 2,818,839,170 bytes, `Wan2_1_VAE_bf16` 253,806,278.
- **Tests:** `CivitaiOffersModelKindTests` (every file type on a Checkpoint and a VAE page, case and blanks, the Illustrious
  page's real files, an `Other` file refused without a kind), `ModelKindGuessTests` (`FromCivitai_TheFilesOwnType_Decides`,
  `AVaeByItsNameAlone_EndsAtOnePointFiveGigabytes`, `WholeCheckpointNames`: 11 whole SD 1.5 checkpoints named "VAE" or
  "clip", 8 real and 3 made up by the reviewer, `AClipStem_NamesATextEncoder_TheWordAloneDoesNot`,
  `TheWordCheckpoint_InAFileName_ProposesNothing`, `AnOpenVinoExport_ProposesNothing`), `DownloadDialogModelKindTests`
  (the reviewer's Flux-then-SDXL path, the line, a pick that survives, the Illustrious UNet ticked alone).

### #54 review round 2 (2026-12-21)

The second review found no big fault and two small ones; with it the review of #54 ended. Both are fixed here.

- **S1, a kind chosen by hand went with a file that has no proposal:** on the Illustrious page (Civitai 1307857, version
  3345155) the user ticks the UNet alone (type `Other`, no proposal), chooses "Diffusion model", then ticks the CLIPs
  (type `Other`, no proposal): Kind stayed "Diffusion model" with Download on, and the CLIPs went to `diffusion_models`.
  Round 1 made every `Other` file proposal-less, and those are exactly the UNets and CLIPs alone, so the path was easy to
  walk. `DownloadDialog.DropAChoiceOfAnotherKind` now drops the choice for every file ticked after it whose own proposal
  is not the chosen kind, a file without a proposal included: the choice was made before that file was in view. The ticks
  decide again ("Studio could not tell…", Download off), and a pick made then holds for all ticked files, also after
  unticking.
- **S2, `clip_h` in a file name was a text encoder:** a loose file named so is mostly the CLIP-ViT-H image encoder
  (IP-Adapter, Wan's image-to-video), not a text encoder. `ClipStem` is `clip` + `l` or `g` now; `clip_h.safetensors`,
  `sd2_clip_h.safetensors` and `clip_h_ipadapter.safetensors` propose nothing. A `text_encoder` or `clip` folder still
  decides.
- **Tests:** `AKindChosenByHand_SurvivesATickOfTheSameProposal_AndIsDroppedByOneWithNone` (it replaces the test that
  pinned the old rule, and also pins that a pick made for all survives unticking: the reviewer's uncaught mutation D10),
  `AKindChosenForTheUnet_DoesNotGoWithTheClipsTickedAfterIt`, and five rows in
  `AClipStem_NamesATextEncoder_TheWordAloneDoesNot` (`clip_h` three times, and `clipxl`, `clip l`: nothing else may
  stand between `clip` and the letter, the uncaught mutation K20b).
- **A comment corrected:** Wan 2.2's 2.82 GB VAE is not the largest known; the reviewer found VAEs of about 5.2 GB on
  Civitai's VAE pages. They are above `LargestVae` and get no proposal: the user chooses. The limit stays.
- **Confirmed by the reviewer:** 6,059 real file rows of public Civitai pages through the type rule (every file typed
  Text Encoder, UNet or Diffusion Model gets its type's kind, no primary file is lost); 1,500 random walks of ticks and
  picks in the dialog found no fault but S1; 45 of 49 mutations caught (the others: K20b and D10 above, one equivalent,
  one unreachable).

### #63: changes after the first try (2026-12-21)

The owner tried the downloads for the first time and asked for four changes (plan
`plans/2026-12-21-downloads-first-try-changes.md`).

- **D1, the dialog's picture is 120 × 160 px** (was 62 × 62: "way too small"; Civitai's pictures are mostly upright, the
  dialog is about 500 px wide). `ModelHead` draws it as a Browse card does: an `img` (lazy, keyed by its address) in
  `.dl-pic` with the `onerror` class swap, and "No preview" / "Video preview" under it; no picture is `no-pic` from the
  start and no `img`. The background-image style is gone. The Hugging Face head has no picture and keeps its 62 px box.
- **D2, "N versions installed":** a Browse card has one badge for what is installed, `BrowseCard.InstalledBadge` over
  `InstalledVersions` (the versions whose state is Installed, as the dialog's rows say it): "Installed" when the newest is
  the only installed one, else "1 version installed" / "N versions installed" (`LibraryText.Count`). "Older version
  installed" is gone: the other version is often for another base model, not an older one. A LoRA and a model card follow
  the same rule; the button and `CardAction` are unchanged.
- **D3, "Downloads go to" on Browse Civitai:** a row of its own under the toolbar (`BrowseTarget`, `.bc-target`): a
  select of the side's enabled folders with a path, by their place in the list, and on the LoRA side the ticks "Base
  model folder" and "Category folder" ("bring back" the old app's `DownloadDestinationView` ticks, both on by default).
  It edits the existing settings, never a new one: `LoraDownloadFolder` (`SaveLoraDownloadFolderAsync`), the two sort
  flags (`SaveLoraSortAsync`, the tick that did not change keeps what the step before left), and on the Models side the
  `IsDefault` mark (`EditBaseModelFoldersAsync`, by place and path, as `ModelFoldersSection` does; it raises
  `ModelFolderChanges`). Its steps follow the Settings sections (one after the other, read again on the window's return,
  on a folder change and on a new phase of the import, nothing in the prerender); a failed save says so and draws the
  control anew (a new `@key`, which the tests read through `RenderedKeys`, as bunit cannot see what the browser keeps). The select is always a new element with the
  options that match its value: keyed by the side, the generation and its options (review round 1, F1). No usable folder: "No LoRA folder is set." / "No model folder is set." and
  "Open Settings". No example path, no preview (owner's order). The one click and the dialog read the settings when they
  run, so a page test proves a folder chosen in the row and an unticked "Base model folder" decide the request's target.
  The select cuts a long path (`max-width` 420 px, ellipsis; its title holds the whole path).
- **The dialog's doubled backslash:** "Goes to" wrote `{root}\{subfolder}`, so a folder that ends in a backslash (the
  owner's `F:\SoftwareTest\LAB\`) read `LAB\\Krea 2`. `DownloadDialog.ShownRoot` drops the root's trailing separators when
  a subfolder follows, and no separator is written when nothing follows (a bare `F:\` reads `F:\`; a model without a kind
  is the folder alone). Display only: the real target is made with `Path.Combine`.
- **D4, a pasted link's model in SFW mode:** the owner ("The user should be in control of the app… show a warning or
  something, or blur the image, but definitely show it"). `BrowseVisibility` never hides the result of a pasted
  address by the content mode (an address, never a bare number: review round 2, G2; `BrowseResult.IsPastedAddress`):
  `IsShown` and `View` change together, `HiddenBySfw` counts only what is hidden (0 for an address lookup), and
  `IsShownThoughNsfw(result, mode)` (pasted address, NSFW, SFW mode) is the one place for the exception. The card asks it through
  `BrowseCard.IsShownThoughNsfw` / `IsBlurredIn` with its `SafeOnly`, so its `ShouldRender` (a new card or a mode switch)
  stays right without a new parameter: the safe picture when there is one, sharp; else its picture with `.bc-blur`
  (`blur(28px) saturate(.7)`, `scale(1.25)`, the picture box clips it; no hover or click removes it); the badge "NSFW"
  first. In NSFW mode nothing changes. The tile's ratio is the blurred picture's own (`PictureRatio`), else the safe one's
  (in the Grid layout the ratio has no visible effect; it is kept for the Showcase layout). The notes say "This model is
  marked NSFW on Civitai. It is shown because you pasted its link; in SFW mode its picture is a safe one or blurred."
  (review round 2: an address only, and one address finds one model at most, so no plural). "Download {n}" of an address asks with
  `DownloadAsk.ShowNsfw`, so the dialog of several lists and keeps the row; the one click and the one-model dialog need
  nothing new (its head shows the safe picture or "No preview").
- **D5, the rest of SFW mode is unchanged:** a text search hides and counts NSFW models; the dialog's head, the Downloads
  panel and the LoRA Viewer keep their rules.
- **The search box's own "Civitai link" row follows D4:** the owner's words were "we hide it, but show one match hidden",
  which is the drop-down's "1 match hidden by SFW mode". The row of a pasted link is never hidden
  (`SearchEntry.AskedByLink`, set by `CivitaiLinkSearchSource`; `SearchIndex.Find` leaves such an entry in and does not
  count it). In SFW mode the row of an NSFW model says "NSFW" after its name and has the safe picture or the grey icon,
  never the NSFW picture and no blur. Every other source's NSFW match is hidden and counted as before.
- **Tests:** `BrowseCardTests` (the badge table, the blur table), `BrowseTargetTests` (the row: options by place, the
  fallback, each save, failures that draw the control anew, the Models side's mark by place and path, its raise, no
  folder, no example path, nothing in the prerender, reads on return and on folder changes), `ModelHeadTests`, the
  dialog's separator theories and its several-with-`ShowNsfw` tests, `BrowseVisibilityTests` (`View_ALink_IgnoresTheTicks_AndTheMode`
  replaces the test that pinned the old rule; the link rule table), and page tests for the row's effect on the one
  click, the side, and a pasted NSFW link in SFW mode (blurred, safe, mode switches, one click, "Download 1", a text
  search unchanged).

### #63 review round 1 (2026-12-21)

The first review found one big and three small faults, and a screenshot one spacing flaw; all are fixed here.

- **F1 (big), "Downloads go to" could show a folder that downloads do not go to:** the select was keyed by the generation
  only and its options were not keyed. A browser applies a select's value only until one option matches; Blazor sends no
  new value when it did not change, and rewrote the options in place. LoRA folders A, B with B chosen (value "1"), then
  "Models" with a switched-off folder, M2 (the default, also value "1") and M3: the row showed M3, downloads went to M2.
  A, B, C with B chosen, then A switched off in another window: the row showed C, downloads went to B. Now the select is
  keyed by the side, the generation and every option it shows (`BrowseTarget.KeyOf`), and the options by their place,
  so it is always made fresh with the options that match its value. bunit reads the `value` attribute and passed; the
  tests now pin the key (`SelectKey`: new after a side switch and after a changed list under the same value, unchanged
  after a tick). Proven in a headless browser (a copy of the Debug build, a scratch data folder, the headless shell,
  the selected option read from the page and compared with `settings.json`): both ways WRONG before the fix, OK after.
- **F2, flaky tests under load:** every wait of the #63 tests (`BrowseTargetTests`, the page and dialog tests of #63, the
  page's and the dialog's shared open helpers) has a patience of 10 s, as the Settings sections' tests.
- **F3, test gaps:** a card without a safe picture shows no picture in SFW mode (not linked, and linked but not NSFW: a
  fall-back to the page's picture is caught); the row lets go of all four events when it goes (listener counts of the
  singletons, the focus and the import) and reads nothing after; the plural line for two linked NSFW models (a bare
  number that is a model and a version of another). `_shownThoughNsfw = 0` after a failed rebuild is not tested: the
  page tests have no way to make the rebuild throw.
- **F4, the row did not follow a running import:** it reads again on a new phase of the import
  (`ILegacyImportService.Changed`, compared by phase, posted onto its dispatcher), exactly as the Settings sections, and
  lets go of it when it goes.
- **F5, uneven spacing in the dialog of several:** "Goes to" joined base model and category with " \ "; now with a plain
  backslash (`…\A\base model\category`).

### #63 review round 2 (2026-12-21)

The second review found one big and four small faults; all are fixed here.

- **G1 (big), the blurred picture could be dragged, and the drag picture was the sharp bitmap:** Chromium makes a drag
  picture from the image's own bitmap, without the CSS blur, and a drop outside the window hands over the file. The card's
  `img` and the dialog head's `img` carry `draggable="false"` always (as `DatasetThumb` does), and `.bc-pic img` /
  `.dl-model .dl-pic img` have `-webkit-user-drag: none; user-select: none` as a second guard. Proven in a headless
  browser (a copy of the Debug build before and after the fix, a scratch data folder, SFW mode, no key; an address of an
  NSFW model without a safe picture pasted into the box): before, `draggable` true, `-webkit-user-drag: auto` and a
  `dragstart` with `Files` after a press and an 80 px move; after, `draggable` false, `none` and no `dragstart`. The same
  run looked for any other element that paints that address (an `src`, a background image, also of `::before` /
  `::after`) with the drop-down open, on the page, with the tile selected and with the card's dialog open: only the blurred
  card's own `img`. In the code the drop-down row takes the safe picture or none, the dialog head the safe picture or
  "No preview", and the Downloads panel's and the waitlist's pictures belong to rows SFW mode hides.
- **G2, a typed bare number counted as "a pasted link":** a number is looked up as a model id and as a version id, so it can
  bring a model nobody asked for. The exception now needs an address (`BrowseSearch.IsAddressLookup`:
  `Link is { IsBareId: false }`, handed to `BrowseVisibility.View` as `isAddress` and kept on `BrowseResult.IsPastedAddress`);
  `HiddenBySfw`, the card, the page's line and "Download {n}"'s `ShowNsfw` follow that one flag. A bare number's NSFW models
  are hidden and counted as before #63; "Your link" and the ticks rule for it stay. The search box gives a bare number no
  row of its own (`CivitaiOffers.IsModelLink` refuses it), so `AskedByLink` is only ever an address's. One address finds one
  model at most (`CivitaiLinkLookup.ResolveLinkAsync`, and a text with a blank is no link), so the plural line and its test
  are gone.
- **G3, "No preview" could be lost on a blurred card after a mode switch:** the picture box was keyed by the address alone,
  which a blurred card keeps in both modes; the rewritten `class` dropped the `no-pic` the browser's `onerror` had added.
  It is keyed by the address and the blur now.
- **G4, the failed-save tests pinned a counter:** the test-only `Redraws` and `SelectKey` are gone. The tests read the real
  `@key` of the row's elements from the render tree (`Support/RenderedKeys`, through the renderer's own
  `GetCurrentRenderTreeFrames`): the select's key differs after a failed folder or model save, both ticks' keys differ after
  a failed tick save, the options are keyed by their place, and a saved change keeps the keys. Taking the generation out of
  the select's key, the key off the ticks, or the key off the options each fails a test now. The select's `title` is the
  chosen folder's path (asserted).
- **G5, one default wait left** in `DownloadDialogTests` (`SfwMode_ShowsNoNsfwPicture`): it has the patience now; no other
  wait this branch added lacks it.

### #66: the recipe of an NSFW picture in SFW mode (2026-12-21)

A follow-up of #63 (plan `plans/2026-12-21-recipe-in-sfw-mode.md`). The recipe page withheld the recipe of a picture rated
NSFW or not rated in SFW mode behind one sentence ("This picture is rated X. In SFW mode Studio does not show its
recipe."), so a pasted picture link gave nothing. The owner on #63: "The user should be in control of the app, not the
other way around… show a warning or something, or blur the image, but definitely show it"; asked about the recipe he
chose "Blur, prompt on a click". It replaces the rules of #48 and of #48's review round 1 for SFW mode.

- **D1, shown guarded:** in SFW mode a recipe whose picture is not safe (`!recipe.IsSafe`: NSFW or unrated) is shown with
  its picture blurred, its prompts closed and a line saying why (`.rc-guarded`, `role="status"`, first on the page, above
  the notices): "This picture is rated {label}." or "This picture is not rated.", then "In SFW mode its picture is blurred
  and its prompt is closed until you open it." The line names only what the page really guards: a video post or a recipe
  without its picture file leaves the picture part out, a recipe without a prompt text the prompt part, and with neither
  only the rating is said. After "Show the prompt" the line says "… Its prompt is open now." (review round 1, R5). The
  markup asks one question, `RecipePage.Guarded`. The withheld sentence is gone.
- **D2, the picture is never sharp in SFW mode:** `.rc-pic.rc-blur img` (`blur(48px) saturate(.7)`, `scale(1.2)`; the box
  already clips; stronger than a card's 28 px because this picture is several hundred pixels wide). No hover, focus or
  click takes the blur away, and there is no "Show the picture". The guarded `img` carries `draggable="false"` and
  `.rc-pic.rc-blur img` has `-webkit-user-drag: none; user-select: none` (#63's G1: a drag picture is the sharp bitmap);
  an unguarded `img` has neither and is dragged out as before (review round 1, R1). The box is
  keyed by the picture's address and the blur, so a mode switch makes a new element (#63's G3). Nothing else on the page
  paints the picture: the rows' small pictures are the models' (the safe one or none in SFW mode), and the page has no
  viewer, no background image of it and no link to the file. "Open on Civitai" (D5) opens the picture's page on Civitai
  in the browser, on the user's click, as in NSFW mode.
- **D3, the prompts behind one button:** each of the two fields shows "Closed in SFW mode" (`.rc-closed`) in place of its
  text and has no "Show all"; above them one button "Show the prompt" (`.rc-show-prompt`) opens both. Before the click the
  page's markup holds neither text: no attribute, no hidden element, no collapsed remainder. They close again when the
  page shows another picture and on every switch of the content mode, so a switch to NSFW and back leaves no explicit text
  open in SFW mode. A field whose value is a word ("unknown", "none given", the zeroed-negative note) has nothing to close
  and shows that word; with nothing to close in either field there is no button.
- **D4, "Copy" works while a prompt is closed:** it copies the real text, which shows nothing on screen.
- **D5, everything else as in NSFW mode:** the settings (Checkpoint and VAE too), creator, rating, size, the source note,
  "Open on Civitai", the star, the notices, the rows.
- **D6, the rows are complete in every recipe:** an NSFW model's row is listed in SFW mode with an "NSFW" badge after its
  type chip (`RecipeResourceRow.SafeOnly`, `.res .chip.nsfw` in the look of `.bc-card .chip.nsfw`), its safe picture or
  none (`RecipeRows.Of` with the mode, as before), and is ticked, counted and downloaded as any other; a model's
  "Download…" opens the one-model dialog, whose head shows the safe picture or "No preview". "N hidden by SFW mode" under
  the rows is gone (`Rebuild` no longer filters by the mode). The recipe is what the user asked for by its link, and
  "Download the missing" must download all that is missing; one rule for a safe picture's recipe and a guarded one.
- **D7, the Recipes page is unchanged:** `/recipes` (History and Kept) still hides an NSFW recipe in SFW mode and counts
  it: a list, not an item asked for by name.
- **D8, NSFW mode:** nothing changes, the picture's drag included (review round 1, R1).
- **Tests** (`RecipePageTests`, every wait with a patience of 10 s): a guarded page (the line, the blur on the one `img`,
  not draggable, neither prompt text in the whole markup, also of a long prompt, everything else shown); "Show the prompt"
  opens both; Copy while closed; the mode switched to NSFW and back (closed again, a new picture element each time, read
  through `RenderedKeys`); another picture closes it again; unrated; a safe picture unguarded; NSFW mode as before; the
  guard line's four forms; nothing to close; a zeroed negative; the style sheet's blur and drag rules and no state rule on
  the picture. The rows: an NSFW model listed with its badge, ticked, counted and handed to the queue, in a safe picture's
  and in a guarded recipe; only NSFW models; an NSFW model's safe picture; NSFW mode without a badge; a mode switch keeps
  every row.

### #66 review round 1 (2026-12-21)

The first review found no big fault and four small ones, and a look at the real page one more; all are fixed here.

- **R1, the picture was no longer draggable in NSFW mode:** `draggable="false"` sat on the `img` in every mode and the drag
  guard on `.rc-pic img`, so a recipe's picture could not be dragged out any more (to the desktop, into ComfyUI, where the
  file carries its workflow), against D8. The guard belongs to the guarded picture only: `draggable="false"` only when
  guarded (else no attribute, as before #66), and `-webkit-user-drag: none; user-select: none` moved into
  `.rc-pic.rc-blur img`. The `@key` of (address, blur) already makes a new element on a switch. Tests: NSFW mode, a safe
  picture in SFW mode and the switch to NSFW have no `draggable` attribute; the style-sheet test reads the two properties
  under `.rc-pic.rc-blur img` and not under `.rc-pic img`. `CLAUDE.md` says the same in "The shell" and "Recipes".
- **R2, the style-sheet test checked less than its name:** it looked only at selectors with `rc-pic` or `rc-blur`, so a
  later `.rc-left img { filter: none !important; }` kept it green with the picture sharp. It now also asserts that no
  other rule that can reach the picture (a selector ending in `img` that is bare or under `.recipe`, `.rc-left`,
  `.rc-page` or `.rc-pic`, apart from `.rc-pic.rc-blur img`; also inside an at-rule) sets `filter` or `transform`. That
  mutation, appended to `app.css`, fails the test now.
- **R3, the guard line beside a notice was untested:** `guarded && _notice is null` passed every test. A new test opens a
  guarded recipe with the could-not-save notice: both lines, the guard line first. The mutation fails it now.
- **R4, "The shell" did not name the complete rows:** its exceptions get a third sub-bullet: every recipe's "LoRAs and
  models used" lists NSFW models in SFW mode with an "NSFW" badge and the safe picture or none, nothing hidden or counted,
  because "Download the missing" must download all that is missing. Only the first two exceptions blur.
- **R5, the guard line said "closed until you open it" after the click** (seen on the real page). `GuardText` takes whether
  the prompt is open: picture and prompt open "In SFW mode its picture is blurred. Its prompt is open now.", prompt only
  open "Its prompt is open now."; the closed and the other forms are unchanged. The theory of the line's forms has the two
  open rows (and the video post's), the click test asserts the sentence.
- **Also:** a rating of 0 reads "This picture is not rated." like no rating; a row of the theory pins it (a mutation that
  treats only null as unrated fails it).

### #65: masked NSFW entries in the Downloads panel (2026-12-21)

Since #63 an NSFW model can be downloaded in SFW mode (the card of a pasted address). The card said "Downloading…", the
notice's "Show" opened the panel, and the panel listed nothing but "1 hidden by SFW mode": the download could not be
watched, paused or cancelled. The owner on 2026-12-21: "how about we show the first 2 letters and then a NSFW label or
something" (plan `plans/2026-12-21-masked-nsfw-downloads.md`).

- **D1, nothing hidden, an NSFW one masked:** in SFW mode the panel (Queue, Waitlist, Finished) hides no job and no
  waitlist entry; an NSFW one is shown masked. Everything in the panel is something the user put there himself.
- **D2, the mask:** the first two letters of the name, then "…" (`Mihaila Krea` → `Mi…`), then an "NSFW" badge.
  `NsfwMask` in Core is the one place: `Name` counts text elements (`StringInfo`), so a surrogate pair or a combined
  character is never cut, and a name of one or two is still followed by "…", so the row never says whether more follows;
  `Applies(isNsfw, mode)`; `Badge`.
- **D3, nothing else that names the model:** no picture (the box icon), no version name (`Detail` and `VersionName` are
  left out), no file name, no tooltip with the full name (the `title` is the masked name), **no free text** (review
  round 2): a job's message is `DownloadText.MaskedMessage`, Studio's fixed sentence for the job's state and kind of
  failure, never `job.Message`; a waitlist note is `WaitText.MaskedNote` (a followed file's and an "already on your
  waitlist" note say the same "under another name"; a note Studio did not write is left out); a "Download" answer is
  `WaitText.MaskedSaid`, chosen by the answer's kind. The question "Remove it from the list?" names the folder only.
- **D4, what stays:** the base model (the waitlist's `BaseModel`; a job's request has no field of its own for it, and
  `Detail` is never parsed, so a job's meta line is "from {who asked}", a model's "{kind} · from {who asked}"), the size,
  the progress, the state words, the folder without the file name, and every button. "Open folder" opens Explorer at the
  file, outside Studio.
- **D5, counts:** all counts include the masked entries: the tabs' numbers, the queue's line and the drive lines
  (`DownloadsLive.Jobs`), the footer ("2 downloads", "{n} failed", "{n} now free"), "{n} free" and "Download all free
  ones". "N hidden by SFW mode" leaves the panel. One masked job alone reads "Mi… NSFW · … left" in the footer.
- **D6, only here:** the rule is the panel's, the footer cell's and the panel's questions' only. Browse Civitai, the LoRA
  Viewer (also its waitlist block), the Gallery, Datasets, the search box, the recipes and the notices keep their rules;
  #63's card stays as built.
- **D7, NSFW mode:** nothing changes (tests pin a row's whole markup).
- A row renders on the mode's change itself (`DownloadRow` subscribes; `WaitlistRow.Masked` is part of its change check),
  so a switch to SFW never leaves a name on screen, and a switch back unmasks it.

### #65 review round 1 (2026-12-21)

0 big and 3 small findings, all in the masking of a message. **Replaced in review round 2:** the scrub, the fixed head,
the whole words and pieces, the spellings and the last guard below are gone; a masked entry shows no free text at all.

- **S1, a short title that is a common word garbled Studio's words** ("Load" made "The downLo… failed"). A model's names
  (the title, `Detail` and its " · " parts, a waitlist entry's model and version name) are replaced only as whole words
  (no letter or digit before or after, `Regex.Escape`, IgnoreCase, CultureInvariant, a match timeout); file names, stems,
  paths and addresses stay pieces. `NsfwMask.Scrub(text, name, words, pieces, keep)`. Two more rules settle what the
  whole-word rule alone left: a message's fixed head (up to the first ": ") is left alone, as "File" is a whole word of
  "The file is saved, …"; and `DownloadFailure`'s own sentences are shown as they are (they hold the site, sizes, drive
  and folder only; a title "Download" would garble "Civitai wants a key for this download."). A name in a script written
  without blanks (Chinese, Japanese, Thai, …) has no word edge: it is matched as a piece (`東京の夜` inside
  `ダウンロード東京の夜が…` is masked).
- **S2, four layers no test told apart.** `SfwMode_EachLayerOfTheMessagesMask` has a row per layer: the full path (its
  folder another than the target folder: the path's replacement is kept as it is, so its "Krea 2" is not masked as a part
  of the line), the name on the disk (shortened), the source's name (with a ":"), the safe name, the address escaped
  beyond its blanks (`%28`) and unescaped. Each layer taken away failed exactly its row.
- **S3, the name in another spelling inside a free-form reason.** A model's name matches with its words joined by blanks
  (also several), `_`, `-`, `+`, `.`, `%20` or nothing, and escaped; a piece also escaped and with its blanks as `_`, `-`,
  `+`, `%20` or one blank. Then the last guard (`NsfwMask.Sentence`): a reason that still holds a telling word of the title
  or the version's name (`TellingWords`: runs of four or more letters or digits, without lora, locon, dora, model, style,
  version, checkpoint, safetensors) as a whole word, outside the kept folders, is not shown: "{head}. The reason names the
  model: switch to NSFW mode to read it." (without a head: "This message names the model: switch to NSFW mode to read
  it."). The head is not looked at, so "Download Helper" keeps "The download failed: the server answered 500.". The
  waitlist's "Download" sentence goes through the same `Sentence`. A masked waitlist note gets no guard: `MaskedNote`
  returns only Studio's fixed sentences, which a guard could only refuse wrongly.

### #65 review round 2 (2026-12-21)

0 big and 7 small findings, all in the masking of a message:

- **S1:** the head before the first ": " and the seven failure kinds were trusted without looking at the text
  (`Mihaila Krea failed to download: connection reset` was shown whole). No code wrote such a message, but nothing
  checked it.
- **S2:** a name glued to digits, letters or a `%XX` escape passed both the scrub and the guard (`%22Mihaila%20Krea%22`,
  `mihailaKreaV3`, a title of words all shorter than four letters, `Mihăila` for `Mihaila`, full-width letters, the 8.3
  name `MIHAIL~1`). The transport's free text is unknown text.
- **S3:** a title that shares a word with Studio's own sentences hid sentences the user must act on ("Folder Settings"
  hid "No LoRA folder is set. Add one in Settings.").
- **S4:** the base model was a mask word and garbled ("Krea 2 is not supported here." → "Mi… is not supported here.").
- **S5:** a title of separator-only tokens backtracked to the 250 ms timeout on every render.
- **S6:** 14 of 54 mutants survived. **S7:** D3 was out of date.

**The decision: a masked entry never shows free text.** Scrubbing unknown text cannot be made safe; every round found
another spelling. `NsfwMask` keeps `Name`, `Applies` and `Badge`; `Scrub`, `Sentence`, `Tells`, `TellingWords`,
`NotTelling`, the regular expressions and the kept parts are deleted with their tests. A masked row shows only sentences
Studio fixes for it, chosen from the structured state:

| Job | Masked row shows |
|---|---|
| Failed, NeedsKey | "A key is needed for this download. Add one in Settings." ("Open Settings" stays) |
| Failed, Refused | "The site refused this download. Switch to NSFW mode to read why." |
| Failed, Gone | "This file is no longer there." |
| Failed, Damaged | "The file arrived damaged and was removed. "Try again" downloads it again." |
| Failed, NoSpace | "Not enough room on the drive. Switch to NSFW mode to read how much is needed." |
| Failed, FolderUnusable | "The folder cannot be written to. Switch to NSFW mode to read which." |
| Failed, Connection | "The connection broke off. What is there is kept; "Try again" goes on from it." |
| Failed, any other kind | "Something went wrong with this download. Switch to NSFW mode to read what." |
| Done, hand-over open | "The file is saved, but something is left to do. Switch to NSFW mode to read what." |
| Done otherwise, any other state | "Switch to NSFW mode to read this message." |

A finished job whose hand-over is closed can carry "The file is no longer there: …" or "It could not be removed: …", so
"the file is saved" would not be true there; it gets the neutral sentence. A queued,
running or paused row shows its numbers, not its message. The waitlist's answer goes to the row with its kind
(`WaitlistRow.SaidKind`, kept by the panel beside the text): still in early access is made again from the entry's date
(`WaitText.StillEarlyAccess`, which `CivitaiWaitlist` uses too), no LoRA folder, not on the list and Civitai not reached
are the constants (`WaitText.NoLoraFolderText`, `NotListedText`, `UnreachableText`; the two of `CouldNotCheck` are told
apart by being exactly the constant), anything else "It could not be downloaded. Switch to NSFW mode to read why.".
The tests run over every `DownloadFailureKind` and every `WaitlistDownloadResult` (`Enum.GetValues`) with a hostile
text, and write the table out themselves.

### #65 review round 3 (2026-12-21)

0 big, 4 small (44 of 49 mutations caught); every expression a masked entry can put on screen was traced to a
constant, a number, the folder, the base model, the kind or "from {who asked}". Settled:

- **S1, a masked waitlist entry became an unmasked job:** the request took the fresh model's rating
  (`CivitaiOffers`), the entry keeps its own (only ever raised). `CivitaiWaitlist.DownloadOneAsync` now marks the
  requests of an NSFW entry NSFW; a safe entry keeps the offers' rating.
- **S2, the two `is` checks of `WaitText.MaskedSaid` had no test:** rows for a text that only holds a constant (a name
  before or after it, another case, a zero-width character) and for an equal text that is another object.
- **S3, "The folder cannot be written to." named no folder and gave no hint:** it now ends "Switch to NSFW mode to
  read which." The sentence stays without a variable, as every masked sentence.
- **S4, a removal or a stop that did not finish read "The download failed":** those jobs have the kind `Other` too.
  The sentence of any other kind is now "Something went wrong with this download. Switch to NSFW mode to read what."

### #69: masked names on the recipe page (2026-12-21)

A follow-up of #65 and #66 (plan `plans/2026-12-21-recipe-masked-names.md`). Since #66 a recipe lists an NSFW model's row
in SFW mode with its full name and an "NSFW" badge. The owner on 2026-12-21: "yes mask the names in the recipe too". It
replaces #66's D5 for the settings' Checkpoint and VAE, extends #66's D6 (the rows), and makes the recipe page the second
place of #65's mask (#65's D6 named the recipes among the pages that keep their rules).

- **D1, the mask is `NsfwMask`** (Core, #65): `NsfwMask.Name(name)` and the "NSFW" badge. One mask in the app.
- **D2, which rows are masked** in SFW mode while the names are closed (`RecipePage.IsMasked`, the one place that decides):
  (a) every row of an NSFW model (`RecipeRow.IsNsfw`), in every recipe; (b) in a guarded recipe (the picture NSFW or
  unrated, #66's `Guarded`) also every row without a rating of its own (`!RecipeRow.HasOwnRating`: the model was not
  loaded): an unlinked LoRA, a resource that failed to load. Those names come from the NSFW picture's own data and nobody
  rated them; in the library an unrated card is hidden too. A row of a model Civitai rates safe is never masked, also not
  one whose version the model page does not list (the model's rating is its own).
- **D3, what a masked row shows:** the masked name and the badge (`chip nsfw`, for every masked row, also an unrated one
  of a guarded recipe: it is masked because of NSFW content); its `title` the masked name; the checkbox's `aria-label`
  "Download this LoRA"; the meta line without the version's name and without a file name (`RecipeRow.MaskedMeta`, made
  where `Meta` is made, never parsed from it): "{base model} · {size}" for a linked row, nothing (no element) for an
  unlinked one; the type chip, the weight, the state chips, "Checking your library", the fixed notes (`UnlinkedNote`,
  `NotListedNote`, `CivitaiOffers.NotDownloadedYetText`; `RecipeRow.HasFixedNote`), every button. Its picture is the safe
  one or none, as #66.
- **D4, a load error is free text:** a masked row whose note is a load error (`resource.LoadError`, Civitai's answer or the
  client's) shows the fixed words "Could not be loaded" (`RecipeRows.CouldNotBeLoaded`) in its place, with "Try again"
  when the row can retry. No text is cleaned of names by replacing (#65 review round 2).
- **D5, the settings' "Checkpoint" and "VAE"** show `NsfwMask.Name(value)` (no badge; the `title` the masked value too)
  while at least one row is masked; "unknown" stays "unknown". They repeat a model's or a file's name, and the page cannot
  tell which row a field's text belongs to.
- **D6, opening:** a button "Show the names" (`.b.rc-show-names`) in the list's head beside the "LoRAs and models used"
  heading, there only while a row is masked. A click opens the names (`_namesOpen`). "Show the prompt" (#66) opens the
  names too; "Show the names" never opens the prompt: a prompt is more explicit than a name, so the smaller click never
  opens it.
- **D7, closing:** `_namesOpen` goes back to false where `_promptOpen` does: another picture, and every switch of the
  content mode.
- **D8, the page's other texts:** the refusal line under the rows (`_refusal`: the offers' "… is already in your library."
  sentences, an exception's message) is "Some of them could not be added. Show the names to read why." while a row is
  masked, else as before. The toast after "Download the missing" holds only a number.
- **D9, everything acts as before:** ticks, the foot's count and size, "Download the missing", a row's "Download…",
  `WaitButton` and "Open on Civitai" act on a masked row as on any other. The download dialog names the model (after the
  user's click): not changed.
- **D10, unchanged:** NSFW mode; the Recipes page (`/recipes`); the download dialog, the Downloads panel, Browse Civitai.
  Not masked: the creator's name, the picture's size.
- **D11, LoRA tags in a shown prompt** (added after the first build): a settings-text prompt names its LoRAs in tags
  (`<lora:NsfwName:0.8>`), so a safe picture's open prompt named exactly what a masked row hides. While a row is masked,
  the shown prompt and negative prompt show every tag `<kind:name>` or `<kind:name:rest>` with kind `lora`, `lyco` or
  `hypernet` (case ignored) with "…" for its name: `<lora:…:0.8>` (`RecipeRows.WithoutTagNames`, the pattern
  `<(lora|lyco|hypernet):[^:<>]*(:[^<>]*)?>` with a 250 ms timeout; on a timeout every `<…>` run is shown as `<…>`).
  It goes by the tag's syntax alone, for every such tag, never by a row's name; nothing else in the text is replaced.
  "Copy" copies the real text, "Show all" works on the shown one, and after "Show the names" (or "Show the prompt" in a
  guarded recipe, whose prompt is closed until then) the real prompt is shown. Tests: `RecipeTagNamesTests` (a table of
  tags and non-tags, the fallback) and three page tests (the masked tags, Copy, opened; no masked row and NSFW mode
  unchanged; a guarded prompt after "Show the prompt").
- **Tests:** `RecipeResourceRowTests` (the row alone, made by the real `RecipeRows.Of`: a masked linked LoRA, a masked
  checkpoint, an unlinked row, a load error, a type Studio does not download, a version not listed, none naming the
  model, the version or the file in its whole markup; the row's own values; the unmasked row's whole markup in SFW and
  NSFW mode) and `RecipePageTests` (a safe picture's recipe with an NSFW row: masked, the safe one named, the fields
  masked, ticked, counted and downloaded; "Show the names" leaves the prompt closed; a guarded recipe masks NSFW, unlinked
  and failed rows and "Show the prompt" opens both; a safe picture's recipe masks no unlinked or failed row; no masked row
  means no button and the fields as they are, also in NSFW mode; a switch to NSFW and back, and another picture, close
  the names again; the refusal line). #66's row tests open the names first, or expect the mask.

### #69 review round 1 (2026-12-21)

0 big, 3 small (39 of 40 mutations caught); no path was found that names a row that must be masked. Settled:

- **S1, the fixed refusal sentence also hid reasons that name nothing:** with a masked row, "No LoRA folder is set."
  read "Some of them could not be added. Show the names to read why.", so the user had to open the NSFW names to
  learn he must set a folder. The page now keeps whether a refusal's text can name a model (`_refusalNames`: the
  offers' "already in your library" sentences, an exception's free text) and replaces only those; the offers' fixed
  sentences are shown as they are.
- **S2, a guarded recipe without a masked row showed Checkpoint and VAE:** D5 is widened. The two fields are masked
  while a row is masked, and in a guarded recipe until the names are opened also when no row is (all its models rated
  safe, or no rows at all): they come from the NSFW picture's own data, as an unrated row's name (D2 b). "Show the
  names" is there for them too (`HasNameField`).
- **S3, the plan's D2(b) named "a version the page does not list":** such a row has its model loaded and follows
  D2(a); the plan is corrected.
