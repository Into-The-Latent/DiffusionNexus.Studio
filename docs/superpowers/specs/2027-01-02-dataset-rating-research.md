# A better dataset: what the rating has to learn, and what can be automated

Research of 2027-01-02, for the milestone "Better datasets: an honest rating, and automatic improvement". The owner's words: "The rating never really showed. Some ratings were really high, even though the LoRA data
set was mediocre. So we need a better balance there", and "How can we rate a data set, and maybe even implement mechanics for actively improving it, automate it even."

**How far to trust it.** Papers, documentation and the code of trainers were read, mostly through a tool that summarizes pages: a number has to be looked up again before it goes into the code. Reddit could not be read at
all, most Civitai articles only as search excerpts. What is marked *start value* is a proposal nobody has measured.

## Why the old rating was too kind

Worked out from the old app's own constants (`CompositeScoreCalculator`, `CheckScoreAdapter`). It is a mean of means: six caption checks make one of four categories.

| What is wrong with the set | What it cost, of 100 points |
|---|---|
| The trigger word is missing in **every** caption | 1.5 |
| The same outfit **and** the same pose in every picture | 0.5 |
| **Every** caption is nearly empty | 1.2 |
| All three together | 3.1 |

- 40 % of the rating only asked for balanced picture shapes and whether captions exist. Most sets have that.
- 85 points and more were "Excellent". So a set with all three faults could still be that.

**Studio's number of today has the other half of the fault.** It cannot hide a single fault (one to fix: 49 at most, one to look at: 89). But it is the share of pictures in which nothing was found, so **a set of thirty nearly
identical, sharp portraits gets 100.** What all pictures share is only a Note, and Notes count for nothing.

## What the research says

**Nobody has shown that a rating of the pictures predicts the LoRA.** No paper and no tool was found that did. So a rating can only be honest if it says what it measured, and it can become a good one if Studio compares it with the trainings that came of it.

