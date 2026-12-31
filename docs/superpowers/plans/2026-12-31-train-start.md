# Start a training in AI-Toolkit: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** From a dataset's Train step a training starts in the user's own AI-Toolkit, like one of the jobs that are there, and the step shows how it goes.

**Architecture:** Core holds what needs no web: which job can be a template, what a copy of it says, and the file a version remembers its trainings in. `AiToolkitClient` (Core, `HttpClient` alone) is the only
class that talks to AI-Toolkit's server. `Trainings` (Electron, a singleton) does a start from end to end; the dialog and the Train step only ask it.

**Spec:** `docs/superpowers/specs/2026-12-31-train-with-ai-toolkit-design.md`, its first issue. **Base:** the branches of #141 (the trigger word, the verdict) and #142 (the export a trainer can read).

The owner asked on 2026-12-31 to go on without him. So the proposal is built with its recommended answers where that can be taken back, and with the careful one where it cannot: **Studio does not start AI-Toolkit itself**
(question 2 stays open), it opens the folder with the start script.

## Decisions

1. **Only this PC:** `http://127.0.0.1:8675` is fixed (AI-Toolkit's own start command has the port in it). No proxy, no redirects, 10 s per call, an answer of 32 MB at most.
2. **Folders come from its settings call.** The answer holds the Hugging Face token. It is read token by token with `Utf8JsonReader`, only `TRAINING_FOLDER` and `DATASETS_FOLDER` become strings, and the bytes are overwritten afterwards. No answer of
   that call is ever logged or put into an exception.
3. **A job can be a template** when it has exactly one process with a `model`, a number of `train.steps` and at least one dataset that is not a regularization one, and when no such dataset has another path than its folder (a mask, a control
   picture, …: every non-empty `*_path*` key but `folder_path` and `dataset_path`). Others are listed with the reason, not hidden.
4. **What a copy changes:** `config.name`, the process' `training_folder` (the one AI-Toolkit has today), `trigger_word`, `train.steps`, the prompts, and the datasets: regularization ones stay, of the others the first stays with the new folder and
   `caption_ext` "txt". Everything else stays, also keys Studio does not know. The old trigger word in the prompts becomes the new one (whole words, case ignored) when the template is chosen; what stands in the box then counts.
5. **The name** is free when no job has it, no folder of it is in the training folder (AI-Toolkit goes on from what it finds there, also when the job is gone) and none in the datasets folder. `DatasetNames.WhyNot`, and no `[` or `]`: AI-Toolkit searches
   its saved files by a pattern. Proposed is `{dataset}_V{n}`, then `_2`, `_3`, …
6. **The order of a start:** ask again for jobs and folders → check → copy the pictures → create the job → write it into the version's file → Studio's engine off → put it into the queue → start the queue. Until the job is created, Cancel and a failure leave nothing
   (the new picture folder goes again). After that nothing is cancelled any more; what fails is said with where the job is by then.
7. **The queue:** starting it also starts what waits there already. The dialog says so with the number, when the queue of that card is off and jobs wait in it, and says when another one is training: then the new one waits.
8. **The engine:** it is turned off right before the queue starts. While captions are written, or an installation or a change of the model goes on, a start is refused with a sentence.
9. **`.studio-trainings.json`** in the version's folder: id, name, time, template's name, output folder. Studio's own file, as `.studio-check.json`: never in an export, not taken along into a new version (it was not trained), moved into V1 with an
   old dataset. Unread is not empty; a newer or damaged file is never written over (damaged: set aside as `.bad`).
10. **The state** is asked for every 5 s while the Train step is open, by id. AI-Toolkit that does not answer: "not running", with what is known. A job that is not there any more: "Not in AI-Toolkit any more", with "Remove from this list".
11. **Stop…** asks first. A running job gets AI-Toolkit's own stop mark; one that still waits is taken out of the queue (`mark_stopped`), because the mark alone would stop nothing there. Studio never deletes a job, a folder of a training or a checkpoint.
12. **The trigger word:** AI-Toolkit puts it in front of each caption that does not hold it exactly. The dialog counts the captions that have it in another case, because they would hold it twice.
13. **SFW mode** needs nothing of its own: the step belongs to a version that SFW mode hides as a whole. Log messages name nothing; names are the detail.

**Out of scope (their own issues):** test pictures, time left, the footer, the comparison and the way into the library, several datasets, Civitai.

## Tasks

1. `Core/Training/ToolkitJob.cs`, `TrainingTemplate.cs` with tests: decisions 3 to 5.
2. `Core/Training/TrainingFile.cs`, `DatasetEditor` (V1) with tests: decision 9.
3. `Core/Training/AiToolkitClient.cs` (`IAiToolkit`) with tests on a made-up handler: decisions 1, 2.
4. `Electron/Services/Training/Trainings.cs` (`ITrainings`) with tests on a made-up AI-Toolkit and temp folders: decisions 5 to 8, 10, 11.
5. `TrainDialog.razor`, `TrainingRow.razor`, `TrainStep`, `VersionView`, styles, `AddSingleton`, bunit tests; CLAUDE.md, "As built". On screen on the BenQ against a made-up server.

Each task: test first and seen failing, then green, then a commit. At the end `dotnet build` with 0 warnings and the whole suite, a PR, three review rounds.
**A real training is not part of it:** it needs the owner's word.
