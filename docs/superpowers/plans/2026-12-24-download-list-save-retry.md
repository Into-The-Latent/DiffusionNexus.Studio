# A refused save of the download list is tried again (#102)

Plan for issue #102. Branch `bugfix/102-download-list-save-retry`, started from `main` (`7b164ec`). One pull request.

## The defect, proven

`DownloadQueue.SaveCore` (`src/DiffusionNexus.Studio.Downloads/DownloadQueue.cs`) writes `downloads.json` after every change. `AtomicFile.WriteAllText`
tries five times, 60 ms apart. When another program holds the file for longer (a virus scanner that scans it because somebody just read it, a backup, a sync
tool), the write throws, `SaveCore` returns the message, the log gets one warning, **and nothing writes again until the next change.** `Dispose` does not save
either. When the refused save was the last change, the file stays old; a Studio that is closed or killed then starts from the old list: a finished download
is fetched again as a second copy, a pause is forgotten, cleared rows come back.

It was found through the tests. On a developer PC whose scanner scans a file as soon as it is read, `ListSaysWhatTheQueueSays`
(`tests/DiffusionNexus.Studio.Downloads.Tests/DownloadQueueGuaranteeTests.cs`) reads the list while the queue's last save is under way; the scan blocks all five
tries; the test then waits a minute for a list that is never written. With all five test projects side by side the Downloads project failed in 5 of 5 runs
(`DownloadQueueRandomOperationWith(out)KillsTests.RandomCalls_KeepEveryGuarantee`, `ModelDownloadTests.AToolsFile_EndsDone_AndIsStillKnownAfterARestart`).

A second defect of the same family, harmless: `OldAppRecipes` (`src/DiffusionNexus.Studio.Downloads/Recipes/OldAppRecipes.cs`, about line 433) moves a
recipe's folder with one `Directory.Move`. Windows moves no folder with an open file in it; the recipe is then owed until the next start
(`OldAppRecipesTests` fail on it now and then).

## Decisions

1. **The queue repeats a refused save by itself**, about once a second, until what is on the disk is the current list or the queue is disposed. Reason: the
   file is free again a moment later, and no user action should be needed for the list to be true.
2. **One retry at a time, and no version is forgotten.** The rule that must hold, decided under `_fileGate`: the retry ends only when the version on the disk
   (`_written`) is at least the newest version whose save was refused. A save of a newer list that is refused while a retry is waiting or writing must not be
   lost because that retry then ends. Never an older list after a newer one (as today: `version <= _written` writes nothing).
3. **The retry is an ordinary save.** It goes through `SaveCore` with everything that belongs to it: `_writable`, the hooks `BeforeSave` and `Saved` of
   `DownloadsOptions`, the `Disk(...)` call. So the tests' ways of refusing a save and of modelling a killed Studio (`BeforeSave` throws) hold for it
   unchanged: a killed queue's retry writes nothing.
4. **The wait between two tries is an option:** `DownloadsOptions.SaveRetry`, a `TimeSpan`, default one second, documented like `HeldFileRetry`. The wait uses
   the options' clock (`Task.Delay(delay, _options.Clock, token)`), so a test with its own `TimeProvider` decides when a try happens.
5. **Disposing ends the retry** (its token is cancelled; no write after that from it). A queue that was disposed must never write into a folder a test has
   deleted meanwhile (`DownloadsFile.Write` creates the folder).
6. **`Dispose` makes one more attempt when a save is owed**, after it has cancelled the transfers: one `SaveCore`, its problem logged as any other. Reason:
   closing Studio right after a refused save is exactly the case that loses the state. It may block for the five tries (about 0.3 s), no longer. It runs
   outside `_gate`. If the kill tests need it otherwise (a killed queue must write nothing: the hook already throws for it), keep the hook as the one
   place that says so.
7. **The log stays as it is:** `DownloadLog.Saved` says a held file once and nothing more until a save works again (`FirstOfARow`). A retry that fails adds
   no line; the one that works ends the row silently, as today. No new message is needed; if you add one, it is at Debug level and holds no path in its
   message.
