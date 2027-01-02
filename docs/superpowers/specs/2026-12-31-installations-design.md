# Installations: the AI programs on this PC, registered, started and stopped

Issue #166. Approved by the owner on 2026-12-31 with a mock-up ("Build it").

## Why

"Train with AI-Toolkit…" said that AI-Toolkit is not running, and nothing there could start it. The owner: "the usual approach in the old app was to
register your AI toolkit and ComfyUI installations, and then this gets used."

## What the user gets

1. **Installer Manager → Installations** (the tab that was "planned", and the first one now): a row for each program with its name, what it is for, its folder and how it stands.
   Start, or, while it runs, Open, "Show what it writes" and Stop. "⋯" has Edit…, Open folder, Use for training (an AI-Toolkit) and Remove from the list….
2. **Add an installation:** a folder. Studio says what it is, proposes a name and what it is started with. Two ticks: "Use this one for training" (AI-Toolkit) and "Show its pictures in the Gallery".
3. **The training window:** "Start AI-Toolkit", then it waits and goes on by itself. When none is registered: "Choose its folder…", which registers it and starts it.
4. **The old app's installations** are offered once, in a line above the list. Nothing changes there.

## How a program is run: the approaches

| | When Studio closes or crashes | Its output | |
|---|---|---|---|
| **A. On its own, its output in a file** | Goes on. Studio knows it again at the next start | In Studio, also after a restart | **Chosen by the owner** |
| B. A child of Studio's, as in the old app | Ends, and hours of training with it | In Studio | |
| C. A black window of its own | Goes on | Only in that window | |

AI-Toolkit's trainings are children of AI-Toolkit, so what happens to the one happens to the other.

**How A works.** Windows' `CreateProcess` starts the program hidden, its output going straight into a file, and inside a *job object* with a name made of the installation's id. The job ends nothing by itself.
The program holds a handle to it, so the name lives as long as the program does, and a Studio that is started later opens it by that name. So "does it run", "stop it" and "is it mine" are one question to Windows,
also about whatever the program has started, and no process number is stored that could be another program's by then.

## Decided

- **Studio stops only what it has started.** A program that was started elsewhere is shown as running, without "Stop". For an AI-Toolkit that is known from its address (its port is fixed, so there can be only one); for the
  others from a program that runs out of their folder.
- **AI-Toolkit is started directly:** `npm run build_and_start` in its `ui` folder, with its Python environment, which is what its script does, without the second window and the browser page. Its script can be chosen all the same.
- **Never offered as a start:** `F-This-Noise.bat` (ends every Node program on the PC) and scripts that update or install.
- **Stopping an AI-Toolkit that trains is asked first.** So is one that cannot be asked whether it trains.
- **Which AI-Toolkit trains** is the marked one, else the first in the list. The mark is of one entry only.
- **The list is in the settings file** (`installations`). A kind this build does not know counts as "something else" and is kept.
- **SFW mode:** what a program writes may name anything. Its page keeps it closed until "Show it", and closes it again when the mode is switched.
- **Its output never goes into Studio's log**; the log says that a program was started, stopped or ended, the name and path as detail. What is shown of it has the keys Studio knows taken out.
- Removing takes an entry off the list, never a file from the disk, and not while Studio's program of it runs.

## Not now

Updating, new installations, workloads, deleting from the disk, arguments of its own for a program, a sign in the footer. "Default for its kind" for ComfyUI: nothing in Studio would use it yet.

## As built

- Tried on 2026-12-31 in the real app without a window, on scratch data and with made-up programs: a start, its page, what it writes, Studio ended by force and started again (the program ran on, was found and could be stopped with everything it had
  started), an AI-Toolkit that ends before its page is there, and the start from the training window. **No real AI-Toolkit or ComfyUI was started.**
