# Caption choices (design and plan)

The owner on 2026-12-31, after his first real drop: nobody asked him for the style of the captions, and the caption box is far too small. He wants to say what the set is
(character, style, concept), whole sentences or SDXL's tags, a most number of words (200 for modern models, freely changeable), and for a character a list of ticks for what the
captions name. "And the prompt gets made."

## Decided

- **`CaptionAsk` (Core, pure) makes the instruction** from three choices: `CaptionSubject` (Everything, Character, Style, Concept), `CaptionForm` (Sentences, Tags) and, for a character,
  `CharacterTraits` (ticked: the captions name it; not ticked: they are told not to).
  - What a character always has (hair, eyes, face, skin, body) is not ticked at first: it then belongs to the trigger word. Clothing, accessories, expression, pose, background, lighting and
    camera are ticked.
  - A style's captions never say anything of the style. A concept's name it in a word or two and describe what is around it.
- **The settings file stays as it is:** it keeps the finished text, and `CaptionAsk.Of(text)` reads the choices back out of it (made again and compared, so a changed text is an own instruction).
- **Words:** sentences begin at 200, tags at 50. Changing the form changes the number only while it is still the other form's own. An empty box is no limit.
- **The preset** is no longer "Uncensored captioning" without a limit, but Everything, whole sentences, 200 words. A setting that was saved stays.
- **The drop dialog** has the choices. The dataset's category answers "What is it?" as long as the user has not answered it there himself. A style of the old seven or an own instruction from last
  time is offered as "As last time" and stays chosen until the user picks a choice or a category. What was chosen is kept, also for "Recaption" (it was "Write again" until #164).
- **"Write captions…"** has the same choices above the instruction, which can still be changed. The seven styles stay.
- **The caption box grows with its text** (CSS `field-sizing`), everywhere.
- **The 75 tokens** are no limit of SDXL: a chunk of its text encoders, in tokens, not words. AI-Toolkit cuts there (`do_long_prompts` is off), ComfyUI goes on, kohya does when told to.
  The check's note says which program it is.

## Ruled out

More entries in the list of styles ("Character, tags" …): long, and nobody knows which one fits. Handing the choice on to the check's own settings: not asked for.

## Tasks

1. `CaptionAsk`, `CaptionStyles.NameOf`, the preset, reading the settings (Core.Tests).
2. `CaptionAskFields` in both dialogs, the category, keeping the choice (Electron.Tests).
3. The box, the check's sentence, CLAUDE.md, a look on screen.