8. **`Save()`'s answer to its callers does not change.** A removal still says at once that it could not be saved (`RemoveAsync` reads the returned
   sentence); the retry may write the list a second later, and that is fine: the sentence says what was true when it was said. Do not make any caller wait
   for the retry.
   **Replaced after review round 1.** With the retry, the job that a removal put back when its last save was refused reached the disk without
   its mark a second later: after a restart the removed download was back as a failed row. The new decision 8:
   **Once a removal's mark is on the disk the removal is certain, and its last save is a save like any other.** The job is not put back when the
   save without it is refused: the row stays gone, the log says "A download was removed" and has the list's own warning, and the retry writes the
   list. A Studio that ends before that starts from the list with the mark and finishes the removal. A mark that cannot be saved still refuses the
   removal, and a part that cannot be deleted still keeps the job, failed. `Save()`'s answer is read for the mark alone.
9. **The recipe folder is moved patiently:** `AtomicFile.Patiently(() => Directory.Move(staging, target))`, as `DatasetEditor.cs` (about line 125) does. If
   it still fails, the behaviour is today's (owed, next start).
10. **Tests only, same theme:** `KillReplay.SettleAsync` (`tests/DiffusionNexus.Studio.Downloads.Tests/Support/KillReplay.cs`, about line 312) gives up after
    8 seconds of wall-clock time. The repo's rule is "no test counts on the PC's speed": its limit becomes the patient one the other waits use (the same
    length as `Wait.Until`'s; it still ends as soon as everything has settled). `ListSaysWhatTheQueueSays` stays as it is: with decision 1 its read no longer
    leaves the list stale, and a user's backup tool reads the file the same way.

## Out of scope

- A note on the page that the list could not be saved.
- The waitlist's file and every other file Studio writes (they have their own rules; look, and name in the report any that has the same defect, but change
  none).
- Other tests that fail now and then in other areas for the same outside reason (a dataset folder moved or deleted while a scanner has a file open).
- The pull request, a merge, a release.

## Tasks

Each task: build (`dotnet build DiffusionNexus.Studio.slnx -c Release`, 0 warnings), run its check, commit, push.

### Task 1: the test that shows the defect

Depends on nothing. In `tests/DiffusionNexus.Studio.Downloads.Tests` (beside the other tests of the file, e.g. `DownloadQueueTests`, "The file"):

- A test that makes the last save fail through the `BeforeSave` hook, then lets saves through again, changes nothing more, and expects the current list on
  the disk. It must not sleep: use a `TimeProvider` of the test for the retry's wait if the fixture allows it, otherwise a short `SaveRetry` and a wait for the
  file's content (`Wait.Until`).
- The same with a real held file (a handle that refuses the replace, as `TheFile_IsWrittenAtomically` holds one), released after the save was refused.
- **Check:** both fail on the code as it is ("the list on the disk is the old one"). Commit them together with task 2 if your commit rule needs a green
  build per commit; say in the report that you saw them fail first.

### Task 2: the retry

Depends on task 1. `DownloadQueue.cs` and `DownloadsOptions` only.

- Decisions 1 to 5, 7, 8.
- Tests, besides task 1's:
  - a newer list refused while a retry is under way is written too (decision 2), made certain with the hooks, not with timing;
  - a retry never writes an older list over a newer one;
  - after `Dispose` nothing is written by the retry, also when the hook lets saves through again (the folder is not created again);
  - a refused save is said once in the log however often the retry fails, and a later refusal after a success is said again
    (`DownloadQueueLogTests.Log_AListThatCannotBeSaved_IsSaidOnce_UntilASaveWorksAgain` must stay true as written);
  - while `_writable` is false nothing is retried.
