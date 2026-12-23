# The Unified Console (#99)

Plan: `docs/superpowers/plans/2026-12-23-unified-console.md` (its decisions stand; this note says what was built). Studio's own code wrote no
log. Now every feature writes its steps into one, which is shown in a drawer above the footer on every page, can be exported, and is kept in
a file that survives a crash.

## The owner's two decisions (2026-12-23)

- It is a drawer above the status bar, as in the old app.
- In SFW mode the screen hides the details. So a line is a message that holds no name and, apart from it, details.

## As built

### The parts

| Where | What |
|---|---|
| `Core/Logging/LoggerNotes.cs`, `LogStep` | The helpers on `ILogger`: message and detail apart, and steps with their time |
| `Core/Logging/StudioLogProvider.cs` | From .NET's logging into the log; what did not come through the helpers is all detail |
| `Core/Logging/LogSecrets.cs` | Takes the keys Studio knows out of message, detail and exception, by their value |
| `Core/Logging/LogSecretPatterns.cs` | The second net: what looks like a key by the name before it |
| `Core/Logging/StudioLog.cs` | The last 5,000 lines from Info on, the last 2,000 Debug lines, the counts |
| `Core/Logging/LogFile.cs` | The files, written in the background, only after `Start` |
| `Core/Logging/LogText.cs`, `Core/DurationText.cs` | The one line format, lists, counts, durations |
| `Electron/Services/Console/` | The drawer's state per window, the redraw limit, clipboard and export text, `StartUp`, `UncaughtErrors` |
| `Electron/Components/Console/` | The drawer, its rows, the footer's button and counts |

### What the plan left open, or did not know

