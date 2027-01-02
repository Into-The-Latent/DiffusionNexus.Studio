# What belongs to the character, and the picture that differs (#215)

> Executed inline with superpowers:executing-plans, test first.

**Goal:** The check knows what has to be the same in all pictures, and names the one that differs: "Eyes: green here, blue in 25 of 26".

**Spec:** issue #215; the approved mock-up `docs/superpowers/specs/assets/2027-01-02-dataset-rating/mockup.html`, pages 4 to 7. Builds on the rating (#199, #200) and the trigger words (#201), which are merged first.

## Decided

- **Only the tagger's words.** No second run and no new model. Whether the face is the same person's is #203.
- **The traits of a character:** hair, eyes, skin, body (woman or man), clothing, accessories (glasses, something on the head). **Of a style:** photo or drawn, colour or black and white. **Of a concept:** one thing that has to be in every picture, a word of the tagger the user picks from those nearly all pictures share.
- **Nothing is judged that nobody has said.** A character without an answer shows what there is, with a box beside each trait. A style is always judged, because a style is one look. A concept's thing is proposed when the trigger word holds it.
- **One answer, three places.** What is not ticked in the drop window ("What the captions name") is what the character always has. That goes into `.studio-check.json` of the version, the check shows it with boxes, and "Write captions…" opens with it in this version. `CaptionAsk` stays what makes the instruction.
- **The clothes have one answer, not two:** the `ClothingAnswer` of the variety. From the drop window it comes without a word for the outfit, because nobody has looked yet; then it holds for whatever most of them wear.
- **What cannot be seen says nothing.** Eyes, accessories: only the face and the upper body. Everything: only where somebody is. The words have to be clear: a colour from 0.5 on, "dark" or "coloured" skin from 0.5 on, "light" when both are under 0.2.
- **When a picture differs** (measured on 20 real sets, 797 pictures): at least 10 pictures are known, its value is another one than that of most, the two are not among the colours that are mixed up (`PictureWords.MixedUp`; for the skin, dark and coloured), and its own word is at least 0.3 surer than the one of most.
- **More than one in ten differ: then it is not the pictures.** One row says so and offers to untick the trait; no picture is named. Of the eyes that is a note only: the tagger reads their colour by the light, and called those of one and the same person blue, green and brown.
- **The level:** nothing differs: Good, as in the mock-up, and never Strong, because nobody compares the faces yet (#203). Something does, or many differ in a trait: Fair. No trait could be judged: no word, and the rating says Good at most, as before.
- "It's fine" takes the picture out of it here, unlike for what repeats: then Studio has seen it wrong.
- A finding is a Look. It names one picture, so its row has all the tools there are: open, Trash, captions.

## Measured

| | judged in | differing pictures named | a foreign picture that looks different was found |
|---|---|---|---|
| hair | 16 of 20 sets | 4 | 130 of 484 (most others: a colour that is mixed up) |
| eyes | 3 | 0 | 7 of 7 |
| skin | 19 | 11 | 151 of 216 |
| body | 18 | 8 | 93 of 185 |
| photo or drawn | 16 | 1 | 154 of 158 |
| colour or black and white | 20 | 2 | 19 of 25 |

In the sets that show one person, 2 of about 200 pictures were named wrongly, both for the colour of the light. All others of the named ones are in sets that mix people.

Measured once more in the finished check (`CheckRealRatings`, 20 sets, hair, eyes, skin, body and accessories ticked): of 100 traits 38 were the same in all, 17 had one to four pictures that differ, 7 differed in many, and 38 could not be told (the eyes in 17 of 20 sets). Damaging a set never raised its rating.

## As built

- "Nobody has said what belongs to it" is no row of the list, as the mock-up had it, but the second sentence of the rating: a row would be a Look in every set that comes from elsewhere, and that is no fault.
- The answer is kept with its kind (`Belonging.Kind`), which the plan did not have: else the answer about a character would untick what a style is.
- The drop dialog writes what it is ("a style") into the check as well, when the category does not say it.
- Never Weak (review round 1): from 15 % of the pictures on it was, and one more picture that differed made it Fair again.
- What the user has said may change is kept as well (`mayChange`): the captions name it, and what nobody has said anything of stays as it usually is.
- What a character always has is not kept for the next dataset (review round 2); the other ticks are, as before.
- Known limits: there is one answer for a version, so ticking boxes as a style takes the place of what was said of it as a character. And three pictures whose eyes differ hold less back than two, because then the tagger is doubted.
- Without "Also create captions" the drop dialog asks nothing, so there is no answer then, and the check asks.
- `shell.js` is loaded before Blazor's script: the page could ask for `dnShell` before it was there (seen in the headless look, older than this).

## Tasks

1. **Core, the answer.** `Checking/Belonging.cs`: `[Flags] enum SetTraits`, `record Belonging(SetTraits Always, string? Thing)`, `Belonging.From(CaptionAsk)`, `Belonging.Into(CaptionAsk)`. `CheckSettings.Belongs`; `CheckFile` keeps it (an older file has none; what is in `belongs` of the clothes stays readable). `ClothingAnswer.Outfit` empty: whatever most wear. Tests: `BelongingTests`, `CheckFileTests`, `VarietyRulesTests`.
2. **Core, the rule.** `Checking/BelongsRules.cs`: `BelongsRules.Judge(pictures, scores, kind, settings, variety)` gives a `BelongsReport` of `BelongsTrait`s (values, unknown, ticked, the pictures that differ, state). `CheckKind.Differs`, `DiffersMuch`, `CheckGroup.Belongs`. Tests: `BelongsRulesTests`.
3. **Core, the rating.** `CheckRating.Of` takes the level. Tests: `CheckRatingTests`.
4. **Words.** `BelongsWords` (Electron), `RatingWords`, `CheckWords`, `CheckRows` (`CanTell`, a filter "Belongs"). Tests beside each.
5. **The page.** `CheckParts` shows the traits with their bars and boxes, and where the answer comes from. Tests: `BelongsPartTests`.
6. **The two other places.** `FilledDatasetDialog` leaves the answer with the new version (in the errand's place: the file); `WriteCaptionsDialog` opens with the version's answer and writes a changed one back. Tests in their classes.
7. CLAUDE.md, the design's "As built", the opt-in measurement (`CheckRealRatings` also prints what differs), a look in a headless browser, the whole test run, the pull request, three reviews.

## Out of scope

Whether the face is the same person's (#203). Taking out all that differ with one click (#209). The size of the body, the age, the length of the hair: the tagger's words for them change with the picture.