- Found there: the page took two seconds at each opening, because Windows tries a closed port for so long. Now nobody is asked where nobody listens, and what is known shows at once.
- The training window keeps its size while AI-Toolkit starts: it stands in the middle, and what grows moves everything under the mouse.
- Known limit: AI-Toolkit may go on calling a training "running" that ended with it.
- Review round 1 found that "Stop" could end the user's browser: ComfyUI and Forge open their page themselves, and when no browser was open, all of it belongs to them. A browser and what came of it is never ended now, and does not count.
- An AI-Toolkit counts as running when somebody listens at its port, also when it is too busy to answer. The training window asks one that is there up to five times, a second apart.
- Known limit: Python's `subprocess` does not hand the job's handle on. When everything that has it is gone, a program that was left behind is not found any more.
- Known limit: a browser from the Microsoft Store does not say where it is, so it is not recognised.
- Review round 2: what is taken over from the old app gets no script when nobody can tell which one starts it, and keeps the user's choice of the AI-Toolkit for training. While a busy AI-Toolkit is asked whether it trains, its row says so. A dialog whose button goes with its own click keeps the keyboard.
- The list does not wait longer than 0.3 s for the old app's folders, which may be on a drive that is away.
- Review round 3: the training window says that AI-Toolkit asks for a password, and looks again when the user comes back to Studio. An AI-Toolkit without its page and with unknown scripts only says at the start what is missing.

## As built: the cards (issue 168)

The owner on 2027-01-01, with the first build in front of them: "It looks terrible", "I want the old layout". So the rows became the old app's cards, with its logos (256 px, `wwwroot/img/programs`) and its words: "Launch", "Console", "Open Web UI", "+ Add Existing".

- 400 px wide, as many as fit; in a window under about 1,110 px two that share the room, one when a panel takes it. Each part of a card has a fixed height, so a card is 289 px high in every state (measured: off, starting, running, elsewhere, ended, folder gone).
- Green around what runs, amber while it starts or stops. The main button is one element for all states, so the keyboard focus stays on it.
- New: "Restart", which asks about a training as "Stop" does; the version, read from git's own files (the tag of the commit when it names a version, else branch and commit; also of a one-click package, whose program lies one folder deeper, and of a worktree); "Folder not found".
- After review round 1: a restart whose address stays taken says that it was stopped and not started again; while it waits for the address it is "Stopping", not "started outside Studio". A folder that is asked for while it is looked at is looked at once more, and a start from the training window looks again itself.
- After review round 2: what is left of a program that Studio has ended is looked at for two minutes more, so the card gets its "Launch" back by itself. A restart whose folder is gone ends nothing. All pages of the Installer Manager stand at the left, so its tabs do not move.
- After review round 3: a restart counts from the click on, so a stop in its first moment is not undone, and another AI-Toolkit does not look started while the address is still taken.
- InvokeAI, SwarmUI and FluxGym have no logo of their own: their name stands on the shared picture.
- Known limit: an annotated tag that git has not packed is not read; then it is branch and commit.
- Left out until something is behind them: "New Installation", "Workloads", "Delete from Disk".

## As built: what a program writes, live (issue 170)

The owner on 2027-01-01, after a start that took its minute: "maybe it's doing something, but I can't see anything". As in the old app, a start opens the console at the foot of the window with that program's output.

- The console has a tile for each installation with its state and Launch, Stop, Restart and Open Web UI; Studio's own log is the first one. The page a program's output had is gone.
- It follows what is new until the user scrolls up. It shows the end of a long file (300,000 bytes, 1,000 lines), and "Open the whole file" the rest.
- The card says for how long it has been starting, and the last line. Three starts that look different without a click: one that works (its line changes, then "Running"), one that ends ("Failed", and its last lines stay in the console), one that writes nothing ("Nothing new for 1 min 10 s").
- SFW mode: the console opens all the same and says how much was written and when last; the lines come after "Show it". The card says "It is writing: 79 KB so far."
- The training window keeps its place above the console, which lies dimmed behind it. So it has the time and the last line itself.
- Looked at on 2027-01-02 in a browser at 1,000 and 1,280 px in both modes, with a made-up program that writes 1,500 lines at once.
- After review round 1: a key of which only the first half is written yet is hidden too. "The last of it … ago" is what the file says, also when nobody had looked for hours. The question before a training is ended is the window's, not the card's or the tile's. A tile is as wide whatever its program does, so nothing moves under the mouse. What changes every second is not read out by a screen reader.

