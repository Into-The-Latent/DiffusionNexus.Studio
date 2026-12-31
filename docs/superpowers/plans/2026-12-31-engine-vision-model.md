# The engine's vision model can be replaced: plan

> Executed inline with `superpowers:executing-plans` and `superpowers:test-driven-development`.

**Goal:** the user can put another model into Studio's engine, above all a newer Qwen from his own files, and never ends up with one that does not work.

**Spec:** "The vision model can be replaced" in `docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md` (on `feature/dataset-pre-check` until that is merged). Branch
`feature/engine-vision-model`, from `main`: nothing here needs the dataset check.

## Constraints

- `CLAUDE.md`, "The engine": two doors, state instead of events, nothing throws for what goes wrong, processes through `IEngineProcess`, who may delete.
- **No test installs, starts or downloads anything.** The try with a real engine waits for the owner's word; the PR says so.
- An engine that is there today (a note without the new fields) goes on as it is.
- No new library.

## Decisions

| Question | Decided | Why |
|---|---|---|
| What a model is | `ModelFiles` gets `Handler` ("qwen3" when nothing else is said) | everything that uses the engine passes this record already, so captions and tries follow by themselves |
| How the kind is known | from the file's own header: GGUF names its `general.architecture` first ("qwen3vl"; "clip" for the file that sees). One table: `qwen3vl*` → `qwen3`, `qwen35*` → `qwen35`, `qwen4*` → `qwen4`, else `generic` | better than the file's name, which anybody can change; a swapped pair is recognized. `generic` reads the way to talk from the model file, so an unknown kind mostly works |
| What the user can say himself | Qwen3-VL, Qwen3.5, Qwen4, "Let the file say" | the handlers the node pack has for the Qwen family, and its general one |
| Thinking models | thinking is off (`enable_thinking` false; for Qwen4 `qwen4_reasoning_effort` "off"), and a `<think>…</think>` in front of an answer is cut off. One without an end is no caption | thoughts must never get into a caption file |
| The order of a change | look at the files, start the engine, test caption with the new model, unload, only then the note. Any failure or stop leaves the note as it was | the design: the old model stays until the new one has worked |
| Where it is told | `EngineState.ModelChange`: name, whether it is over, the problem. `Stage` stays `Ready` | the engine is there all the time |
| What cannot happen at the same time | a change is refused while the engine has work; a caption run is refused while a change goes on; removal is refused as for any work | "a run that goes on keeps the model it began with" |
| Studio's own model | the entry's, as the installation chooses it for the card. When its files are not there, they are fetched by the queue, with the progress on the page | going back must be possible |
| Files of the user | never copied, moved or deleted. The note says `ownModel`, and the removal counts them as the user's also when they lie in the engine's folder | they are his |
| "Remove the old model" | the page names what Studio fetched into the engine's folder and does not use any more, with its size, and "Delete…"; the dialog says that it is for good and can be fetched again | `EngineRemoval` alone deletes in there |
| The own model is gone | "Its model is missing" offers "Change…", never "Fetch it" | fetching would put another model in silently |

## Tasks

Each ends with a build without warnings and its tests green.

### 1. What a model file is (Engine project, `Catalog/`)

- `ModelFiles(string Model, string Projector) { string Handler = ModelKind.Qwen3 }`.
- `ModelKind`: the four handlers with their names for the page, `Of(architecture)`.
- `GgufFile.Read(path)`: `GgufFile(string? Architecture, string? Name, long Bytes)`; reads the texts at the start of the header, 1 MB at most. Throws `InvalidDataException` for no GGUF, the I/O error for
  a file that cannot be read.
- `OwnModel.Look(model, projector)`: the pair with its kind and name, or a sentence: not a GGUF, one of them is not there, both are the same file, swapped (says so), two files that see, two models.
- Tests: made headers (version 2 and 3, other values before the name, an array in between, cut off, a wrong length that would ask for gigabytes), each sentence, the table.

### 2. The job (`Running/CaptionJob.cs`)

- `chat_handler` from the model, thinking off, the cut of `<think>`.
- Tests: the config for each handler; an answer with thoughts, with only thoughts, with thoughts without an end.

### 3. The note and the removal

- `EngineNote.Handler`, `OwnModel`; `ModelFiles` carries the handler. A note without them is a Qwen3-VL of Studio's. The installation's step 6 sets both back.
- The removal: the user's own files are "other files"; the part is called "Caption model". `UnusedModelAsync` / `RemoveUnusedModelAsync` in `EngineRemoval`: fetched files in the engine's model folder that the
  note does not name. Never while a download into it goes on.
- Tests: an old note, a new one read back, the counts, only the unused ones go.

### 4. The change (`EngineHost`, `IEngine`)

- `ModelOfferAsync()`: Studio's own model (name, bytes to fetch, where it is), or why not. `LookAtModel(model, projector)`: task 1's look, plus a warning when it is larger than the card.
- `ChangeModel(ModelChoice)`, `StopChangingModel()`, `RemoveUnusedModelAsync()`.
- `ModelChanger` does the work: fetch when needed, the test caption with the installer's rules (shared code, not a copy), the note, unload.
- `CaptionWriter` refuses a run and a try while a change goes on.
- Tests on the fakes: it works; the caption fails; the engine does not start; stopped in each step; Studio closes; the note cannot be written; refused while a run goes on, and the other way round; two at once;
  the state while it goes.

### 5. The page

- The Engine page: the row "Vision model" with name, kind, folder and "Change…"; the progress with "Stop"; the sentence after a failure with "Show in the Console"; the unused model with "Delete…".
- `ChangeModelDialog`: the two ways, two "Choose…" with the file picker, the kind (preset from the file), what is wrong in a sentence, the warning about the card. `DeleteModelDialog`.
- No text names Qwen3-VL as "the" caption model any more, except where that very model is offered.
- bunit: each state, both ways, the refusals, the switch while the dialog is open.

### 6. The end

- `CLAUDE.md` "The engine", whole suite, on screen with a scratch data folder on the BenQ as far as it goes without an engine, fresh review, fixes test first, PR.

## Review Focus

1. A failure at any point of the change: the old model must go on, and nothing half done may be in the note.
2. The user's own files must never be deleted or counted as Studio's.
3. A damaged, huge or hostile GGUF header: no crash, no gigabytes of memory.
4. A caption run, a try, a removal, a second window and the end of Studio during a change.
5. An engine of today, with its note as it is.
