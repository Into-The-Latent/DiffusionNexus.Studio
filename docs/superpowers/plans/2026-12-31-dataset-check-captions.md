# Dataset Check, part 2 (captions against pictures) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: `superpowers:executing-plans`, inline (the owner's rule for an Opus session). The review at the end goes
> to a fresh Opus subagent at high effort that gets this plan and the diff. Steps use checkbox (`- [ ]`) syntax.

**Goal:** The Check step finds captions that are not about their picture, on any PC, and can say plain "Ready" when everything was checked.

**Architecture:** The Gallery's picture tagger gets a second use: it gives the score of every general word it knows. A check asks it for each picture once and keeps the scores in Studio's cache.
What they mean for the captions is worked out in `Core` from the scores and the captions as they are, whenever the page needs it, as in part 1. So an edited caption is judged again at once.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, ONNX Runtime (there already, CPU only), xUnit, bunit 2.15.2, FluentAssertions 7.2.2. No new package.

**Spec:** `docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md`, part 2 of 4: "Layer 2: the tagger", "The formulas" (A caption against its picture; A wrong colour), "The bar for a check".
**Issue:** #141. **Branch:** `feature/dataset-check-captions`, from `feature/dataset-pre-check` (#139, not merged yet). One PR; nobody merges it without the owner's word.

## Global Constraints

- The tagger is downloaded only after a question that names its size. Nothing else is asked of the internet.
- One loaded model for the whole app: the Gallery's run and a check can go on at the same time, and it is unloaded when the last of them has ended.
- Findings are never stored, and neither is anything about captions. The scores belong to a file by path, size and time, and to one revision of the tagger.
- What was not compared is said, and then the verdict is never plain "Ready".
- `Core/Datasets/Checking` has no ONNX, no SkiaSharp and no UI.
- No picture, caption or name of a real set gets into the repository.
- Log through `LoggerNotes`: message = fixed words and numbers, names in the detail. Outside its own page a run has no name.
- `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings and green tests before every commit. Commit and push after each task.
- No test depends on the PC's speed, needs the real tagger, or touches the owner's data.

## Decisions, with what was measured (2026-12-31, 20 real sets, 786 captions; throwaway code)

| Rule | Decided | Why |
|---|---|---|
| Fit of a caption | as in the design's formula: all named words, `p` held between 0.0001 and 0.9999 | the best of seven variants, on each half of the sets |
| Doubtful (Note) | it fits its own picture better than fewer than **75 %** of the others (the design: 80 %) | at 80 % it doubted 5.8 % of the good ones, the bar is 4 %. Now 3.8 % |
| Surely wrong (Look) | doubtful, and the fit is below 0 | 1.0 % of the good ones; finds about 41 % of captions of a neighbour and 57 % of one further away. Both together: 66 % and 82 % |
| Fewer than 10 pictures with scores | no caption is judged | with 5 the Look names 1.6 % and the Note 10 % of the good ones |
| Wrong colour | the design's rule, but never for two colours that people mix up (table in task 1) | without that it named 3.6 % of the captions, nearly all red / brown, brown / black and blonde / white. With it 0.5 %. It finds 8 of 10 changed colours |
| Writing in the picture | a word of the list in task 1 scores at least 0.5 | 3 of about 780 pictures of sets without writing |
| Cannot be judged | fewer than 3 named words that differ | 82 of 786, most of them in two sets |

## Not in this part

The vision model as a judge, and changing it (parts 3 and 4). The footer's line about a check: the step says how far it is, and a run ends in a minute for 60 pictures. "Write better captions for all".

## Review Focus

1. The tagger is not there, its download is paused, fails, or the user says "Not now": the quick check's result must stand, be saved, and say what is missing. (Tasks 3 and 4)
2. The Gallery checks pictures while a dataset is checked, and one of them ends, is stopped or fails to load: the other goes on. (Task 2)
3. The user edits captions, rates pictures and says "It's fine" while the tagger still looks: nothing jumps, nothing is lost, and the new text is what is judged at the end. (Tasks 3 and 4)
4. The cache is deleted, damaged, or of another tagger: the captions count as not compared, never as fine. (Task 3)
5. A set of only trigger words, of captions in another language, or without captions: no false finding, and no plain "Ready" unless there was nothing to compare. (Tasks 1 and 4)

## Files

| File | Responsibility |
|---|---|
| `Core/Gallery/TaggerWords.cs` | `General`: the general words, and `GeneralScores(scores)` in their order |
| `Core/Datasets/Checking/WordScores.cs` | The scores of one set of pictures: words, a `Half[]` per picture |
| `Core/Datasets/Checking/CaptionMatch.cs` | Words of a caption, fit, what it says and what is seen |
| `Core/Datasets/Checking/PictureWords.cs` | Wrong colour, writing, what all pictures share: the lists and their rules |
| `Core/Datasets/Checking/CheckModels.cs`, `CheckRules.cs` | New kinds `WrongCaption`, `WrongColour`, `Writing`, `Shared`; `Judge` takes the scores |
| `Electron/Services/Gallery/Tagging/IPictureTagger.cs`, `OnnxPictureTagger.cs`, `PictureChecks.cs`, `TaggerFiles.cs` | Shared use |
| `Electron/Services/Datasets/Checking/TaggerScores.cs` | The cache of scores |
| `Electron/Services/Datasets/Checking/IDatasetChecks.cs`, `DatasetChecks.cs` | The run's new phases |
| `Electron/Services/Datasets/Checking/CheckView.cs`, `CheckWords.cs` | What is compared, plain "Ready", the sentences |
| `Electron/Components/Pages/Datasets/CheckStep.razor`, `CheckHead.razor`, `GetTaggerDialog.razor`, `VersionView.razor` | The question, progress, findings |

---

### Task 1: The rules (Core)

**Interfaces, produced:**

```csharp
// TaggerWords
public IReadOnlyList<string> General { get; }                    // category 0, in the list's order
public Half[] GeneralScores(ReadOnlySpan<float> scores);         // throws InvalidDataException when the length does not fit

