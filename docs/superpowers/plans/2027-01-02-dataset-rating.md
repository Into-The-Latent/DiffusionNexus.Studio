# Dataset rating: variety and the honest word (#199, #200)

**Goal:** the Check step says what repeats in the pictures, and rates the dataset in a word that its weakest part decides.

**Spec:** the issues #199 and #200, `docs/superpowers/specs/2027-01-02-dataset-rating-research.md`, and the mock-up the owner approved on 2027-01-02 (`docs/superpowers/specs/assets/2027-01-02-dataset-rating/mockup.html`).
Executed inline, test first, by the session that wrote it.

One PR for both issues: the approved page shows the rating and the variety in one box, and a page for the variety alone would be thrown away by the next PR.

## Decisions

**Not in this PR:** the trigger word window (#201), "Belongs together" with its ticks (#215), "Fix all". The part "Belongs together" is there and says "Not checked".

### What the tagger says about a picture (`PictureTraits`, Core, pure)

Rules found on 100 harmless pictures out of 14 real sets, labelled by eye (numbers only; the pictures stay on the owner's PC):

| | Right | Wrong | Not known |
|---|---|---|---|
| How close | 81 | 4 | 2 |
| From where | 64 | 1 | 22 |
| Background | 60 | 1 | 20 |

- A person is there: a word for somebody at 0.35 or more, and "no_humans" under 0.35. Distance, view, outfit, pose and expression are asked of pictures with a person only.
- **How close:** the strongest of: whole figure = `full_body` + half of the strongest footwear; to the knees = 1.5 × `cowboy_shot` + 0.3 × the strongest of trousers and skirts; upper body = `upper_body`; face = `portrait` or `close-up`. Under 0.1: not known.
- **From where:** behind (`from_behind`, `facing_away`, 0.35); side (`from_side` + `profile`, 0.35, and more than `looking_at_viewer`); front (`looking_at_viewer`, `straight-on`, `facing_viewer`, 0.3). Else not known: 18 of 23 of those were from the front.
- **Background:** the strongest of a plain one, inside, outside, from 0.3 on.
- **Outfit:** clothes by name, those with a colour ("red_jacket") or that are telling by themselves ("armor"), from 0.35 on. The one most pictures have is the first value, of the rest again the most frequent one, and so on.
- **Pose, expression, light, what it shows:** the strongest word of each group, from 0.3 on.

### What repeats (`VarietyRules`, Core, pure)

- Axes: a character has distance, view, background, outfit, pose, expression, light. A style: what it shows, background, distance, light. A concept: what it shows, background, distance, light. What a concept shows may be the concept itself, so that one is told and never judged.
- An axis gives its values with their pictures, the most frequent first, and the pictures nobody can tell. **What is not known is a part of the bar of its own, never left out.** So is what the tagger has not seen.
- **No level** with fewer than 10 pictures, when fewer than 6 are known, or fewer than half of all pictures, also of those without anybody in them (review rounds 2 and 3).
- Share of the most frequent value: 0.9 and more Weak, 0.7 Fair, 0.5 Good, less Strong. Measured against the known ones; when it would be a better level against all pictures, one level better and no more.
- **Never under Fair:** view (the tagger does not tell "from the front" from "half from the side"), background (it says inside or outside, not which room), pose, expression, light.
- Gaps, for a character: no picture from the side or from behind; no face, no upper body (to the knees counts), no whole figure. Said only when at most a tenth is not known. One gap: Good at most. Two: Fair at most. With up to a quarter not known two gaps are not named, and hold it at Good at most (review round 2).
- The variety is the weakest axis. With no axis that has a level it was not checked. One axis alone, or a character whose distance is not known, is no praise; fewer than half of them known: Good at most. A concept with one known axis has Good at most: what it shows is not judged, and a thing has neither distance nor clothes to tell.
- "Does the … belong to it?": asked for an outfit in 0.7 and more of the pictures that show clothes. A garment of several colours is several outfits. `CheckSettings.Clothing` (null: not answered), kept as `settings.belongs` with the outfit it was said of: other clothes are asked about again. Yes: the axis is Strong. Not answered: it counts as Fair at the worst, because nobody knows whether it is a fault.

### The findings

`CheckKind.Repeats` (about the set, Look, group Variety): one for each axis that is as weak as the variety itself and at most Fair, when a value is in 0.6 and more of them; not for an outfit that is still asked about. Its basis is the axis and the value: "It's fine" holds as long as the same thing repeats.
It changes the list of work, **not the rating**.

### The rating (`CheckRating`, Core, pure)

Levels `Weak, Fair, Good, Strong`; null is "Not checked".

- **Amount:** different pictures that can be read (doubles count once): 20 Strong, 12 Good, 6 Fair, fewer Weak.
- **Variety:** as above.
- **Belongs together:** null.
- **Captions, picture quality:** the share of judged pictures with an open Fix or Look of that kind: none Strong, up to 5 % Good, under 15 % Fair, else Weak. An unread file or a missing caption: Fair at most. A Look about the whole set (no captions at all, one for all): Weak, as when most are missing. Of a picture that is there several times one may stay, and it is one without another fault if there is one. A part of another picture is a note and no fault. Captions are Strong only when there are any and all were compared, else Good at most.
- **The rating is the weakest part, and never more than Good** as long as a part was not checked.
- **Stricter than the issue:** while the variety was not checked there is no word, only "Not rated yet", unless a part that was checked is Fair or Weak already. "Good" for a set nobody has looked at for repetition is the very fault the owner named.
- **Praise is for all** (review round 1): while more than a tenth was not measured, not seen or has a caption that cannot be read, or the check was stopped, the part it concerns is never better than Fair: it is "Not checked", and so the set has no word. A fault counts at once. Too few pictures are only said when the ones nobody has looked at could not make it enough.
- No "Fair to Good": the approved mock-up has one word.

### Where it shows

- The number goes: `CheckSummary.Number` is removed, new lines of the history have `rating` in place of `number`, old lines keep theirs.
- The verdict of today stays as the heading of the list.
- The Train step shows the word, what holds it back and what helps.
- **The tagger is asked also for pictures without captions**, from 10 pictures on: the variety needs it. So the question about its download depends on the pictures, not on the captions, and names both reasons.
- Every box has one height: nothing moves when another part is chosen, when the tagger is done, or when a row is settled. What is chosen shows its pictures in the strip under the bars.

## Tasks

Each: the test first, seen red, then the code, then the group of tests, then a commit.

1. **Core: `PictureTraits`**, `tests/…Core.Tests/Datasets/Checking/PictureTraitsTests.cs`. Made-up scores: each rule above with the value next to its limit, nobody in the picture, an unknown word list.
2. **Core: `VarietyRules`**, `VarietyRulesTests.cs`. One pose, one background and one distance are each named; varied sets are not; gaps, unknown ones, each floor, the outfit's question, styles and concepts.
3. **Core: `Repeats`, `ClothingBelongs`, `CheckFile`.** `CheckJudgement` carries the variety. An old file reads as before; an unknown value is no answer.
4. **Core: `CheckRating`**, `CheckRatingTests.cs`. Thirty portraits that look alike are Weak. Each fault on its own lowers it; "It's fine" on a repeat does not raise it. `Number` goes.
5. **Electron: `CheckView`, `CheckWords`, `DatasetChecks`.** The rating and its two sentences; the tagger without captions; the history.
6. **Electron: the page.** `CheckHead` (settings, rating box), `CheckParts` (five parts, bars, strip), "How is this worked out?", the filter "Variety", `TrainStep`, app.css. bunit tests for each click, keys and titles on everything.
7. **Real sets** (`CheckRealSetsTests`, opt-in): a set damaged on purpose (one view only, doubles, swapped captions, blur) is never rated higher than before, and lower where the fault is large. A second sample labelled by eye that the rules were not made on.
8. **Look at it** in a browser without a window, 1,000 and 1,280 px, SFW and NSFW, on a scratch data folder. CLAUDE.md and the design of the check ("As built") brought up to date. Full run, PR, three reviews.
