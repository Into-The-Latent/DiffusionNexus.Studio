# Compare the trainings of a version

**Goal:** two or more trainings of a dataset version stand side by side: their newest test pictures and the settings that differ.

**Why:** that is how one learns what works. Studio lists the trainings, and what made them different is nowhere to be seen.

**Spec:** `docs/superpowers/specs/2026-12-31-road-to-training.md`, row 6. It builds on #147 and #153.

## Decided

- **Where:** a button "Compare" beside the heading "Trainings", from two trainings on. It opens a table between the heading and the rows, in the page, because the image viewer lies below dialogs.
- **How it lies:** a column for each training, the newest first as in the list; the first column stays in place. First the test pictures, a row for each prompt, then the settings.
- **The settings are those the training ran with:** `.job_config.json` in its folder, which AI-Toolkit writes at each start. Only when there is none, what AI-Toolkit tells of the job. So it works without AI-Toolkit, and Studio stores nothing.
- **Only what differs is shown,** by names a person knows ("Learning rate", "Rank"). A setting Studio has no name for is shown under its own name in AI-Toolkit, never left out: Studio does not know every model's settings.
- **What always differs says nothing** and is left out: the name, the folders, the database, the test prompts (their pictures show them) and what only concerns the log.
- **A training whose settings nobody knows** has "Not known" in its column and is not compared.
- **A path is shown by its last part.** In SFW mode it is "A file on this PC": it may name what SFW mode hides, as the template's name may.
- **The test picture of a prompt** is the newest of the training that belongs to this very prompt, by its text with the trigger word taken out, because each training may have another word. Its step stands below it. Prompts nobody else has get their own row.
- **A click opens the image viewer,** row by row.
- It is read when it is opened and whenever the list draws itself, one read at a time, off the page's thread.

## Tasks

1. **Core:** `TrainingSettings.Read(folder)` and `TrainingSettings.Compare(configs, hidePaths)` give `SettingRow(Name, Values)`. Check: `TrainingSettingsTests`.
2. **Page:** `CompareTrainings.razor`, the button in `TrainingList.razor`, CSS. Check: `CompareTrainingsTests`, and a look at 1,400 and 1,000 px.
3. **Documents:** CLAUDE.md, the design's "As built", the road map. Whole suite, PR, three review rounds.

## Review focus

- Numbers written in two ways (0.0001 and 1e-4) are the same setting.
- A setting one training has and the other does not.
- Two folders of pictures in a job, or several sizes.
- Ten trainings beside each other.
- A training that has only just begun: no settings file, no pictures.
