# Train with AI-Toolkit, from Studio

**Status: a proposal, written on 2026-12-31. The owner has not approved it, but has asked to go on without him.** So its first issue is built with the recommended answers, except that Studio does not start AI-Toolkit (question 2). All three questions are still open. It takes up issues
[697](https://github.com/Little-God1983/DiffusionNexus/issues/697), [698](https://github.com/Little-God1983/DiffusionNexus/issues/698) and
[699](https://github.com/Little-God1983/DiffusionNexus/issues/699) of the old app for Studio.

## Intent

The owner's words: throw images in, get captions out, hand it over to AI-Toolkit or to Civitai. Today the hand-over ends in a folder. After it the user opens AI-Toolkit, fills in a
form with what Studio knows already, comes back to its page for hours, and copies the finished file by hand. This design closes that gap on the user's own PC, where a training costs nothing.

## Goals

- From a checked version to a running training in one dialog.
- The state of the training in Studio, on every page.
- The finished LoRA in the LoRA Viewer, with its trigger word and the dataset it came from.

## Non-goals

A form for all settings of a training. Installing or updating AI-Toolkit. Several datasets or variants at once (700). Test pictures with ComfyUI (701). Civitai's trainer: a design of its own.

## Anti-goals (a failure even if it technically works)

- A new training that silently goes on from an old one of the same name, or writes over it.
- Studio losing or stopping a training because Studio was closed.
- Anything of AI-Toolkit's deleted by Studio. Its "delete" call removes the job **and its whole output folder**: Studio never calls it.
- The user's Hugging Face token, which AI-Toolkit's settings hold, in Studio's memory for longer than the answer is read, or in its log.

## Approaches

| | What it is | For | Against |
|---|---|---|---|
| **1. An existing job as the template** (recommended, as in 697) | the user picks one of their jobs in AI-Toolkit; Studio copies it and changes a few fields | works with every model AI-Toolkit knows, also later ones; the user's own proven settings | the first job for a model has to be made in AI-Toolkit once |
| 2. Studio's own presets | Studio brings a set of settings per model | works without a first job | Studio has to know what every model needs, and to keep up with AI-Toolkit |
| 3. Without AI-Toolkit's server | Studio writes a config and starts `run.py` itself | no server needed | it is not in AI-Toolkit's list, its queue does not know of it, and two trainings could meet on one card |

Presets can be added to 1 later, for a user without a single job. They are not needed for the owner.

## What the user sees

The Train step gets a second button beside "Export for training…":

```
  Check: 97 · Ready                                             Open the check
  [ Train with AI-Toolkit… ]   [ Export for training… ]

  ┌ Train My character, V3 ────────────────────────────────────────────────┐
  │ Like this job   [ redhead_flux_v2 · flux · 3,000 steps · 12 Nov  ▾ ]    │
  │ Name            [ My character_V3          ]                            │
  │ Trigger word    [ mychar                   ]   from the check           │
  │ Steps           [ 3000 ]                                                │
  │ Pictures        ☑ Ready (31)  ☑ Not rated (6)  ☐ Trash (2)              │
  │ Test prompts    mychar sitting in a café …                     Change…  │
  │                                                                         │
  │ ! Studio's engine holds 9 GB of the graphics card. It is stopped first. │
  │                                            [ Cancel ]  [ Start ]        │
  └─────────────────────────────────────────────────────────────────────────┘
```

(The numbers are examples.) After "Start" the Train step shows the run, and so does the footer in one line ("Training · 1,250 of 3,000 · 48 min left"):

```
  My character_V3      Training · 1,250 of 3,000 · 48 min left      [ Stop… ]
  Step 0        Step 250      Step 500      Step 750      Step 1000
  [picture]     [picture]     [picture]     [picture]     [picture]
```

When it is done: "Which one is the best?" The columns are the saved steps, the rows the test prompts. A click on a column chooses it, "Add to my LoRAs" copies that file.

## Three issues, three PRs

Each is of use on its own.

1. **Start a training:** the dialog, and one line with its state in the Train step (waiting, training 1,250 of 3,000, finished, failed) with "Stop…". Studio finds the training again after a restart.
2. **Watch it:** test pictures as they come, time left, the footer's line, the last lines of the log when it failed.
3. **Bring it home:** the comparison by steps, the copy into the LoRA folder, trigger word and dataset in the LoRA Viewer.

## How it works

Read on 2026-12-31 from the code of the owner's AI-Toolkit (`35b1cde`, 2026-03-10) and the newer one the old issues describe (`e811eda`, 2026-12-01). **None of it was tried on a running
AI-Toolkit.**

- **The door:** AI-Toolkit's own server on this PC, port 8675 unless the user says otherwise. Only an address of this PC is accepted. One class talks to it (`IAiToolkit`); pages never do.
- **The calls,** in both versions: `GET /api/jobs`, `GET /api/jobs?id=`, `POST /api/jobs`, `GET /api/jobs/{id}/start`, `GET /api/queue/{gpu_ids}/start`, `GET /api/jobs/{id}/stop`, `/samples`, `/files`, `/log`. "Start" alone
  only puts the job into the queue; without the queue's own start it waits for ever.
- **When the server is not running:** Studio says so and shows the folder with its start script. It looks again when its window gets the focus. (Whether Studio may start it: question 2.)
- **What is changed in the copy of the template:** the name, the folder of the pictures, the trigger word, the steps and the test prompts. In these prompts the template's trigger word becomes the new one. Everything else stays.
  - Datasets for regularization stay. Of the others one is left, with the settings of the first.
  - **A template whose dataset has control pictures or masks is not offered:** they belong to other pictures.
- **A name is used once.** AI-Toolkit goes on from the newest file it finds in the folder of that name, also when the job itself was deleted. So: the server refuses a name it has (409), and
  after creating the job and **before starting it** Studio asks for its files. When there are any, it takes the next name (`_2`, `_3`) instead of starting.
- **The pictures** go through the export that is there (`DatasetExport.ToToolkitAsync`), into a folder with the name of the job, so that a second training of the same version never changes the pictures of the first.
- **The trigger word** is not written into the captions. AI-Toolkit puts it in front of each caption that does not contain it. It compares upper and lower case, Studio's check does not: the dialog names the captions that have it in
  another case, because these would get it twice.
- **The settings call** is the only way to the folders the user may have moved, and its answer holds the Hugging Face token. Studio reads the two folders out of the stream, keeps nothing else, and never logs the answer.
- **What Studio remembers:** the job's id, its name, the time and the template's name, in the version's folder in a file of its own, as the check does. Never a key in the old app's `config.json`.
- **While it trains** Studio asks every 5 seconds when the Train step is open, else every 30. An AI-Toolkit that does not answer is "not reachable", never "failed".
- **The graphics card:** Studio's engine is stopped before the start, and captions wait with a sentence while a training Studio knows of is running.
- **SFW mode:** outside its page a run has no name. The test pictures of an NSFW version are only in that version, which SFW mode hides as a whole.
- **The log:** a step for the start with what was changed, one line when it ends. Names and paths in the detail.

## Tests

On a made-up server that behaves as the code above says: a name that is taken, a folder with old files, the queue that has to be started, a server that goes away and comes back, a job deleted in AI-Toolkit, a sign-in that is asked for,
settings with a token (which must be in no line of the log). On screen on the BenQ. **The last check is a real, short training of a copy of a small set,** and needs the owner's word.

## My calls (the owner may overrule any of them)

- The first PR has no progress pictures: starting is the part that saves the most work.
- "Stop…" asks first, and says that what was saved until then stays.
- Studio never starts a training by itself, also not after the check says "Ready".
- An AI-Toolkit with a password (`AI_TOOLKIT_AUTH`) is recognized and named; Studio does not take the password in the first version.

## As built: the start (issue 147)

Built with the recommended answers to the questions below, as far as they can be taken back: the template is the way, and **Studio does not start AI-Toolkit itself** (question 2 is open).

- "Train with AI-Toolkit…" on the Train step is the main button; "Export for training…" is under it. The dialog asks AI-Toolkit when it opens, and again whenever Studio's window gets the focus. What stands in the boxes stays.
- **What is not copied** (review round 1): the process' own name, the upload to Hugging Face, `dataset_path`, a trigger word and other caption settings of the old pictures, `start_step`, a caption for pictures without
  one that holds the old word when there is no new one, and every folder of pictures but the first. **What is copied and said:** another LoRA the job goes on from, a caption for pictures without one, that it is a job for videos.
  A job that trains a whole model, or a slider, is no template.
- **Also not copied** (review round 2): the report to Weights & Biases, and test pictures of its own for the time before the training. A folder that is listed twice, for two sizes or for pictures and videos, stays listed twice.
- **When AI-Toolkit's datasets folder is Studio's own** (review round 3), the copy of the pictures is a dataset in Studio too. That of an NSFW version is marked NSFW there.
- **"Differential Output Preservation"** has a box of its own in the dialog, because "woman" is wrong for a man. AI-Toolkit needs a trigger word for it, and so does the dialog.
- **What AI-Toolkit would stop at is said before the start:** `${` in a name, a trigger word, the word for what it is one of, or a prompt, and a letter in the name that Windows' code page does not have ("花", "Ł"). The proposed name has none of these.
- Each test prompt keeps its own settings (size, seed), wherever it stands now. A further one gets those of the last. A job without settings for test pictures makes none.
- Only jobs with the very same cards wait for each other in AI-Toolkit: the dialog says when one of another queue is on the same card.
- Everything is prepared before the job exists: the pictures are copied into a new folder first, then the job is made, then it goes into the queue, and the card's queue is turned on last. A start that is cancelled or fails before the job
  exists takes its folder away again. One that fails after it leaves the job in AI-Toolkit and in the version's list, and the page says so.
- A job that has only been made waits for ever without its queue. When other jobs wait in a queue that is off, they start too: the dialog says how many.
- A job that was put back when its queue was stopped blocks that queue for ever in AI-Toolkit. The dialog says so.
- "Stop…" sets AI-Toolkit's stop mark for a running job. A waiting one is taken out of the queue instead.
- **The list of trainings** is the version's own file (`.studio-trainings.json`). The step asks every 5 seconds while something in it is not finished, and nobody when it is not open.
- **SFW mode:** AI-Toolkit knows no NSFW. The template list leaves out the jobs Studio started from an NSFW version, and those that learn from its folder, and those with the name, or a picture folder with the name, of one or of a training that was started from one (a clone keeps that folder). When the trainings of an NSFW version cannot be read, only jobs that were
  started from another version are shown. **Any other job is shown by its name,** also one the user made by himself elsewhere.
- **Not built of the design:** captions do not wait while a training runs. The caption dialog only says when the card is nearly full.
- A training whose program was killed still counts as running in AI-Toolkit, so Studio shows it so. "Mark as stopped" there ends that.
- The number of the old app's training runs is shown only when there are any.
- On screen it was looked at in a browser with a made-up AI-Toolkit, at 1,400 and 1,000 px. **No real AI-Toolkit was asked and nothing was trained:** that needs the owner's word.

## As built: bringing it home (issue 149)

- "Add to my LoRAs…" stands on each training of the list. The dialog shows the saved steps as columns with their test pictures, the newest first and chosen. A click on a picture chooses the step, and that picture for the card.
- **AI-Toolkit is not asked for it,** only for the job's settings: the files are read from the folder that was noted at the start. So it also works when AI-Toolkit is off, and when the job was deleted there.
- **It also works while the training runs.** The copy refuses a file that is not whole, was written in the last 10 seconds, or changes meanwhile, and leaves nothing behind.
- The base model is proposed where the job's settings leave no doubt. Otherwise it has to be chosen: the subfolder and the filter of the LoRA Viewer follow from it.
- The file is called after the LoRA, a step with its number behind it. Another file of that name is never replaced. The very same file is taken as it is.
- In the LoRA Viewer it is one card for each name, with a version for each step.
- **Review round 1:** the same step added again renews its version. A LoRA whose file was deleted, and whose place the new one takes, keeps its card data but has no file any more. A training of Wan 2.2 14B with one half only can be added.
  The last file is shown with its step, which it says itself. A picture that cannot be taken is said. What a Studio that was closed while it copied left behind goes with the next copy into that folder.
- **Review round 2:** a step that is added again takes the picture that is chosen now, beside the one it has. Of a pair only the missing half is put back. When another file has the name, the page says which name the new one got. A version that is
  marked NSFW while the copy runs makes an NSFW LoRA. A cancel that came too late does not end the next try.
- A LoRA from an NSFW version is NSFW, and the dialog says so.
- It was looked at in a browser with made-up files, at 1,400 and 1,000 px, up to the card in the LoRA Viewer. **No file of a real training was ever added.**

## As built: seen from every page (issue 151)

- The footer says "Training: step 1,200 of 3,000", "Training waits", "Training stops…", and at the end "Training finished" or "Training failed". With several it is the one that is furthest: "2 trainings: step …". A click opens the Train step.
- **An end stays there until it was seen,** by a click or on its Train step, also over a restart. After a restart it is there as soon as the datasets were read: Studio does not read them only for this.
- It names no training. In SFW mode the click on one of an NSFW version leads to the Datasets page, which hides that version and counts it.
- When AI-Toolkit does not answer, the last known state stays, with a grey dot and the reason as its tooltip.
- "Write captions…" says that a training runs, and "Write a better caption" asks before it starts the engine.
- The time left is not shown: AI-Toolkit tells the speed only as a text, and test pictures and saving take time of their own.
- There is no Windows notification. It would be the first one of Studio.

## As built: the test pictures (issue 153)

- "Test pictures" on a training opens a table below it: a column for each step, the newest first, a row for each prompt with its text. Step 0 is "Before". The Train step takes the whole width while it is open.
- It fills by itself while the training runs, and it is there afterwards, also when AI-Toolkit is off or has forgotten the job. Then the rows are only numbered.
- A click opens the viewer; its arrow keys go through the table row by row.
- A step whose file is there has "Add…", which opens "Add to my LoRAs…" with that step. The others say "no file": AI-Toolkit keeps only the newest ones. A step that was added says "In your LoRAs", with or without its file.
- A model for videos makes moving pictures (animated WebP), which are shown as they are. Video files are not.
- The prompt comes from the job as it is now, with the trigger word in its place. When the prompts were edited in AI-Toolkit later, older pictures stand beside the new text, because the picture does not say what it was made from.

## Questions for the owner

1. **Is the template the right way?** It needs one job per kind of model that was made in AI-Toolkit once. Recommended: yes.
2. **May Studio start AI-Toolkit when it is not running?** Its start script also asks Git for updates, and opens a window. Recommended: yes, on a click, and Studio never stops it.
3. **Which finished file goes into the library:** always asked, or the last one by itself? Recommended: ask, with the last one chosen.

## As built: the trainings beside each other (issue 159)

"Compare" stands beside "Trainings" as soon as a version has two of them. It shows a column for each training: how far it got when that was not to its end, how many pictures it learned from when the numbers differ, the settings that differ, and below them its newest test picture for each prompt with the step below it. Everything is read from the trainings' own folders, so it also works while AI-Toolkit is off and for jobs that were deleted there.

Known and left as it is:

- The newest pictures of two trainings may be of different steps. The step stands below each.
- What one test picture was made with besides its prompt (its own size or seed) is not compared.
- Trainings of two versions cannot be compared.
- Of the pictures and captions each training learned from only the number of pictures is compared, as long as AI-Toolkit's copy of them is there. When the settings are the same, a sentence says that the set may not be. One whose settings nobody knows is named there.
- The settings are those of a training's last start: AI-Toolkit writes them anew when it goes on, so one that went on with another learning rate shows only the new one.
- The prompts are those of the last start too. When they were changed there, an older picture stands beside a prompt it was not made from, and with the test pictures switched off the old ones are only called "Prompt 1", "Prompt 2".
- "Not given" means that AI-Toolkit takes its own value, which may be the one another training names. For a LoKr of full rank the rank means nothing.
- A stopped training is said to have got as far as its last saved file while AI-Toolkit does not answer, which may be a little less than it did.
- In SFW mode the negative prompt and the caption for pictures without one are only "Text 1" and "Text 2": they may come from the job of an NSFW set.