- **The exception travels inside the note,** not as the logger's own argument, and Studio's own lines go to no other listener
  (`AddFilter("DiffusionNexus", LogLevel.None)`; the console's own rule is about its provider and wins). .NET's default listeners write on the
  caller's thread, and one of them, on Windows, writes warnings into the event log: names would have ended up there. The two filters that were
  there are unchanged.
- **"Copy" is cut at 900,000 bytes,** the newest lines that fit, and says so. Electron.NET's host ends the connection for a message of more than
  1,000,000 (found in #81).
- **Drawing never happens on the thread that logged.** Blazor runs `InvokeAsync` on the caller's thread when nobody else draws; a feature that
  logs with a lock in its hands would have drawn the page under it.
- **"X: started" is a Debug line,** so a step that hangs is found in the file without doubling the lines on the screen. Downloads and the import say
  it at Info.
- **One failure is one error:** the import's phases say their ends, and the end of the whole run says in which phase it failed. A failed migration
  is two (the migration, then the opening), with the restore between them.
- **What fails again and again is said once** until it works again: the save of the list of downloads, the Recycle Bin when Electron does not
  answer, the library's pictures.
- **A detail is cut at 16,000 characters,** after its keys are gone; a list of names at 50.
- **A registered key shorter than 4 characters is ignored:** replacing "a" everywhere would leave no line readable.
- **The file is opened, written and closed per batch,** so two Studios on one data folder (the stable build and a development build) take turns
  instead of writing over each other. A refused batch waits, in its order, and comes with the next try.
- **The file that cannot be written is said after the third refusal in a row, once per run:** a virus scanner holds one for a moment.
- **In a low window the sidebar scrolls while the console is open.** At 1,000 x 650 px "Updates" and "Settings" were cut off otherwise (seen in the
  headless check).
- **The docked viewer ended 1 px too low** (22 px for a footer of 23 with its line), over the drawer's edge: 23 now, also without the console.
- `IDesktopShell.HasDialogs` is new: "Export…" says that it cannot save where no dialog can open.

### Review round 1

- **The start said "done" for parts that had failed:** the waitlist, the old app's recipes, the previews and the update check catch their own
  errors. Each writes a warning there now, and the start says "finished". The same was found and changed for the settings file, a waitlist that
  cannot be saved, the old app's waitlist, single recipes that are held, the steps before an update check, and a downloaded file that is held or
  away at the start.
- **An update check fails by an event, not by an exception,** when the PC is offline: `UpdaterLog.ErrorReported` is Studio's addition for it.
- `ApiKeys` and `ApiKeyCheck` cannot be made without the redactor, and the container's own are tested.
- **Debug lines have a ring of their own** (2,000). The counts are those of the lines in memory: a flood that drops an error takes its number away.
- An error of a task nobody waited for is a warning, and .NET's finalizer thread does not wait for the disk.
- The redactor knows JSON, headers, signatures, values without their closing quote and lower-case `%2b` (its patterns were redone in round 2).
- What waits for the file is bounded by its text too (32 MB).
- **The switch to SFW mode made a list that was scrolled up jump to its end:** the vanishing "Details" buttons were taken for opened details. Seen in
  the headless page with the old script (from line 9,383 to 9,990), gone with the new one, also with an open detail above the view.

### Review round 2

- **The patterns of the redactor are redone.** They left the key in `Invalid API key: token="…"`, and blanked far too much: a word behind
  "monkey:", the path in .NET's "same key" error, the values of `{"key":"Textures"}`. What counts is the value: every key Studio knows is
  registered. The patterns are the second net, and their forms are exact now: whole names in a query, an assignment, JSON or a header, and the
  schemes `Bearer`, `ApiKey`, `Basic`. A pattern finds where a value begins; code finds its end, by its quote and how deep the text is nested.
  - Proof in place of examples: 8,923,980 built texts (every form, name, spelling and surrounding) with nothing of the value left; a test run
    has 3 million of them. The property found two faults that no example had: a blank behind `?token=`, and a backslash at the end of a value in
    JSON nested twice.
  - 2 million hostile characters: 794 ms at most in a Release build, 985 ms in a Debug test run, and twice the text twice the time. A detail is
    cut at 16,000. A line without such a name costs 0.05 µs.
- **A downloaded file whose drive is away** is said once until it was there again, and all of them in one line.
- The same error of work nobody waited for is written once a minute, with how many were left out.
- The lines in memory are bounded by their text too: 32 MB, the Debug lines go first.
- On the Preview channel an offline check writes one warning, not two.

### Review round 3 (the redactor)

- **The rules of round 2 are replaced;** its numbers and forms above are history. They missed a name right behind an escape of a JSON string, a
  camel-case name and a value behind a prefix, and still blanked prompts, paths and SQL. The rules now: **exact where the text has a structure,
  greedy where the name can mean nothing else, and nothing for an ordinary word.**
  - Names that can only be a secret: everything behind the sign, to the end of the line. In JSON the text goes and the shape stays; a list or an
    object goes as a whole.
  - `token`, `key`, `sig`, `signature`, `password`, `x-amz-…`: in an address's query only.
  - `Bearer` with at least 16 characters of a token, a Hugging Face token, a JWT. `Basic` and `ApiKey` alone count no more.
  - 30,866,436 built texts with nothing of the value left. A test run takes two endings of each, about 5 million.
- **It is a second net with holes,** and what carries is the first one: every key Studio knows, by its value. Not caught by a pattern: cookies,
  connection strings, `user:pass@host`, a command-line switch without a sign, XML, a pair in brackets (`[X-Api-Key, …]`), a name that is part of
  a longer one (`CIVITAI_API_KEY`), a value on the line after its name, and every other key by its shape: a Civitai key is 32 hexadecimal
  characters, and so is any hash in this app. The price on the other side: a sentence that begins with "Authorization:" loses its rest.
- The token Electron.NET hands over on the command line is registered at the start.
- **A text over a million characters is cut before it is looked through:** that happens on the thread that logs, and an exception may hold a
  server's whole answer. The last 512 characters go as well, or as many as the longest key has: half a key may stand there.
- 2 million hostile characters: 631 ms at most in a Release build, 1.5 s in a Debug test run, twice the text twice the time; through the cut
  243 ms at most.
- A line that could not be written leaves "A log line could not be written.", once a minute.

### Review round 4 (the redactor)

- **`Bearer` counts only where a value begins:** at the start of a line, or behind a quote, `,`, `[`, `(`, `:` or `=`. It took the last word of
  `Shield Bearer Illustrious_v2.safetensors`. What follows must hold a digit or a capital letter: "Bearer authentication/authorization is not
  supported" is a sentence.
- What still stands behind a registered value in JSON (`"Authorization": *** rest`) goes with it.
- A message that was cut says so, as a detail does. Electron's token is registered from 16 characters on.
- 30,863,556 built texts with nothing of the value left.
- **More gaps, all known:**
  - `Bearer x` in the middle of a sentence ("sent with Bearer x"), and one of lower-case letters alone.
  - A line break between a JSON name and its colon.
  - Blanks that stand as JSON escapes, other than the tab and the non-breaking space.
  - Terminal colour codes around a name. That matters once Studio logs another program's output.
  - At the cut of a huge text: a secret nobody registered, when more than 512 characters of it stand before the cut.
  - Electron's token is known by its value only when Electron starts the .NET part, as in the installed app. The other way round only the pattern
    `electronAuthToken=` covers it.

### Tests on a busy PC

- Two tests failed when all projects ran at once in Release. One had a limit of 3 seconds, which only said how busy the PC was. The other read the
  file while the background had made its folder and not yet the file.
- The long texts are measured by the work now: the processor cycles of the thread, for a text and for one 16 times as long. A limit of 64 times
  lies in the middle between right (16) and "looks at everything again and again" (256). Counting the characters our own code looks at was the
  other way; it would not see a pattern that goes back and forth.
- The slowest hostile text (`eyJa.eyJeyJ…`) takes 318 ms for a million characters and 676 ms for two, alone in Release; the next one 291 and 606.
- The tests of the file take the background's turns themselves (`LogFile.Turn`).

### Known limits

- Decision 9's features have lines; the others get theirs when they are next touched.
- The Recycle Bin gives no reason of its own: a refusal says "the Recycle Bin did not take it", "a folder has this name now", "it was gone
  already", or the error.
- The files are tidied at the start only: one long run may go beyond 200 MB.
- A detail is part of the file in SFW mode too: whoever hands the file on hands the names on.
- In a run without Electron (the headless check) Electron.NET's own start fails in the background, and the log says so at every start.

### The check

Headless, as for the Gallery's issues: a copy of the build output, a data folder of its own, generated files, no request left the PC. A startup
hook in the scratch folder wrote lines through the app's own container.

- The drawer is 250 px at 1600 x 1000 and at 1000 x 650, the page and the docked viewer end exactly at its upper edge.
- The start, the library's two migrations, an import, a look at the gallery, a refused delete and an import into a dataset arrived while it was open.
- SFW mode: the drawer's markup held none of the generated names; opened details closed with the switch and stayed closed on the way back.
- A made-up key, typed into the Settings page and then logged in an address and in plain, was `***` in the drawer and in the file, and was not in
  the page nor in the process's output.
- 10,000 log calls in a row take the caller 26 to 136 ms with the drawer open (3 to 14 µs each; the slowest single one 45 ms, at the first flood).
  The drawer drew itself four or five times in that second, with 1,000 rows, and followed to the end; scrolled up, it kept its place. The file had
  all 40,000 lines, also those the memory had dropped.
- An error nobody caught ended the process, and the file had it with its stack.

**Never exercised for real:** Studio's own window, "Copy" onto Windows' clipboard, the save dialog of "Export…", "Open log folder", a real drag, and
the real Recycle Bin.