public sealed class WordScores                                    // immutable
{
    public WordScores(IReadOnlyList<string> words, IReadOnlyDictionary<string, Half[]> pictures);   // by file name, case ignored
    public IReadOnlyList<string> Words { get; }
    public bool Has(string picture);
}

public sealed record CaptionJudgement(string Picture, CaptionFit Fit, IReadOnlyList<string> Says, IReadOnlyList<string> Sees);
public enum CaptionFit { CannotSay, Fits, Doubtful, Wrong }

public static class CaptionMatch
{
    public const int LeastPictures = 10, LeastWords = 3; public const double LeastShare = 0.75;
    public static IReadOnlyList<CaptionJudgement> Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, IReadOnlyList<SamePair> pairs);
}
```

`CheckRules.Judge(pictures, pairs, settings, kind, WordScores? scores = null)`. `CheckFacts` gets `IReadOnlyList<string>? Says`, `Sees`, `int? Of`.

- `Judge` looks at judged pictures that have scores and a caption that is neither blank nor a refusal. A picture that is the same as the caption's own one (`pairs`) is not one of "the others".
- `Says`: up to 3 named words, the least seen in the own picture first, only those with `p` under 0.35. `Sees`: up to 3 words that are not named, `p` at least 0.5, the largest `z` first. Underscores are shown as blanks.
- A caption's words: letters only, lower case; "ies" becomes "y" (longer than 4), a last "s" goes (longer than 3, not "ss"). The same for the parts of a tagger's word. A tagger's word needs three characters or more.
- **Colours:** black, white, red, blue, green, yellow, brown, blonde (blond), pink, purple, grey (gray), orange, silver, aqua. Things: hair, eyes, dress, shirt, skirt, jacket, gloves. Between them up to two words, none of which is a colour, a thing, "and" or "with".
  Mixed up, never a finding: red/brown, red/orange, red/pink, brown/black, brown/blonde, brown/orange, brown/grey, blonde/white, blonde/yellow, blonde/orange, blonde/silver, white/grey, white/silver, grey/silver, grey/black, grey/blue, silver/blue,
  blue/aqua, green/aqua, blue/purple, pink/purple, blue/black, green/brown (eyes).
- **Writing:** watermark, sample_watermark, signature, artist_name, web_address, logo, artist_logo, copyright_name, copyright_notice, dated, timestamp, the words ending in `_username`, and english_text, chinese_text, korean_text, russian_text. Named by the caption when it has a word that begins with one of:
  text, letter, word, writ, watermark, signature, logo, sign, caption, label, number, title, read, say, name, percent, banner, poster.
- **Shared:** one finding for the set with all of them: in at least 85 % of at least 10 pictures with scores (`p` at least 0.35), named by at most 20 % of the written captions. Not when all captions are the same. The list, with the stems that name each:
  looking_at_viewer (view, camera, look), white/black/grey/simple_background (background, backdrop), indoors (indoor, room, inside, studio), outdoors (outdoor, outside), day (day, sun), night (night), smile (smil, grin), closed_mouth (mouth, lip), open_mouth (mouth), standing (stand), sitting (sit, seat),
  upper_body (upper, waist, bust, portrait, half), full_body (full, whole), cowboy_shot (cowboy, thigh, knee, medium, three), portrait (portrait, face, head, close), from_side (side, profile), from_behind (behind, back), blurry_background and depth_of_field (blur, focus, field, bokeh).
- Weights: `WrongCaption` Look when Wrong, Note when Doubtful; the others Note. `Writing` is of the group Picture, the others of Caption. Basis: identity and caption, as in part 1; for `Shared` the words.

- [ ] **Step 1: tests first.** `CaptionMatchTests`: a made set of 12 with words `w00`…; its own caption fits; two swapped are Wrong with the right Says and Sees; 10 of 37 swapped make the verdict other than Ready; nine pictures judge nothing; a caption in Cyrillic, one with two named words, a blank one and a refusal cannot be judged or are left out; plural and "t-shirt"
  and "long red wavy hair"; a double of the own picture is no better fit; 500 pictures cost at most 32 times what 100 do (`ThreadWork`). `PictureWordsTests`: each rule on both sides of its limit; a mixed-up pair is none; a caption that names the writing; the shared list says the words and numbers; none when all captions are the trigger word.
  `TaggerWordsTests`: `General` and `GeneralScores`. `CheckRulesTests`: weights, groups, no scores changes nothing.
- [ ] **Step 2:** see them fail. **Step 3:** implement. **Step 4:** `dotnet test tests/DiffusionNexus.Studio.Core.Tests` green. **Step 5:** commit "feat: a caption is compared with what the tagger sees in its picture (#141)".

### Task 2: One tagger for two

**Interfaces, produced:**

```csharp
public interface IPictureTagger
{
    /// Loads the model for the first who asks; the next one gets the same. Throws when it cannot be loaded; then nothing is.
    Task<ITaggerUse> UseAsync(string modelFile, string wordsFile, int threads, CancellationToken ct);
}
public interface ITaggerUse : IAsyncDisposable     // the last one that is disposed gives the memory back; twice is once
{
    IReadOnlyList<string> Words { get; }            // the general ones
    Task<PictureTags> TagAsync(string path, CancellationToken ct);
    Task<Half[]> ScoreAsync(string path, CancellationToken ct);
}
```

`PictureChecks` takes a use instead of Load and Unload. `TaggerFiles.GetAsync`: files are looked at and fetched by one caller at a time per file (the queue has one job per key anyway); a caller that gives up pauses the downloads only when nobody else waits for them. `TaggerFile.Request`: `AskedBy` is "Picture tagger".

- [ ] **Step 1: tests first.** `OnnxPictureTaggerTests` (its tiny made model): two uses load once, the first one's end leaves the second working, the last one frees the file; a use that was disposed throws; a load that fails leaves the other's; `ScoreAsync` has the general words' scores alone. `TaggerFilesTests`: one of two that wait gives up, and nothing is paused; the last one pauses.
  `PictureChecksTests` moved to the new shape, nothing dropped.
- [ ] Steps 2 to 5 as above; `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --filter Tagg|PictureChecks`; commit "refactor: the tagger can be used by two at the same time (#141)".

### Task 3: The run and the cache

**Interfaces, produced:**

```csharp
public sealed class TaggerScores(string folder, string revision, ILogger? logger)      // StudioPaths.CheckCacheFolder = cache\checks
{
    WordScores Read(IEnumerable<DatasetMedia> pictures);     // what is there; the same instance as before when it would be the same
    void Save(DatasetMedia picture, IReadOnlyList<string> words, Half[] scores);   // never throws: a full disk costs the cache, not the check
    Task SweepAsync();                                        // 90 days, as the previews
}
enum CheckPhase { Looking, Comparing, Fetching, Loading, Reading }                     // Fetching: Done and Total are bytes
record CheckRun(..., string? NotCompared, WordScores? Scores);                         // why the captions were not compared, a sentence
bool Start(DatasetVersion version, LoraKind kind, bool withTagger);
long BytesToFetch();                                                                   // for the question
bool IsTaggerDeclined { get; set; }                                                    // "Not now", for as long as Studio runs
```

- After the quick part the record is saved and published in `CheckRun.Result` while the run goes on; at the end the last line of the history is written again with the numbers of all. **Its time stays:** the page takes another time for another check and would list anew.
- The scores are in memory for the last version checked and in the cache: one file per picture, `{folder}\{first 8 of the revision}\{DatasetMediaKeys.KeyOf}.half` with a word count in front, and `words.txt`. A file of another length counts as none.
- Only still pictures that were measured are looked at; the file must be as it was listed before and after. One that cannot be read is said in the log and left without scores.
- No written caption: the tagger is not used at all. Stopped while it looks: what it has is kept, the run is `Stopped`, `IsComplete` stays true because the quick part was.
- `TaggerNotThereException`: the run ends `Done` with `NotCompared` = its sentence. The tagger cannot be loaded: "The picture tagger could not be started. The console says why."
- At the end captions and ratings are read again from the folder for the numbers in the history.

- [ ] **Step 1: tests first.** `TaggerScoresTests`: comes back; another size, time or revision, a cut file and no folder are "not there"; a folder that cannot be written loses nothing else; the sweep. `DatasetChecksTests` with `FakePictureTagger` and `FakeTaggerFiles`: scores arrive; only new pictures are asked for; the quick result is there while the tagger waits; stopped in the middle;
  no tagger wanted, not there, not loadable; no captions; a file that changes meanwhile; the use is always given back; the log names no file in its messages.
- [ ] Steps 2 to 5; commit "feat: the dataset check asks the tagger (#141)".

### Task 4: The page

- `CheckView.Of(record, items, proposed, scores, before)`. New: `NotCompared` (written captions of pictures without scores), `CannotSay`. `everythingWasChecked` = the record is complete, and nothing is not measured, unread, moving, a video, not compared or without a judgement.
- Sentences (`CheckWords`): titles "The caption does not seem to be about this picture" (Look), "The caption may not fit this picture" (Note), "The colour may be wrong", "There is writing in the picture", "Nearly all pictures share something no caption says". Why: "It says: beach, hat. The tagger sees: indoors, standing." with only the halves that hold something;
  "The caption says red hair, the tagger sees blonde hair."; "The LoRA may learn to draw it. When it belongs there, say so in the caption."; "Looking at the viewer (35 of 37), a white background (36 of 37). The LoRA learns that as part of its subject."
- Left out: "9 captions were not compared with their pictures." with the button "Compare them…" when nothing runs; "4 captions have too few words the tagger knows to be compared."; "With fewer than 10 pictures captions cannot be compared with them."; `NotCompared` of the run.
- `VersionView` reads the scores with each look at the folder, only in the steps Check and Train, and takes a run's `Result` and `Scores` whenever they are new.
- **The question** (`GetTaggerDialog`): when "Check" is pressed, captions are there, the tagger is not and it was not declined: "Compare the captions with the pictures too?" with the size, "Download and check" and "Not now". "Compare them…" asks again.
- Its rows merge while the tagger works: the list is made anew only for another check's time.

- [ ] **Step 1: tests first**, in `CheckViewTests`, `CheckWordsTests` and `CheckStepTests`: plain "Ready", and each reason why not; a wrong caption's row with its sentence, judged again after an edit without a run; the question, both answers, not again after "Not now", the button; quick rows are there while the tagger works, and stay in place when it ends; "It's fine" meanwhile survives; a cache that is gone;
  the switch to SFW mode with the question open; Train says "Ready".
- [ ] Steps 2 to 5; commit "feat: the Check step says which captions do not fit their pictures (#141)".

### Task 5: Measured with the shipped code

- [ ] `CheckRealSetsTests` gets a second test, for `STUDIO_TESTS_CHECK_SETS` and `STUDIO_TESTS_TAGGER` together: good captions, the neighbour's, one further away, changed colours, writing drawn into pictures, what is shared, how many cannot be judged, seconds per picture, milliseconds of `CheckRules.Judge` for the largest set. It asserts the bar (Look at most 1 in 100 plus one, each Note at most 4 in 100).
- [ ] Run it (`-c Release`). A rule over the bar is changed or left out, and the design says so.
- [ ] Try it in the running app on made pictures and with the real tagger, on the BenQ, in a scratch data folder.
- [ ] Design "As built" for part 2, CLAUDE.md, whole suite, commit, push; fresh review; fixes test-first; PR.
