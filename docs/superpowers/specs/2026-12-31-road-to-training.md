# From pictures to a trained LoRA: what is weak and what is missing

Written 2026-12-31, after parts 1 and 2 of the dataset check (#139, #141). The goal, in the owner's words: throw pictures in, get captions out, hand
it over to AI-Toolkit or to Civitai. This is a list to choose from, not a design: nothing in it is approved.

Checked by reading Studio's code, the code of AI-Toolkit (`e811eda`, 2026-12-01) and Civitai's developer pages. Nothing was sent to Civitai, and no
training was started.

## Where it stands on the evening of the same day

| Of the list below | State |
|---|---|
| Faults 1 and 2 of the export | Built (#142) |
| Fault 4, the folder AI-Toolkit really uses, and fault 5, the trigger word | Built for "Train with AI-Toolkit…" (#147). The plain export still guesses the folder and does not hand the word over |
| Train from Studio, its state and "Stop…", the engine stopped first | Built (#147), **never tried on a real AI-Toolkit** |
| Bring the LoRA home | Built (#149), on made-up files only |
| Another vision model | Built (#144), tried on a made-up engine only |
| Second opinion | Only its trial is prepared |
| Everything else | Open |

## What is weak in the approach itself

1. **Nothing of it has met the real thing.** The training was started on a made-up AI-Toolkit, the other vision model on a made-up engine. What was read in their code is right as far as reading goes. One real, short training
   and one real change of the model tell more than another review, and both need the owner's word.
2. **The check is measured on faults that were made,** by swapping captions and changing colours in 20 real sets. Whether a set with a better number gives a better LoRA was never measured. The number is a list of
   things to look at, and must not be sold as more.
3. **It is good at tags and poor at sentences.** The tagger knows about 10,000 words. "She holds the cup in her left hand" says nothing to it. For such captions the second opinion is the only real check, and it is the part that
   does not exist yet.
4. **The user says the same thing three times:** the model in the check, the template in the training, the model again in the captions' style. The check keeps its own answer "for which model", and a template with another one is not
   noticed. The training dialog knows both and could say so.
5. **Four steps by hand between the pictures and the training.** Each works on its own; nobody leads through them. The owner asked for "throw in, get out". **Pictures dropped on the Datasets page lead as far as the check (issue 157).**
6. **After the start Studio forgets the card.** It stops its engine before a training, but a run of captions that is started later would start it again. Only the dialog about a full card may catch that. **Done for captions (issue 151): it is said before they are written.**
7. **Each start copies the pictures** into AI-Toolkit's folder, and nobody takes the copies away. That is right for repeating a run, and it adds up: ten starts of a set of 200 MB are 2 GB.
8. **The work is a stack of six open pull requests.** Each builds on the one before, so a fault in the first has to be carried through all of them.

## The features that are missing, by what they give

| | Feature | Why it is worth it | What is there already |
|---|---|---|---|
| 1 | **Bring the LoRA home** | Without it the way ends in AI-Toolkit's folder. Pick a checkpoint, and it is in the LoRA Viewer with its trigger word, a picture and the dataset it came from | AI-Toolkit lists its files and test pictures; Studio's library can take a file |
| 2 | **Test pictures while it trains** (built: issue 153) | They are how one sees that a training is good, or that it went too far. As a grid: steps across, prompts down | AI-Toolkit lists them; the viewer and the comparer are there |
| 3 | **A sign outside the page** (the footer: issue 151; a Windows notice is open) | A run takes hours. One line in the footer, and a notice when it is done or failed | The footer has cells for downloads and the engine |
| 4 | **Steps that fit the set** (built: issue 155) | A copied "3,000 steps" is right for the template's 40 pictures and wrong for 12. The dialog can say "75 steps for each picture, the template had 75" | Both numbers are known when the template's folder is still there |
| 5 | **Crop and scale** | The check finds small and very long pictures, and there is nothing to act on it | The measured sizes |
| 6 | **Which settings gave which LoRA** (built: issue 159) | Two runs of one version side by side: steps, model, test pictures. That is how one learns what works | The version's list of trainings, and each job's settings |
| 7 | **One drop for everything** (built: issue 157) | The sentence this began with | All its steps |
| 8 | **Civitai** | For whoever has no strong card | Nothing. Its open questions need the owner's account |

| 9 | **LoRAs copied into a folder by hand** | They never show: Studio does not look into the LoRA folders, it only knows what was imported or downloaded. It is about every LoRA, not only trained ones | The hash of a file and Civitai's answer to it |

**What I would build next: 1, then 3 and 2.** With 1 the way is complete for the first time. (1 is built since, 9 was found on the way.)

---

*What follows is the list of the morning, unchanged.*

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