| | Found |
|---|---|
| Well supported | What repeats in the pictures becomes part of what is learned: outfit, background, pose, light, borders, remains of a signature ([SID](https://arxiv.org/html/2403.15330v1), and several first-hand reports, for example [25 varied pictures beat 70 portraits](https://dev.to/qcrao/5-lora-training-pitfalls-when-youre-trying-to-lock-down-a-comic-character-43bl)) |
| | The same picture with the same caption several times is copied by the model ([Somepalli et al.](https://ar5iv.labs.arxiv.org/html/2305.20086); large sets, so only the direction counts) |
| | Each further picture helps less than the one before. 15 to 40 varied ones are what most advise; the sources contradict each other on every exact number |
| | Wrong captions hurt more than short ones |
| | Loss does not choose the best step, and the last one is often not it |
| Plausible | The number of *different* pictures says more than the number of pictures. Pictures of somebody else in a character set do harm |
| Myth | "More is always better." "There is one right number." "Pretty pictures make a good set." "Nothing found means excellent." |

- **No aesthetic score.** The one most used prefers realistic landscapes and portraits ([audit](https://arxiv.org/abs/2601.09896)): it would punish a style for being one. Nobody was found who chose a better set with one.
- **No mean.** Where many things have to be right, the worst one decides; medicine rates its studies that way ([Cochrane](https://www.cochrane.org/handbook/current/chapter-08)).
- **How much of which framing** nobody agrees on. All agree that close-ups alone fail at a distance. So Studio names gaps ("no picture from behind") and no quota.

## Trigger words

Asked by the owner: are made-up trigger words of no use with newer models, and is the plain name better?

- **Nobody was found who has compared the two on a newer model.** What guides say is advice, and most of it is *for* an invented word, also for newer models ([FLUX.2 klein's own example](https://docs.bfl.ai/flux_2/flux2_klein_training_example)).
- The one real test is from 2022, on the old kind of model ([DreamBooth](https://ar5iv.labs.arxiv.org/html/2208.12242)): everyday words are bad names, **long random strings too**, and the word for what it is ("woman", "dog") matters most of all.
- A name has one known risk: the model may know somebody of that name. One Z-Image author uses the [full name together with an invented word](https://huggingface.co/qujincheng/Z-Image-Lora).
- **Real people:** two experienced trainers use the trigger alone as the caption, and it works for them. So that is no fault by itself.
- **Styles** can do without one: the LoRA then always works as soon as it is loaded.
- **AI-Toolkit puts the trigger word in front of every caption that lacks it** (`inject_trigger_into_prompt`, read in its code). So "the trigger word is missing" in Studio's check, a *Fix* that holds the number at 49, is a false alarm for a
  training with AI-Toolkit that has one.

So Studio says what is known, allows a name, an invented word or none, and lets the user try both: "Compare" already shows two trainings side by side.

## What can be improved automatically

| | Worth it? |
|---|---|
| Choose the best 30 out of hundreds: sharp ones, no doubles, as different as possible | Yes. That less repetition is better is well supported; that a chosen set beats a random one of the same size is not proven for LoRAs |
| Put captions right: each statement checked against the picture, only the wrong ones written anew | Yes. Checking single statements works much better than asking "does this fit?" ([CapMAS](https://arxiv.org/html/2412.15484v4)) |
| Several crops of one large picture: face, upper body, all of it | Yes, real pixels. They share light and clothes and count as one scene |
| Balance by the settings of the training (how often a picture is shown, masks) instead of deleting | Yes. AI-Toolkit has all of it: `num_repeats`, `loss_multiplier`, `mask_path`, `caption_dropout_rate` ([source](https://raw.githubusercontent.com/ostris/ai-toolkit/main/toolkit/config_modules.py)) |
| Mend compression damage, borders, hidden colours under transparency | Yes, with before and after |
| Enlarge pictures | Last resort: AI-Toolkit never needs it, and what a model paints in gets learned |
| Repair faces | No: it changes who it is ([GFPGAN says so itself](https://github.com/TencentARC/GFPGAN)) |
| Generate missing views | Possible, with care: training on generated pictures alone hurts ([ReGain](https://arxiv.org/abs/2609.38680), [self-consuming models](https://arxiv.org/abs/2311.12202)), mixed in and filtered it has helped with faces ([study](https://arxiv.org/html/2505.03557v2)). Always marked, at most a quarter (*start value*) |

**Automatic means: Studio does the work, the user says yes to the result.** Every improvement makes a new version and says what it changed. Measuring, grouping and proposing may run by themselves. Changed pictures, generated pictures, deleted files and texts the
user has typed never do.

## Testing the LoRA

- A fixed set of prompts and seeds over the saved steps and a few strengths, **and always the same pictures without the LoRA**: else nobody knows what the base model would have drawn anyway ([an audit of 92 LoRAs](https://civitai.com/articles/35430/i-audited-92-of-my-own-loras-six-things-were-wrong-none-of-them-were-the-loras), excerpt).
- What can be measured: likeness, whether the prompt was followed (the engine's vision model, one question per thing), and whether a picture is a copy of a training picture. Very high likeness together with little variety means copied, not good.
- Two runs with the same settings differ by chance. So Studio proposes two or three steps and the user chooses.
- What was found nowhere: a fault of the result led back to named pictures and captions, and a rating that is corrected by the trainings it was followed by. Both are in the milestone.

## Models Studio could bring along

Civitai's licences do not help here: what Studio itself fetches or ships is Studio's. There is a free one for everything that is needed.

| For | Model | Licence |
|---|---|---|
| How alike pictures are | DINOv2 small, ONNX, 24 to 89 MB | Apache 2.0 |
| Faces: finding, and telling apart | YuNet, SFace (OpenCV) | MIT, Apache 2.0 |
| Anime characters | CCIP, 150 MB | OpenRAIL by one page, MIT by another: to be read, and the owner's decision |
| Copies of training pictures | SSCD | MIT |
| Compression damage | FBCNN | Apache 2.0 |
| Masks | BiRefNet | MIT (some of its training sets are for research only) |
| Changing a view | Qwen-Image-Edit-2511, FLUX.2 klein 4B | Apache 2.0 |

Not to be shipped: InsightFace's models (buffalo_l), RMBG 2.0, SUPIR, CLIP-IQA, FLUX.1 Kontext dev. Each licence is read again when its issue is built.