- Go through **every** test that refuses a save on purpose (`BeforeSave` throwing, a held file: `DownloadQueueTests`, `DownloadQueueLogTests`,
  `DownloadQueueRound3Tests`, `DownloadQueueLeftoversTests`, the guarantee tests' `refusing`, `KillReplay`) and make sure none of them now depends on whether a
  retry happened to run: a test that expects "the file is still the old one" must hold the refusal for as long as it expects that.
- **Check:** the whole Downloads test project is green alone, three times in a row.

### Task 3: closing saves once more

Depends on task 2. Decision 6. Tests: a save refused, then allowed, then `Dispose` with no change between → the current list is on the disk when `Dispose`
returns; a killed queue (the hook throws for it) writes nothing in `Dispose`; `Dispose` twice is still harmless. **Check:** the guarantee tests
(`FullyQualifiedName~DownloadQueueRandom` and the other kill tests) green, ten times in a row.

### Task 4: the recipe folder

Depends on nothing. Decision 9, one line in `OldAppRecipes.cs`. Test: a file inside the staging folder is held open while the move is asked for and released
a moment later by the test itself (released by an event the test controls, not by a sleep: e.g. the holder lets go when it sees the first refused try, if
there is a seam for that; if there is none, say so and hold the test to "a move that is refused once and then works", with the smallest seam that allows
it). **Check:** `FullyQualifiedName~OldAppRecipes` green ten times in a row.

### Task 5: the tests' own limit

Depends on nothing. Decision 10. **Check:** the guarantee tests green.

### Task 6: the proof, and the documents

Depends on all.

- Run all five test projects **side by side** (each its own `dotnet test <project> -c Release --no-build` process, started together), **ten times**. Write
  down per run what failed. The Downloads project must be green in all ten for the three tests named at the top; any other failure is listed with its
  message and its cause as far as you can tell, and not fixed here unless it is caused by this change.
- `CLAUDE.md`: in the part on the download queue, the rule in two or three sentences (a refused save is repeated until it is written or the queue is
  disposed; closing tries once more; the retry is an ordinary save, so the hooks hold for it) and, where the recipes' import is described, that the folder
  is moved patiently.
- This plan gets a section "As built": what differs, the numbers of the ten runs, known limits (a Studio that is killed within the second before the retry
  still starts from the old list).

## What "done" means

All tasks' checks pass; Release build with 0 warnings; the branch is pushed, the tree clean, HEAD = upstream; no pull request opened.

## As built

Decision 8 was replaced after review round 1 (below); the others are built as written. What the plan left open, or what came out differently:

- **Decision 2:** a refused save notes its version (`_refused`) under `_fileGate` and starts the retry when none is under way
  (`_savingAgain`). After each try the retry decides under the same lock whether `_written < _refused` still holds, and lets go of
  `_savingAgain` in that same step. So a save refused meanwhile comes either before that step (the retry goes on) or after it (a new
  retry begins). `ANewerList_RefusedWhileTheRetryIsWriting_IsWrittenToo` refuses a newer list inside the `Saved` hook of the retry's own
  write; with a retry that ends on its own success it fails.
- **Decision 5:** the retry looks at its token under `_fileGate`, and `Dispose` takes that lock after it cancelled the token: a write of the
  retry that is under way ends before `Dispose` returns, and none comes after it.
- **Decision 6:** `Dispose` saves only when a save is owed. It takes the file's lock like every save, so it waits for the one under way and for those
  that wait already, and then makes its own. While the file is held each takes about 0.3 s: 0.3 to 0.6 s as a rule, and longer the more saves wait
  (1.5 s was measured with four).
- **Tests:** the retry's tests move the queue's clock by hand (`ManualClock`). The guarantee tests run with a retry of 5 ms, so
  retries land between their calls. `ARemovalWhoseSaveFails_DoesNotForgetSilently` had to change for the retry, and gave way to the tests of the
  new decision 8 in review round 1.
- **The recipe folder** has a test seam (`moving` of `OldAppRecipes.CopyAsync`): the test opens a file in the staging folder before the first
  try and lets go before the second.

**Ten runs of all five test projects side by side**, on `a1560aa` (before review round 1; its own runs are below). The Downloads project was green in
all ten, with the three tests named at the top; so were Civitai, Data and Electron. Core was green in nine: in run 6
`DatasetEditorTests.DeleteForGood_AlsoTakesReadOnlyFiles` failed ("Expected … Deleted to be 1, but found 0"), one of the dataset folder tests that
are out of scope above.

A first round of ten, before two tests were put right, was green for the three tests too, and showed two others in the Downloads project:

- `SdkFileTransportTests.Fetch_WhileTheJobsEarlierTransferStillRuns_WaitsForIt_InsteadOfFailing` (all ten runs, and the code before this change
  too): it gave the first transfer 19 waits of 20 ms to finish. It now waits for that transfer itself (the commit comes from #82's branch).
- `DownloadQueueTests.AKillDuringARemoval_DoesNotBringTheDownloadBack` (one run): it copied the list right before the removal's last save, which was then
  refused, so the job stayed, failed, "It was removed, but the list of downloads could not be saved: …", as decided for #43 (until review round 1). Holding the list
  over that save on purpose gave the same failure. The test's fault: it now reads while the removal is held, and lets it go on once a save has
  worked again (`NobodyHoldsTheListAsync`). The other tests with a read before such a save were changed the same way: two more of removals, the pause
  before closing, and the pauses and the removal of the kill points.

**Known limits**

- A Studio that is killed within the second before the retry still starts from the old list.
- `Dispose` runs only when the app's services are disposed. A Studio that is killed when its window closes does not come to it; there only
  the retry helps.
- A list that can never be written is tried once a second for as long as Studio runs. A read-only folder or a full drive fails at once, with the temp
  file. A file that is held or read-only takes the five tries, and a change made meanwhile waits for them (about 0.3 s).

## Review round 1

Two medium and four small findings; all are built.

- **M1, M2: the removal's last step.** Decision 8 is replaced (see there). M1 came with this branch: the retry, or `Dispose`, wrote the put-back job
  without its mark. M2 is older: while the last save was tried the job's name was free, another job could take it, and the put-back job
  then held it too. No guarantee of the queue needs the put-back: every list saved between the mark and the job's leaving holds the mark, so
  a kill always finishes the removal. `KillReplay` had an exception for the put-back row (a failed job may be fetched from zero after its Remove was
  pressed); it is gone, and the kill tests hold without it. Tests: `ARemovalWhoseLastSaveIsRefused_…` (three: done at once and killed, closed, after the
  retry), `AKillRightAfterARemovalsRefusedLastSave_IsFinishedFromTheMark`, `AJobThatTakesTheNameOfARemovedOne_…`. All five fail on the code before.
- **S1: the guarantee tests' count of refused saves** counted one under way too, and gave false alarms. A flag says how the last save ended. With 8 of
  100 saves refused after the hook, in scratch copies: 4 of 8 runs of the random tests failed with the count, none of 8 with the flag.
- **S3: an unexpected exception in the retry** ended all retries of the session. It now takes `_savingAgain` off and writes one warning; the next
  refused save begins a new retry (`ARetryThatEndsUnexpectedly_SaysSo_AndTheNextRefusedSaveIsTriedAgain`).
- **S4:** the test seam `moving` is on an internal overload; the public `OldAppRecipes.CopyAsync` is as it was.
- **S2:** the times above say what closing and a list that cannot be written really take.
- `AListThatMustNotBeWrittenOver_IsNotRetriedEither` says that it guards the rule, not the retry; `GoesOnSavingAgain` says why it may read `_writable`.

**The runs after it**, on `c1074af` (after it only this document changed): the Downloads project alone green three times in a row (1,849 tests), and
all five test projects side by side green in all five runs, Core included.

## Review round 2

No big finding. The new decision 8 was walked through every state a job can be in when Remove is pressed and every point where Studio can end or a
save can be refused, with what the next start does: right in all of them. The old put-back, built into a copy again, fails all five tests named above;
the kill and random tests do not notice it, so those five are what holds M1.

- **A new test counted on the PC's speed:** in `AJobThatTakesTheNameOfARemovedOne_WhoseLastSaveIsRefused_IsTheOnlyOneWithIt` the other job could pick its
  name before the removed one had left the list (shown with a pause of 300 ms put in at that spot). The save of "b runs" is now held until a has left:
  b's transfer starts only after that save has returned.
- **The flag of the guarantee tests has one case left** (seen once in 118 runs with refusals put in on purpose, never again in about 250 more): the
  comment at `Paused` says which, so a later failure is recognised. The queue is right in that case.
- **Left as it is:** a save that is refused in the very moment in which a retry ends unexpectedly starts no new retry; it waits for the next change or
  for the closing. Nothing in the app throws there, only a test's hook can.
- **Older than this branch, found by reading, not changed:** a kill after a removal's mark was saved, while its transfer is just completing or its handler
  is at work, leaves the complete file in the folder, in no list and not in the library.