After review round 2:

- The open console looks again when the user comes back to the window, so one that was started or ended outside Studio is right there too.
- A start that comes to nothing shows no lines of the run before.
- "Failed" is kept for what this Studio has started and whose page never came, and for an own script that ends within 10 seconds of its start. One that somebody else has run meanwhile leaves no old failure behind.
- The keyboard focus has a place after every answer to the question, and after "Show it".

After review round 3:

- A program that is young and whose page Studio does not know is looked at every second, or an own script that ends after 7 seconds would not count as one that failed.
- A program another Studio has started begins without anything known of the run before.
- The question before a training is ended goes away when the program has ended by itself meanwhile.
- A file that cannot be read right now is called that, not empty, and is read again.

## As built: updates (issue 169)

The owner on 2027-01-01: "I seem to be unable to update AI Toolkit." The old app could, and its two update services are ported with their rules.

- The card says "Update Available" when there is one, with how much is new in its tooltip, and one click updates. The console opens and shows git and pip live; the card says how long it takes and which step it is at, then what came of it.
- While the program runs the button is there, but off: "It can be updated when it does not run."
- A ComfyUI whose Manager is set to releases and which is newer than the newest one gets "Back to v…" instead, and a question that says what happens to its database. The old app asked the same.
- "Check for updates" in the "⋮" menu looks right now and says its answer on the card.
- An update can be stopped and repeated. One that goes on after Studio was closed is seen by the next Studio.
- Left out: Forge, Automatic1111, Fooocus, custom nodes, and going back to an earlier version by choice.
- Looked at on 2027-01-02 in a browser at 1,280 and 1,000 px, with made-up repositories and a made-up pip. The first update of a real AI-Toolkit is the owner's own test.

### After review round 1

- An update that fails in the middle puts all files back. Before, a file that was held left half of them new, and every further try said "You have changed files that the update changes too".
- A ComfyUI on no branch went back to its old local branch first. Now it is one step, and a branch with commits of its own is left alone.
- Without a Python, or without pip and uv, nothing is changed. Before, the code came and the packages did not.
- A Python outside the program's folder counts when Studio asks whether anything runs.
- An update that is not finished is said on the card and in the training window, also without a network.
- What "Check for updates" has answered goes again after a minute, and why the last update failed is there again then.

### After review round 2

- A ComfyUI on releases is moved with another command of git's, which says "done" although it could not replace a file. Such a copy was called up to date and no later update got past it. Studio now looks at the files itself after every move.
- A file that another program holds is found before anything is changed.
- A look that was ended by a click on "Update Available" could leave dozens of locks in git's folder, and then no update could be fetched any more. They are taken away.
- Files git had only begun to write, files it had noted but not kept, renamed files, and files the user had deleted are put right after an end in the middle.
- A file of the user's that git ignores is not overwritten when the makers publish one of that name, and commits on no branch are not left behind.
- A merge or rebase of the user's that is not finished is said, and nothing is changed.
- What "Check for updates" has answered goes by itself; before, it stayed until something else happened on the page.

### After review round 3

- A file the user has changed and told git not to look at was overwritten, while the card said that nothing was updated. Now it is found before anything is touched, and named.
- After an update that ended half new, the next one could bring the code to its end, fail at the network, and then say "up to date" though the packages were never installed.
- What git refuses for a reason Studio does not know is no longer called "in use". Putting the new code in place is a step of its own on the card.
- Looked at again on 2027-01-02: a file that is held while the update runs (refused, everything as it was), and the next try without it. In the smallest window the gear stays in the card.
- Not tried: a power cut, a full drive, a drive that is not NTFS, symbolic links, and a real AI program.
