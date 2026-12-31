# Dataset check, part 4 (the second opinion): the trial that comes first

**Spec:** `docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md`, "Layer 3" and "What the builder has to do about it": *PR 4 begins with a trial, before any page is built. The engine's model must confirm
at least 8 of 10 wrong captions and reject at most 1 in 20 good ones. If not, stop and tell the owner; parts 1 to 3 stand without it.*

**Branch:** `feature/second-opinion`, from part 2 (#145) and part 3 (#146) together, both not merged yet.

This plan ends with the trial. The rest of part 4 (the run, the page, "Write better captions for all") is planned when its result is known: whether the model may change a weight, and whether its words about colours are
good for anything, decides what is built.

## Decided

- **The question is an ordinary caption job** with another instruction, so it runs with every model and needs no node of its own. The answer is a small JSON object: `fits`, and `wrong`, the words of the caption that are not true.
- **What cannot be read is no opinion.** A word that is not in the caption is dropped: the model made it up.
- **Low temperature is not needed:** the job's 0.3 is kept, so that the trial measures what will run.
- The trigger word is named in the question as a name, or the model calls it wrong.
- What a caption leaves out is no fault; the question says so.

## Task 1: the question and its answer

`Engine/Running/CaptionQuestion.cs` with `CaptionQuestionTests`.

- [x] `Of(caption, trigger)`: the instruction. `Read(answer, caption)`: a `CaptionOpinion(Fits, Wrong)`, or null.

## Task 2: the trial

`Electron.Tests/Services/Datasets/Checking/SecondOpinionTrial.cs`, opt-in.

- [x] Own captions, the neighbour's, one from further away, and another colour, taken evenly from all sets. It prints numbers alone, in all and per kind, and the time per picture.
- [ ] **Run it on the owner's PC.** It starts the owner's real engine and fills the graphics card for about 15 minutes: only with the owner's word.

```powershell
$env:STUDIO_TESTS_ENGINE = 'E:\DiffusionNexus Studio Engine'; $env:STUDIO_TESTS_CHECK_SETS = 'X:\copies of sets'; dotnet test tests/DiffusionNexus.Studio.Electron.Tests -c Release --filter SecondOpinionTrial --logger "console;verbosity=detailed"
```

It reads the engine's folder and starts ComfyUI from it, as Studio does. It changes neither the engine's note nor the sets. Another model can be tried by choosing it in Studio first.

## Task 3: after the trial

- [ ] Write the numbers into the design ("What was measured"), and plan the rest, or stop.
