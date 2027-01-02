# The dataset pre-check

Date: 2026-12-30. Status: approved by the owner on 2026-12-30.

## Intent

The owner's top priority is automated LoRA training: "I want to throw images in, I want to get captions out, and I want to hand it off
to AI Toolkit or to Civitai." Training costs hours or money, so a bad picture or a wrong caption should be found before it, not after.

The old app has such a check (Dataset Quality). The owner wants it back, "so that it says if a picture is off in terms of color or if the
captions are wrong", and wants it to be "the best LoRa pre-check ever made" (2026-12-30).

The old one was read completely and run on copies of real training sets. Its list of checks is good. Its measuring is not:

- It never compares a caption with its picture. With 10 of 37 captions on the wrong picture its score stays 88.7, "Excellent".
- It finds no JPEG damage at all (0 of 27, down to quality 8), because it shrinks the picture first.
- It calls dark scenes "severely underexposed" and hardly notices a colour cast.
- Its one-click fixes write wrong text ("t-shirt" becomes "t-top").
- Its score averages problems away.

So Studio keeps the list and measures anew.

## Goals

- One look tells whether a version is ready to train: a verdict, a number, and the pictures to look at first.
- Wrong captions are found on any PC, without a graphics card. With Studio's engine they are also explained, with a better text ready.
- Every finding says what is wrong, how Studio knows, and lets the user act on it right there.
- **Every AI model is local and can be replaced** (owner, 2026-12-30: "it will be a local AI model that is replaceable"; "I want to use Qwen, but
  maybe I want to upgrade to a different or newer Qwen version"). A newer Qwen needs no new version of Studio: the user names its files.

## Non-goals

- Starting a training. AI-Toolkit and Civitai are the next two designs; they build on this one's verdict.
- Changing pictures (sharpening, cropping, removing a colour cast). The Image Editor is hands off until the owner says otherwise.
- Checking videos. They are counted and named as not checked.
- A spelling check. Trigger words, names and tags are not in dictionaries, and the old one needs a dictionary file per language. The vision model
  sees a nonsense word where it matters.
- Judging taste ("aesthetic score"), recognizing a face, finding Glaze or Nightshade. The old app planned these and never built them.
- Another tagger to choose. It sits behind the seam `IPictureTagger`, so it can be replaced in the code; its word list and its limits belong together.
- Updating the engine itself (ComfyUI, its node pack). That is "Installations" in the Installer Manager.

## Anti-goals (a failure even if it technically works)

- **"Ready" for a set that is not.** What was not checked is said, always.
- **Crying wolf.** A check that names good pictures teaches the user to ignore it. See "The bar for a check".
- **A caption changed without the user having seen the new text.**
- **A picture or a caption leaving the PC.** Nothing here asks a server; only the models' files are downloaded, once.
- **A second way** to delete, rate, write a caption, show a picture or run the engine. All of these exist.

## Approaches

| | How it works | For | Against |
|---|---|---|---|
| 1. Bring the old one over and repair it | the old services, with their faults fixed | the least work | still never looks whether a caption fits its picture |
| **2. Rebuild it in layers** (picked by the owner, 2026-12-30) | quick picture and text checks; then the tagger; then the engine's vision model for what is doubtful | finds wrong captions on every PC, gets better with the engine, fast where it can be | the most parts |
| 3. Let the vision model judge everything | every picture goes to the engine | could explain the most | needs the engine and a free card each time; slow; nobody has measured it |

## Four issues, four PRs

Each can be judged on screen and is useful without the later ones.

1. **The Check step with the quick checks:** the page, verdict, number and actions; pictures, duplicates and the captions' text.
2. **Captions against pictures:** the tagger as the second layer, and what all pictures share.
3. **The engine's vision model can be replaced:** in the engine's settings; captions use it at once.
4. **The second opinion:** the vision model looks at doubtful captions and offers a better one.

## What the user sees

### Where it is

A new step between Captions and Train: `Images / Captions / Check / Train` (`?step=check`). The Train step gets one line above its
button: the last verdict, or "Not checked yet", with a link to the step. **It never blocks:** exporting works with any verdict.

```
Datasets › My character   V3 ▾      Images   Captions  [Check]  Train
┌──────────────────────────────────────────────────────────────────────────┐
│  ◔ 84     Look at these 6 pictures first                                 │
│           31 of 37 pictures are in order · checked today 14:02           │
│  This LoRA learns [a character ▾]  for [Flux, Qwen, Z-Image … ▾]         │
│  Trigger word [mychar      ]                          [ Check again ]   │
│  ✓ Pictures   ✓ Captions' text   ✓ Captions against pictures             │
│  – Second opinion: needs Studio's engine             [ Set it up… ]      │
├──────────────────────────────────────────────────────────────────────────┤
│  [All 6]  Caption 3   Picture 2   Twice 1   Notes 4   Ignored 2          │
│                                                                          │
│  ┌────────┐  0014.png                                                    │
│  │        │  ● The caption does not seem to be about this picture        │
│  │  pic   │    It says: beach, hat, sitting.                             │
│  │        │    The tagger sees: indoors, standing, long hair.            │
│  └────────┘  [ caption box …………………………………………… ]  Undo  Redo              │
│              [Write a better caption]  [👎 Trash]  [It's fine]  ⋯        │
└──────────────────────────────────────────────────────────────────────────┘
```

(The numbers in the sketch are examples of the layout.)

### Checking

- **"Check"** starts all layers that are there. It runs in the background, one check at a time in the whole app, goes on when the page is left, and
  can be stopped. What was found until then stays, marked as incomplete.
- Findings appear as their layer ends. The step says what it does: "Looking at the pictures, 12 of 37".
- **The tagger is fetched only after a question** that names the size (about 380 MB, once), as in the Gallery. "Not now" checks without
  it, and the layer is shown as not done.
- **Which pictures:** all but those rated Trash. Animated pictures count as videos do: not checked, and said.
- Nothing starts by itself. After the captions were written the Captions step offers "Check" as the next step.

### Three settings of the version

- **This LoRA learns** a character / a style / a concept. Proposed from the dataset's category, else "a character".
- **For** which models: "SD 1.5" (512 px), "SDXL, Pony, Illustrious" (1024 px), "Newer models" (1024 px). Proposed: the last one.
- **Trigger word:** proposed when at least half of the captions begin with the same word and a comma, a colon or a full stop. **A proposal is only a proposal:** until the user has confirmed it ("Use it") or typed
  one, a caption without it is no finding, and one Note for the set says "Is “mychar” the trigger word?". Half of a set of tags may begin with "1girl,". Empty means that there is none.

### Findings

Three weights:

| Weight | Means | Examples |
|---|---|---|
| **Fix** | the training would suffer for certain | picture cannot be read; no caption while others have one; the caption is the AI's refusal; trigger word missing (character, concept) |
| **Look** | very likely a fault | caption of another picture; blurred; enlarged; JPEG damage; colour cast; the same picture twice |
| **Note** | worth knowing | everything the check is less sure of; what all pictures share |

- **The verdict:** "Not ready: 2 things to fix" with any open Fix; "Look at these 6 pictures first" with any open Look; else "Ready".
- **Plain "Ready" needs layers 1 and 2, complete, and every caption judged.** Else it is "Ready, as far as it was checked", with what was not: "9 captions could not be compared with their
  pictures", "The captions were not compared with the pictures", "3 pictures changed since the check". The second opinion is not needed for "Ready": a PC without the engine must be able to get there. In PR 1,
  before layer 2 exists, the verdict is always the longer one.
- **The number:** the share of pictures without an open Fix or Look, 0 to 100. Any open Fix caps it at 49, any open Look at 89, so nothing serious can
  hide behind an average. Notes never change it. Findings about the whole set count for the caps only.
- A finding about several pictures (the same picture twice) is one row with all of them.
- **What can be done, per finding:** open it in the shared viewer; edit the caption in place (`CaptionBox`, saved when it is left); rate it Trash;
  Replace…, Show in Explorer, Delete… behind "⋯"; "It's fine".
- **"It's fine"** takes the finding out of the verdict and the number. It is remembered, and comes back when the picture or its caption changes. The
  "Ignored" filter shows them all and can take it back.
- **After an edit** layers 1 and 2 judge the new text at once, from what is known already. A finding of the vision model was about the old text and goes: the user has read it and has
  written or taken another text. An edit never starts the engine; "Check again" asks it about the changed captions that layer 2 finds doubtful or cannot judge.
- **A replaced picture** says "changed since the check" and leaves the number until "Check again", which looks only at what changed.
- **A colour cast is judged against the version's own pictures.** A set that is orange throughout is a style, not a fault.

## The checks

### Layer 1: quick (seconds; every PC)

| Check | How | Weight |
|---|---|---|
| Cannot be read | decoding fails | Fix |
| Blurred or enlarged | detail of the finest band against the next ones, in the sharpest tiles, so a soft background is no fault; under 0.33 | Look |
| JPEG damage | the 8 × 8 grid in full size, all eight phases, in every file type; a real `.jpg` also by its own tables | about quality 50 and worse: Look; about 75: Note |
| Colour cast | the colour of the light (6th-power mean) against the median of the set; over 5 times the set's own spread, at least 25 | Look |
| Empty picture | nearly one single colour | Look |
| Too small | fewer than 64 % of the pixels the chosen model trains with (80 % of the side) | Look |
| Extreme shape | longer than 2:1: Studio says that the trainer crops or shrinks it | Note |
| The same picture twice | equal content; perceptual hash of the picture and of its mirror image; a crop found by sliding one picture over the other (correlation over 0.9). A pair with different captions says so | Look |
| No caption, or an empty one | Fix when other pictures have one, else one Look for the whole set | Fix / Look |
| Trigger word missing | only one the user has confirmed; as a whole word in any case; "mychar," and "Mychar's" have it | Fix; style: Look |
| Trigger word twice | | Note |
| The AI talks | a refusal ("I'm sorry, I can't"): Fix. "The image shows …", "Here is a caption": Note, one for the set | Fix / Note |
| Cut off | ends in the middle of a sentence while the others do not | Note, see "The bar" |
| Tags and sentences mixed | the few that differ from the rest | Note, see "The bar" |
| Same caption on different pictures | on some: one row per caption, with its pictures | Look |
| The same caption on all | the trigger word alone: a Note for the set, because some train that way on purpose. Any other text: one Look for the set | Note / Look |
| Very long for the model | more than 60 words for SD 1.5 and SDXL: AI-Toolkit takes only the first 75 tokens of a caption for them (ComfyUI reads on in chunks of 75) | Note, one for the set |
| Few pictures | fewer than 10 | Note |

Left out on purpose, each because the old one shows that it does harm or says nothing: "underexposed" by fixed limits (night scenes are wanted), the list
of synonyms (different words are different things, and variety is good), the list of forbidden style words, the balance of picture shapes (trainers
sort shapes by themselves; the old score contradicts itself on it). Noise comes along only if it passes the bar below.

### Layer 2: the tagger (about a second or two per picture, on the processor)

- **A caption against its picture.** A caption is compared through the words that the tagger knows, relative to the set: how much more its words are seen
  in its own picture than in the others.
  - *Surely wrong* (Look): it fits its own picture less than the set's average **and** fits at least 20 % of the other pictures as well or better.
  - *Doubtful* (Note): only the second of the two.
  - A caption with fewer than 3 such words that tell the pictures of the set apart cannot be judged. The page says how many.
- **A wrong colour** (Note): the caption says "red hair", the tagger is sure of brown and does not see red. For hair, eyes and clothes.
- **Writing in the picture** (Note, see "The bar"): watermark, signature, web address, logo. Not when the caption names it.
- **What all pictures share** (Note, for the set): something in at least 85 % of the pictures that no more than 20 % of the captions name, from a fixed list
  of background, view, pose, expression and light. "35 of 37 pictures look at the viewer, and no caption says so: the LoRA will learn it as part of
  the character." Being alone in the picture is not on that list.

### Layer 3: the second opinion (Studio's engine)

- The vision model gets the picture and its caption for each *surely wrong* and *doubtful* one, for each wrong colour, and **for each caption the tagger cannot judge**. Those count as judged then. "Look at every picture" in the step's menu gives
  it all of them; the page says how long that takes from the first ones' speed.
- It answers whether the caption fits, and which words do not. When both agree that something is wrong, a Note becomes a Look; a Look it does not confirm becomes a Note that says so.
  What only the vision model finds wrong is a Note. An answer that cannot be understood changes nothing and is counted.
- **A model has to show that it can judge,** because the user may put in any. Before a model's first use here Studio tries it on the version's own pictures: the six whose captions fit best by the tagger, each once with its own caption and once
  with one that belongs to a very different picture. With fewer than 10 of the 12 right it changes no weight and its captions do not count as judged; the page says "This model cannot judge captions reliably. It can still write them." The result is kept for that model.
  A version too small or too alike for the trial uses the model without changing weights.
- **"Write a better caption"** uses the existing `ICaptionWriter.TryAsync`, which saves nothing, with the instruction of the caption dialog as it was
  left and the version's trigger word. The old and the new text stand side by side; "Use it" saves, and Undo brings the old one back. It is there wherever a finding is about a caption and
  the engine is ready, from PR 1 on.
- "Write better captions for all N" does the same for every caption finding and shows them one below the other, each with its own tick, before anything is saved.
- The card: the same question as for captions when it is too full (`TooFullAsync`). At the end the model is taken out of its memory.

## The bar for a check

A check may say **Look** only when it names about 1 in 100 undamaged pictures at most (3 of 295 is the limit, not a miss), measured on at least ten real sets. Up to about 4 in 100 it may be a **Note**.
Above that it is left out. Fix is for facts, never for a guess.

**What nobody has measured starts as a Note.** The run at the end of PR 1 and 2 decides: "cut off" and "tags and sentences mixed" become a Look when they pass. "Writing in the picture" stays a Note until there are ten sets to
measure it on. "Same caption", "too small", "empty picture" and a missing caption are facts and need no measuring.

### What was measured (2026-12-30, throwaway code, copies of thirteen of the owner's training sets, 445 pictures)

The limits were set on three of the sets and then tried on the ten others.

| Check | Found | Good ones named |
|---|---|---|
| Blurred by 2 px | 422 of 422 | 1 of 422 |
| Enlarged from 512 px | 323 of 422 | the same check |
| JPEG quality 50, saved as PNG | 421 of 422 | 0 of 422 |
| JPEG quality 75, saved as PNG | 387 of 422 | the same check |
| Strong orange / blue cast (ten other sets) | 252 / 222 of 295 | 3 of 295 |
| Mirrored copy | all of 135 | see the next line |
| Crop, 10 to 40 % off | 402 of 405 | 0 of about 6,000 pairs; one pair was a real double |
| Caption of another picture, surely wrong | 218 of 377 | 2 of 377 |
| The same, surely wrong or doubtful | 295 of 377 | 13 of 377 |
| Colour word changed | 102 of 172 | 6 of 172, some of them real mistakes |

- 422 and not 445: one set of 23 pictures failed in the throwaway code (it released a picture it still needed). It is in the lines without that number.
- The wrong captions were given to a neighbour in the same set, the hardest case. Neighbours are often alike, so some of those captions really fit.
- **The tagger cannot judge every caption:** 68 of 445 had too few words it knows. In one set of 21 pictures that was all but one.
- A weak colour cast is mostly not found (about 1 in 7 at a more sensitive limit).
- **Not measured:** the vision model as a judge, writing in pictures (only one of the sets has any), the wording rules, noise.

### What the builder has to do about it

- The formulas are at the end of this document. They are to be ported, not invented again; a better one is welcome when the run shows that it is better.
- PR 1 and 2 begin with the measuring code as tests on made pictures (damage of known strength), and end with a run over real sets on the owner's PC that prints this
  table. That run is opt-in, by an environment variable that names a folder, as `STUDIO_TESTS_TAGGER` does. **No picture, caption or name of a real set gets into the repository:** it is public.
- **PR 4 begins with a trial, before any page is built:** the same swapped and changed captions, judged by the engine's model. It must confirm at least 8 of 10 wrong captions and
  reject at most 1 in 20 good ones. If not, stop and tell the owner; PR 1 to 3 stand without it.

## The vision model can be replaced (PR 3)

**Today:** the catalog's entry names the model's files, but Studio's code has "Qwen3-VL 8B" as the title and `qwen3` as the way to talk to it
(`CaptionJob`, `CaptionModel`). The engine's node pack knows more of them, among them Qwen 3.5 and a general one that reads the way from the model file. So
a newer Qwen is mostly a matter of Studio not fixing the name.

- **A model is one value:** a name, the model file, the file that sees (projector), and its way to talk (`handler`). It stands in the engine's note (`studio-engine.json`).
  A note without a handler means `qwen3`: every engine there is today.
- **On the engine's own page: "Vision model"**, with its name and "Change…". The dialog lists
  - the models of the catalog that fit the card, with their sizes. The catalog comes with Studio, as the engine's design decided, so these change only with a new Studio. A newer one shows up as "New: …" and is never
    fetched by itself;
  - **"My own files…"**: two GGUF files and the kind of model (Qwen3-VL, Qwen 3.5, or "Let the file say"). They stay where they are.
    **This is the way to a newer Qwen without waiting for Studio.**
- **The old model stays until the new one has written a test caption**, as step 7 of the installation does. When that fails, the old one goes on and the page says so; the reason is in the Console.
  A model that needs a newer engine says that.
- "Remove the old model" is a separate question, only for files Studio fetched into the engine's folder.
- Everything that uses the engine asks for "the model", never for Qwen: captions, tries, the second opinion. A run that goes on keeps the model it began with; changing it is off meanwhile.
- **Where the handler comes from:** from the catalog's entry when it can say so; else from the file's name by one table in the code. What the catalog's format can hold is the
  builder's to find out; a change of the Installer SDK is not needed for "My own files…" and must not hold this PR up.
- Licence: a model that Studio offers from the catalog needs a licence that allows commercial use, checked by the owner's rule. The user's own files are the user's choice.

## How it works

- **`Core/Datasets/Checking/`** (no UI, no SkiaSharp): findings, weights, verdict and number; all rules about text; duplicates from hashes and small grey pictures; the
  comparison of captions with the tagger's answers. Plain functions on plain data, so a changed caption is judged again in memory.
- **`Electron/Services/Datasets/Checking/`:** measuring pictures with SkiaSharp, the run (`IDatasetChecks`, one for the app, built like `ICaptionWriter`: a state that is replaced, `Changed` from any thread), the caches.
- **`Components/Pages/Datasets/CheckStep.razor`** and its parts. `VersionView` goes on owning the pictures, their captions, ratings and saves; the step gets them as the others do.
- **The engine:** a door of its own, `ICaptionJudge`, beside `ICaptionWriter`. A page never talks to ComfyUI.
- **The tagger is shared with the Gallery.** `IPictureTagger` today says only the tags it is sure of, and is loaded and unloaded by the Gallery's run. The check needs
  the score of every word, and both must be able to run at the same time: the model is loaded once and unloaded when the last of them has ended.
- **What is kept:**
  - `.studio-check.json` in the version's folder: the three settings, the last check's findings, "It's fine", and one line for each of the last 20 checks (date, number, counts). It goes with the version and is
    deleted with it. A new version takes the settings and the "It's fine" of its pictures along; it has no result yet. **Never a key in the old app's `config.json`.** An old dataset without version folders takes the file along into `V1`.
    The export and the counts never see it. Written through `AtomicFile`; one that cannot be read is set aside as `.bad`, and the check starts anew.
  - The tagger's answers in Studio's `cache\checks`, by path, size and time. Not used for 90 days: removed, as the previews are.
  - The old app's `.quality-runs` are left alone and not read.
- **A picture is measured in full size** (the JPEG grid needs that) and one at a time per thread, on half of the processor's threads.
- **Only what was seen counts:** a file whose size or time changed while it was looked at is "changed since the check".
- **SFW mode:** the step belongs to a version, which SFW mode hides as a whole. Outside its page a run has no name: "Checking a dataset, 12 of 37". File names, captions and
  words are in the detail of the log's lines, never in the message.
- **The log** has a step per layer with its numbers, and one line for the files that could not be read.

## Tests and checks

- **Core:** every rule in the tables; the number's caps; the trigger word with punctuation, in other cases, inside a longer word; "It's fine" that ends with a change; a
  set of one picture; a set where every caption is the same.
- **Old faults as tests:** ten of 37 captions swapped must change the verdict; "t-shirt" is never touched; a night scene is no finding; a set in one shape is no finding.
- **bunit:** the step in each state (never checked, running, stopped, without tagger, without engine, incomplete), the filters, "It's fine", an edit, the Train step's line, the switch to SFW mode during a run.
- **On screen:** on copies of real sets in a scratch data folder, on the BenQ. PR 3 and 4 need the real engine and the owner's word for it.

## Left to the builder

The look within Studio's style; exact wording; how a crop is searched fast enough (each pair once, small grey pictures; 160 pictures should take under half a minute); how `IPictureTagger` grows; the prompt of the second
opinion and how its answer is read.

## My calls (the owner may overrule any of them)

- A step of its own instead of the side panel, which the design of 2026-12-14 named: the findings need the room for picture and caption side by side.
- A newer model comes by the user's own files, or with the catalog of a new Studio. Fetching a newer catalog from the internet would be a subsystem of its own, which the engine's design put off.
- What the user has edited himself is no longer held against the vision model's old finding.
- The check never blocks a training or an export.
- Pictures that are not rated are checked too; only Trash is left out.
- The history of checks is one line each, not the old app's full reports.
- The order of the four PRs. The training hand-over can be designed after PR 1: it needs only the verdict.

## The formulas

As they were measured. **All pictures were first scaled to 1024 px on the longer side,** the damage was done after that. Real files come in other sizes: sharpness and colour are measured on such a scaled copy,
the JPEG grid on the file as it is, and the run of PR 1 has to show that this holds for the grid.

**Sharpness.** Grey values of the scaled copy; copies of it reduced to 1/2, 1/4 and 1/8 and enlarged again. Per tile of 64 × 64: `f` = sum of squares of (picture − half), `m` of (half − quarter), `l` of (quarter − eighth).
With `R = 64 × 64 × 0.17` (what rounding alone makes): `ratio = sqrt(min(max(f − R, 0) / max(m, R), max(m − R, 0) / max(l, R)))`. Of the tiles take the third with the largest `l`, at least 4; sort their ratios downward; the
picture's value is the one a quarter of the way down. Under 0.33 is soft.

**JPEG grid.** For each pixel and its left neighbour: `d = |g[x] − g[x−1]| − 0.5 × (|g[x−1] − g[x−2]| + |g[x+1] − g[x]|)`, held between −8 and 8, plus 8. The mean of `d` for each of the eight positions `x mod 8`; the largest divided by the
second largest. The same for rows; the value is the square root of both multiplied. Over 1.05 there is a grid. Undamaged: 1.01 at most. Quality 75: up to 1.13; quality 50: up to 1.22. The line between Note and Look is to be set by the run.

**Colour of the light.** For each channel the 6th root of the mean of its values to the 6th power. `A = 100 × ln(R / G)`, `B = 100 × ln(B / G)`. Distance of a picture: from the median `A` and `B` of the set. Spread of the set: the median of
these distances. A cast: distance over `max(25, 5 × spread)`. Fewer than 10 pictures have no usable spread: no finding.

**The same picture.** Equal bytes. Then a hash: 32 × 32 grey, DCT, the lowest 8 × 8 without the first, each above the median or not (63 bits), of the picture and of its mirror image. Mirrored copies had distance 0, different pictures 6 and more: up to 4 counts as the same.
Then the crop: the one picture 96 px on its longer side, grey; the other at 100 %, 95 %, … 50 % of that, slid over it (normalized correlation, by FFT). Over 0.9 it lies in it; different pictures reached 0.88. Mirrored crops were not measured.

**A caption against its picture.**

1. The tagger's score `p` of every general word (category 0, longer than two letters) for every picture; `z = ln(p / (1 − p))` with `p` held between 0.0001 and 0.9999, minus the mean `z` of that word over the set.
2. The caption's words: lower case, letters only, a plural `s` or `ies` taken off. It *names* a tagger's word when it holds all of that word's parts ("long hair": both, anywhere) and at least one picture of the set scores it over 0.25.
3. How well caption `c` fits picture `i`: the sum of `z` of the named words for `i`, divided by the square root of their number.
4. *Can be judged:* at least 3 named words whose `p` differs over the set (standard deviation over 0.1).
5. *Doubtful:* it fits its own picture better than fewer than 80 % of the others. *Surely wrong:* also, its fit is below 0.

**A wrong colour.** In the caption: a colour, up to two words, then hair, eyes, dress, shirt, skirt, jacket or gloves ("long red wavy hair"; "blond" is "blonde", "gray" is "grey"). Wrong when the tagger gives that colour under 0.1 and another colour of
the same thing over 0.6.

## As built

### Part 1 (#139, 2026-12-31)

The step "Check" with the rules that need no AI. Differences from the text above, and what was left open there:

- **The findings are not stored.** `.studio-check.json` holds what was measured, the settings, what the user called fine and the history; the findings are worked out
  from that and from the captions whenever they are shown. So an edit counts at once, also after a restart.
- A finding that is settled keeps its place in its row, dimmed, with "In order now", "Ignored" or "Rated Trash" in its own line; new rows are added at the end. What was rated Trash is said
  in the line under the verdict, because a line more in the list below it would push the rows down. The list is made anew by a filter, a
  setting or another check, but not while somebody types in one of its boxes.
- "What was checked" is only the list of what was **not** checked. Without part 2 the best verdict is "Ready, as far as it was checked".
- Beside "Use it" for a proposed trigger word stands "There is none". A trigger word may be followed by a comma, a colon or a full stop: real sets have all of them.
- "Write a better caption" is there when the engine is installed and has its caption model. It saves nothing; "Use it" does.
- The colour of the set is that of the pictures that are not Trash. Rating one Trash can therefore bring up a finding that was just under the limit.
- A check file that is in use is not an empty one: the page keeps what it knows, and a later save changes only what the user has changed. What could not be saved is tried again by itself, with the next
  look at the folder and before the next check, and the page says so until then.
- "Trash", taken back in this step, gives the picture the rating it had before.
- Two pictures count as the same only when a closer look agrees with the hash. The hash alone took figures on white for one, however they stood.
- Pixel art that was enlarged without smoothing has blocks of its own accord. When (nearly) all changes are at the blocks' edges, it is no JPEG: the worst real JPEG had 60 % of them there at
  quality 10.
- The side panel is not shown in this step. The Train step says the verdict and never stops anybody.

Measured with the shipped code on 13 real sets (441 pictures; every third one also damaged on purpose, 150 of each kind; `CheckRealSetsTests`):

| | Found | Good pictures named |
|---|---|---|
| Blurred by 2 px | 150 of 150 | 1 of 441 |
| Enlarged from 512 px | 138 of 150 | (the same rule) |
| JPEG quality 50, saved as PNG | 149 of 150 (131 Look) | 0 of 441 |
| JPEG quality 75, saved as PNG | 140 of 150 (34 Look, 106 Note) | (the same rule) |
| Strong orange / blue cast | 93 / 76 of 150; nearly all in sets with one light, few in sets with many | 4 of 441 |
| Cut-off caption, mixed styles (Notes) | not measured | 5 and 3 of 441 |
| The same picture twice | 1 of 7,830 pairs, and it was one | none |

**Known limits.** Stick figures with hair-thin limbs on a solid body still count as the same picture. A cast in a set with many lights is mostly missed. Transparent parts count as white. Many
hundreds of pictures take minutes to compare, and after a restart of Studio all are looked at again.

A set of 28 pictures takes under 4 seconds, 160 pictures are compared with each other in 4 (a debug build: 74).

### Part 2 (#141, 2026-12-31)

Built as planned in `docs/superpowers/plans/2026-12-31-dataset-check-captions.md`, whose decisions stand where they differ from the text above.

**Measured with the shipped code** (`CheckRealCaptionsTests`; 20 sets, 797 pictures, 786 captions, 0.37 s per picture on the processor):

| | Result |
|---|---|
| Good captions named wrongly | 8 as Look (1.0 %), 16 as Note (2.0 %) of 786 |
| Cannot be judged | 81 of 786, most of them in two sets |
| The caption of the neighbour in the set | 60 % found, 40 % as Look |
| The caption of a picture further away | 76 % found, 56 % as Look |
| The caption of another dataset, 1,560 tried | 59 % found, 49 % as Look |
| A changed colour | 69 % found; 1 good caption named |
| Writing drawn into a picture | 28 % found; 3 pictures named as they are |
| Judging a set of 60 | 3 ms |
| Judging a large set (made scores) | 1,000 pictures: 0.3 s once, then 50 ms for each edited caption; 4,000: 0.9 s and 0.1 s |

**"Doubtful" needs a clear difference** (review round 3). The tagger is never equally sure of two pictures of one scene, so in a set of two scenes half of the right captions were behind the others of their own and got a Note. Another picture counts against a caption
that speaks for its own only when it fits better by 0.5 for the root of the number of its words. On the real sets that took away 12 of 28 wrong Notes and lost 5 in 100 of the captions of other pictures, all of them Notes; what is surely
wrong is found as before. Tried from 0.25 (21 Notes, 63 %) to 2 (none, 42 %).

A caption is not judged when it is in another language: two or more of the small words of German, French, Spanish, Italian, Portuguese or Dutch, and more than English ones. What it denies ("no hat") it does not say. "It says" names nothing the
tagger sees, also not by another word for it ("2girls" beside a girl), and without the tagger's numbers.

**Known limits**

- "White hair ribbon" is read as white hair, because the words stand together.
- Writing is found only when it looks like a watermark, a signature or a logo. Most plain text is missed, so the page never says that there is none.
- In a set of one person in one place, two captions swapped with each other are mostly Notes: the words that differ are few. The second opinion (part 4) is for these.
- Other languages than English, and sets of only trigger words, cannot be judged. The page says how many captions were left out.
- With fewer than 10 captions the tagger is not offered. Writing and wrong colours are looked for all the same when it is there already.

**Different from the design**

- **A caption whose words are in no picture of the set** could not be judged at first: there is nothing to compare it by. That is just what happens to files in the wrong folder. Such a caption is *surely wrong* when it has
  at least 4 things the tagger knows and their average score in its picture is under 0.005. What counts is what the caption says, not how many of the tagger's words are in it: "a girl" is one thing and not the six
  from "1girl" to "6+girls", and "blue hair" is not said by "blue eyes and white hair", because its words do not stand together there (review round 2; with words instead of things it found one point more). A caption
  in another language is judged by it only when four of its words happen to be English ones too. The limit was set by the bar: 0.01 found 67 % and named 9 good captions as Look, one more than allowed. It was set and measured on the same 20 sets; the two
  halves of them differ by 2 points.
- The quick result stands on the page while the tagger works, and the same check gets its captions' findings at the end: one line in the history, no second check.
- The scores stay in `cache\checks`, so only new and changed pictures are looked at again.
- The Gallery's run and this one share one loaded model.
- A finding that is gone because its caption or picture cannot be compared any more says "Not known any more", never "In order now".
- What the tagger finds of a picture that has a row already is a row of its own at the end, until the list is made anew.

### The rating and what repeats (#199, #200, 2027-01-02)

The line with the verdict has become the rating: a word for the whole set, and one for each of five parts. Why it is the weakest part and no average, and what people who train say about it, is in
`2027-01-02-dataset-rating-research.md`; the screens are in `assets/2027-01-02-dataset-rating/mockup.html`.

Differences from the mock-up:

- "Fix all" and the close-ups Studio cuts itself are not built yet (#209), nor the look at the picture that does not belong (#215). So "Belongs together" says "Not checked", and no set is "Strong".
- "What to bring" is a sentence in the rating's box, not a list of its own.
- Several captions that are nothing but the trigger word are a note, also when others have more: some train a character like that on purpose.
- A dataset with more videos than pictures has no word.

Trigger words (#201) came with a pull request of their own: the window "Do I need one?" in five places, and a caption without the word is a note now, because the training adds it. The export says how many there are.

Measured, with the numbers only:

| The rules against labels made by eye | Right | Wrong | Not known |
|---|---|---|---|
| Distance, 100 pictures the rules were made on | 81 | 4 | 2 |
| Distance, 50 others | 42 | 4 | 3 |
| View, 100 / 50 others | 64 / 32 | 1 / 0 | 22 / 11 |
| Background, 100 / 50 others | 60 / 37 | 1 / 0 | 20 / 9 |

What is missing to 100 and 50 could not be judged by eye either, or shows nobody. The wrong ones of the distance are one step beside the right one. All pictures are the owner's own sets, most of them rendered: photos of real people may do worse.

20 real sets, taken as characters: 4 Good, 11 Fair, 4 Weak, and one without a word, because most of its pictures show nobody (as a style it is Good). Each of the 19 was damaged on purpose in six ways (a third blurred, a third without a caption, half with the caption of the next, a third the same picture, every picture like the first, only the first five):
the word never rose, and fell for every set that was not Weak already, but for two whose pictures all look like the first (`CheckRealRatingsTests`). **Whether the word is the one a person would give was not measured:** that needs sets which somebody who knows them has sorted into good and mediocre.
