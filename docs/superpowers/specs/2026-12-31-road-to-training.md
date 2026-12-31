# From pictures to a trained LoRA: what is weak and what is missing

Written 2026-12-31, after parts 1 and 2 of the dataset check (#139, #141). The goal, in the owner's words: throw pictures in, get captions out, hand
it over to AI-Toolkit or to Civitai. This is a list to choose from, not a design: nothing in it is approved or started.

Checked by reading Studio's code, the code of AI-Toolkit (`e811eda`, 2026-12-01) and Civitai's developer pages. Nothing was sent to Civitai, and no
training was started.

## Faults in the hand-over as it is today

| # | What happens | Why | What would help |
|---|---|---|---|
| 1 | **One caption in an old encoding can stop a training.** | AI-Toolkit reads captions strictly as UTF-8. Studio reads older Windows texts and UTF-16 too, and exports the file as it is. Tried in Python: reading such a file fails. 2 of 786 captions in 20 real sets are like that. | The export writes every caption as UTF-8. The dataset itself stays as it is. |
| 2 | **BMP and GIF pictures are left out without a word.** | AI-Toolkit takes `.jpg`, `.jpeg`, `.png` and `.webp`; Civitai's pages name the same types. Studio takes, captions and exports BMP and GIF too, and counts them. | The export makes a PNG of a BMP. A GIF is named in the dialog. |
| 3 | **Transparent parts may train in a colour nobody has seen.** | AI-Toolkit drops the transparency, and what comes out is the colour hidden under it, often black. Studio's check and tagger put white there. | The check names such pictures; the export can put a colour under them. |
| 4 | **The export may go into a folder AI-Toolkit does not read.** | Its datasets folder can be moved in its settings; Studio guesses it from the installation. | Ask the running AI-Toolkit; the guess stays for when it is off. |
| 5 | **The trigger word is not handed over.** | The check knows it, the export dialog does not say it, and it has to be typed into the job again. | It goes along with the job (below). |
| 6 | **The export does not mention the check.** | The Train step shows the verdict, the dialog itself does not. | One line in the dialog: "2 to fix, 3 to look at". It never blocks. |

1, 2, 5 and 6 are small and fit into one issue. They are worth doing first: every way to a training goes through this export.

## Missing on the way to AI-Toolkit

The old app's issues 697 to 701 describe this well, and what they say of AI-Toolkit's API still holds for the routes looked at here.

1. **Train from Studio.** Choose one of the jobs in AI-Toolkit as the template; Studio changes name, folder, trigger word, steps and sample prompts, then
   creates and starts it. So Studio never needs to know the settings of each model. AI-Toolkit adds the trigger word only where a caption lacks it, so it
   is not written twice.
2. **Watch it:** step, time left, sample pictures, Stop. In the Train step, and one line in the footer.
3. **Bring the LoRA home:** choose a checkpoint by its samples, copy it into the LoRA folder, and it is in the LoRA Viewer with its trigger word and its dataset.
4. **One card for two:** Studio's engine and a training both want the graphics card. Studio's engine has to be stopped before a training starts, and captions
   have to wait while one runs.

AI-Toolkit's settings hold the user's Hugging Face token, and the call that gives the datasets folder sends it along. Studio must take the one
value it needs and neither keep nor log the answer.

## Missing on the way to Civitai

1. **The upload.** Civitai does not take a ZIP file directly: it wants an address at one of a few stores, such as Hugging Face or its own. The other way fits
   better: each picture is sent by itself with its caption (at most 1,000 pictures, 8,192 characters per caption). So the ZIP that Studio makes today
   is for the website only.
2. **The price first.** Civitai can say what a run costs without starting it. Its page gives 500 Buzz for SDXL with the default settings, and sample pictures on top.
   Nothing may be started without the user's yes to the amount.
3. **Private pictures leave the PC,** and every one is looked at by Civitai's moderation. A set that is refused stops the whole run. Studio has to say so before
   the first upload, every time.
4. **Results do not stay:** Civitai keeps a run for 30 days and the addresses end earlier. Studio has to fetch the LoRA by itself, through its download queue.
5. **Not known yet:** whether NSFW sets may be trained and which Buzz pays for them, what rights the key needs, the limits of a picture's size. To be
   cleared before a design, with the owner's own account and OK.

## Missing before the training

1. **One drop for everything.** Today: make a dataset, add pictures, start the captions, check. A drop on the Datasets page could do all of it and stop once,
   at the check.
2. **Crop and scale.** The check says "very long" and "small for this model", and Studio has nothing to act on it: the pictures have to be cropped elsewhere.
3. **Another vision model** and **the second opinion** (parts 3 and 4 of the approved design). Part 2 shows where they are needed: swapped captions in a
   set of one person are mostly only doubted.
4. **The training runs of a version** are only counted. Which settings gave which LoRA is nowhere to be seen.

## Suggested order

1. The faults of the export (1, 2, 5, 6 of the first table).
2. Train from Studio with AI-Toolkit, with the state of the run.
3. Bring the LoRA home. Then the way is complete once, on the user's own PC and for free.
4. Parts 3 and 4 of the check, and crop and scale.
5. Civitai, when its open questions are cleared.
6. One drop for everything, last: it joins what is there by then.

## Sources

[Civitai: training](https://developer.civitai.com/orchestration/recipes/training) ·
[SDXL and SD 1](https://developer.civitai.com/orchestration/recipes/training-sdxl-sd1) ·
[results](https://developer.civitai.com/orchestration/guide/results-and-webhooks.md) ·
[price and Buzz](https://developer.civitai.com/orchestration/guide/submitting-work.md) ·
old app: [697](https://github.com/Little-God1983/DiffusionNexus/issues/697), [698](https://github.com/Little-God1983/DiffusionNexus/issues/698),
[699](https://github.com/Little-God1983/DiffusionNexus/issues/699), [700](https://github.com/Little-God1983/DiffusionNexus/issues/700)
