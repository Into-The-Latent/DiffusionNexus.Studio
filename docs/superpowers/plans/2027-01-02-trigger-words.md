# Trigger words: good advice, and no false alarm (#201)

> Executed inline with superpowers:executing-plans, test first.

**Goal:** Wherever Studio asks for a trigger word, the same short help says what it does and what speaks for a name, an invented word or none; and a caption without the word is no fault when the training adds it.

**Spec:** [the research](../specs/2027-01-02-dataset-rating-research.md), "Trigger words"; the approved mock-up `docs/superpowers/specs/assets/2027-01-02-dataset-rating/mockup.html` ("Do I need one?").

Builds on the rating (#199, #200), which has to be merged first.

## Decided

- **The advice is a rule in Core** (`TriggerAdvice`), the sentences are in `TriggerWords` (Electron), and one window, `TriggerHelp`, is used in five places: the step Check, "Write captions…", the dialog for dropped pictures, and the two training windows. "Add to my LoRAs…" has none: that LoRA is trained already, with the word it has.
- **It never refuses a word.** What speaks against one stands in amber in place of the link "Do I need one?", so nothing moves, and the whole sentence is its tooltip and stands in the window.
- **What it may say:** that everyday words are bad, and long random strings too, was tested, on an older kind of model. That a name or an invented word is better on newer ones is not known, and the window says so.
- The texts follow what the LoRA learns. Where that is not known, they are those of a character.
- **"The trigger word is missing" is a Note, for every kind.** AI-Toolkit puts the word in front of each caption that lacks it (read in its code; not where the letters stand in a longer word). Nobody does so for Civitai until Studio sends the pictures there (#183). So it holds no dataset back, in the rating either.
- **The export says it instead**, for who trains with another program: how many captions do not hold the word. It changes no caption.
- Captions of the word alone are a Note already (`SameCaptionOnAll`).

## Tasks

1. **Core.** `Datasets/Checking/TriggerAdvice.cs`: `enum TriggerDoubt { None, KnownWord, Random }`, `TriggerAdvice.Of(string? word)`. Known: every word of it is an everyday one ("woman", "a dog", "1girl", "style"). Random: one piece of six signs or more in which letters and digits take turns at least four times, without a vowel and without 0, 1, 3 or 4, which stand for one. (As built, after two reviews: every wider rule warned of names, "porsche911gt3rs", "m4r15s4", "jnnfrlwrnc". Most random strings pass now, and "Studio knows nothing against it" promises nothing.)
   `CheckRules`: `TriggerMissing` is a `Note`. Tests: `TriggerAdviceTests`, `CheckRulesTests.AMissingTrigger_IsNoFault`, `CheckRatingTests` (the word holds nothing back).
2. **Words.** `Services/Datasets/TriggerWords.cs`: `Link(word)`, `Advice(choice, word)`, `Choices(kind)`, `Tip`. `CheckWords` and `RatingWords` for the missing word. Tests: `TriggerWordsTests`.
3. **The window.** `TriggerHelp.razor` (`Kind`, `Word`, `OnUse`, `OnClose`), `TriggerLink.razor` (`Word`, `OnClick`). "None" turns the box off and gives back an empty word; the sentence has a line that is always there. Tests: `TriggerHelpTests`.
4. **The five places**, each after its own dialog and never inside it: the keys of one dialog inside another reach both. Tests in each page's own class: the window opens, its word arrives, Esc closes it alone.
5. **The export's line.** `ExportDialog` gets `Trigger`. Test in `ExportDialogTests`.
6. CLAUDE.md, the design's "As built", a look in a headless browser (1,280 and 1,000 px), the whole test run, the pull request, three reviews.

## Out of scope

Putting the word into the captions with a click (#209). The same set trained twice to compare (needs the owner's graphics card and word).
