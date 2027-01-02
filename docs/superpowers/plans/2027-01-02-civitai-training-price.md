# What a training at Civitai would cost (#182): implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On a dataset's Train step, "Train at Civitai…" opens a window that explains the Civitai key, or shows what a training would cost for every base model and whether the user's Buzz is enough. It spends nothing and sends no picture.

**Architecture:** The Civitai project gets a small client of its own (`Training/`): a table of base models, a price request that can only hold numbers, and the balance. A plain class in the Electron project (`CivitaiPrices`) decides what is asked and when; the window only draws what it knows. The key goes through one seam, `ICivitaiToken`.

**Tech stack:** .NET 10, Blazor, xUnit, bunit, FluentAssertions. No new library.

**Spec:** issue #182, [the research](../specs/2027-01-02-civitai-training-research.md), [the mock-up](../specs/assets/2027-01-02-train-at-civitai/mockup.html) (pages "No key yet" and "1. Settings and price"; the later ones are #183).

## Global constraints

- The price is Civitai's answer to `?whatif=true`, never a number of Studio's own, never an old one.
- No picture, file name, caption, name, trigger word or prompt text in a price request. Never an `externalId`, `tags` or `metadata`.
- `steps` and `epochs` always together, `resolution` never; `currencies` and `upgradeMode: "manual"` always; `allowMatureContent` never.
- Pony, Illustrious, NoobAI, SDXL and SD 1.5 name their checkpoint.
- All calls in the Civitai project, on an `HttpClient` of their own that follows no redirect (the key goes along). Not through the pacer.
- The key never in HTML, log, URL or error text. A balance never in the log or a file.
- Answers are read tolerantly: unknown fields ignored, no strict enums.
- Only the made-up server and a made-up key, in tests and when looking at it.
- The window has one size, nothing in it moves by itself, every choice has a tooltip, nothing about money is behind a click.
- The words are the mock-up's.

## Decisions

| Question | Decision | Why |
|---|---|---|
| Which settings does a price in the list stand for? | The steps set below. Saved LoRAs as set below once the user has typed a number, until then each base model's own (FLUX.1 dev: 5). Learning rate, size and pictures at once: the base's own, for the chosen one what stands in the boxes | Choosing a base then shows the very price the list promised |
| Asked anew when? | Whenever a request would be another one: 500 ms after the last key, at once for a choice. Three at a time, the chosen base first | Nine at once may be refused; nobody publishes the limit |
| Another kind of Buzz | Asks for the chosen base alone. The list keeps its prices, which name no kind | Civitai's own code notes that the kind does not change the price |
| How many pictures does the placeholder name? | The real number (1 to 1,000), with `https://fake` as the place | Civitai's own client does the same: the number may move the price a little |
| Test prompts | As many `sample prompt` as there are lines, at least one | License fees are priced only when there is one; the text is the user's own |
| Balance known | Numbers from the balance. The price answer for the chosen kind wins when it says "too little" though the number is enough | The balance is undocumented, and a key may have a spending limit |
| Balance not known | The chosen base is asked with each kind; `insufficientBuzz` says enough or not | Issue #182 |
| 401 | Back to the key page with a sentence | Nothing else works without a key |
| 429, 5xx | Three tries, `Retry-After` obeyed up to 30 s, then "not reachable" | A price request may be repeated: it spends nothing |
| Which pictures | Those not rated Trash, no videos; both are said | The AI-Toolkit window starts with the same choice |
| NSFW version | Green cannot be chosen, and says why | Civitai does not take it for mature sets |
| "Next" | Always off in this piece. The line beside it says the first reason (set, numbers, price, Buzz), and a note says that Studio cannot start one yet, with a link to Civitai's trainer | #183 |
| "Write them as tags…" | Goes to the Captions step and opens "Write captions…" there with tags chosen, when the engine can write | That is where a run is shown |

## Review focus

1. **Typing fast:** an answer for numbers that are no longer in the boxes must never be shown.
2. **A text instead of JSON** (Cloudflare's page with status 200 or 503): a sentence, no HTML on the page, no exception.
3. **The key is removed in another window** while this one is open: the key page, no endless asking.
4. **Civitai's error text repeats the key:** it is taken out.
5. **Numbers nobody can train with** (0, 1.5, "many", 99999, more saved LoRAs than steps): said, and nothing is asked.

## Files

| File | What it is for |
|---|---|
| `src/DiffusionNexus.Studio.Civitai/Training/TrainingBases.cs` | The table: `TrainingBase`, `LabelKind`, `TrainingBases.All` |
| `…/Training/TrainingRun.cs` | `BuzzKind`, `TrainingRun` (numbers only), the limits |
| `…/Training/PriceRequest.cs` | The body of a price request |
| `…/Training/ICivitaiTraining.cs` | The door: `PriceAsync`, `BalanceAsync`, `PriceAnswer`, `BuzzBalance`, `ICivitaiToken`, `CivitaiPages` |
| `…/Training/CivitaiTrainingClient.cs` | The client |
| `src/…Electron/Services/Training/CivitaiPrices.cs` | What is asked, what is known |
| `src/…Electron/Services/Training/CivitaiSet.cs` | What speaks against the set |
| `src/…Electron/Services/Accounts/ApiKeySaving.cs` | Saving a key with a sentence for what went wrong; Settings uses it too |
| `src/…Electron/Components/Pages/Datasets/CivitaiDialog.razor`, `CivitaiKeyPage.razor`, `BuzzPanel.razor`, `CivitaiWords.cs` | The window |
| changed: `TrainStep.razor`, `VersionView.razor`, `WriteCaptionsDialog.razor` (one parameter), `AccountsSection.razor`, `app.css` (after the training window's styles), both service registrations | |

---

### Task 1: The table and the price request

**Produces:**
- `enum LabelKind { Tags, Sentences }`, `enum BuzzKind { Blue, Green, Yellow }`
- `record TrainingBase(string Id, string Name, string Family, LabelKind Labels, string Ecosystem, string? Variant, string? Model, int Saved, double LearningRate, double TextEncoderRate, int Dim, int Alpha, int Batch, int MostBatch, double NoiseOffset, string Scheduler, string Optimizer)`
- `TrainingBases.All`, `TrainingBases.Of(string? id)`
- `record TrainingRun(TrainingBase Base, int Steps, int Saved, double LearningRate, int Dim, int Batch, int Pictures, int Prompts)`, `TrainingRun.Of(TrainingBase, int steps, int pictures, int prompts)`, constants `MostSteps = 10_000`, `MostSaved = 20`, `MostDim = 256`, `MostPictures = 1000`, `MostCaption = 8192`
- `PriceRequest.Body(TrainingRun run, BuzzKind kind) : string`

- [ ] Tests in `tests/DiffusionNexus.Studio.Civitai.Tests/Training/PriceRequestTests.cs`: the whole body for Illustrious (exact JSON); `Everybody_…`: for every base and kind no `externalId`, `resolution`, `tags`, `metadata`, `allowMatureContent`, `triggerWord`; `steps` and `epochs` both there; `currencies` has the one kind, `upgradeMode` is `manual`; every `sdxl` and `sd1` base names a model, and no two bases name the same one; the others have none; each base's own values are within the limits; another size keeps the base's share of alpha (FLUX.1 dev: 32 → 16, 64 → 32, 1 → 1).
- [ ] See them fail, write the three files, see them pass, commit.

### Task 2: The client

**Produces:**
- `interface ICivitaiToken { Task<string?> GetAsync(CancellationToken ct); }`, `CivitaiKeyToken(IApiKeys)`
- `enum PriceState { Priced, KeyRefused, Refused, NotReachable, Unreadable }`, `record PriceAnswer(PriceState State, long Buzz = 0, bool? IsTooLittle = null, string? Said = null, int? Status = null)`
- `record BuzzBalance(long? Blue, long? Green, long? Yellow)` with `Of(BuzzKind)`, `BuzzBalance.Unknown`; it prints no number (`ToString`)
- `interface ICivitaiTraining { Task<PriceAnswer> PriceAsync(TrainingRun run, BuzzKind kind, CancellationToken ct); Task<BuzzBalance> BalanceAsync(CancellationToken ct); }`
- `CivitaiTrainingClient(HttpClient http, ICivitaiToken token, TimeProvider? clock = null)`; `NewHandler()` follows no redirect
- No key is `KeyRefused` without a request.

- [ ] Tests `CivitaiTrainingClientTests`: address, method, Bearer, no key in the address; the price of a 200; unknown fields and states around it; `insufficientBuzz` true, false, null, absent; no `cost` or a negative one is `Unreadable`; 401; 402 is `Refused` and too little; 400 with `errors`, with `detail`, with `title` alone; an HTML page; the key in the answer's text is taken out; a long text is cut at 300 characters; 503 three times is three tries, 503 then 200 is a price; 429 waits for `Retry-After` and no more than 30 s; no connection, the client's own timeout; the caller's cancel is thrown; 302 is not followed. Balance: the known answer; one kind missing; every other shape is `Unknown`; `ToString` has no number.
- [ ] See them fail, write it, register both in `AddStudioCivitai`, see them pass, commit.

### Task 3: What is asked and what is known

**Consumes:** Task 2. **Produces:**
- `CivitaiPrices(ICivitaiTraining, TimeProvider, ILogger, Action changed) : IDisposable`; `Ask(TrainingRun chosen, IReadOnlyList<BuzzKind> kinds, IReadOnlyList<TrainingRun> others)`; `Forget()`; `Of(TrainingRun, BuzzKind) : PriceAnswer?`; `OfAny(TrainingRun) : PriceAnswer?`; `IsKeyRefused`
- `CivitaiSet.Of(IReadOnlyList<DatasetPictureItem> items, string trigger) : CivitaiSet` with `Pictures`, `Videos`, `Trash`, `TooLong` (names), `Tags`, `Sentences`, `WithCaption`, `WhyNot`

- [ ] Tests `CivitaiPricesTests`: the chosen one first, three at a time; an answer for a run nobody wants any more is never told and its request is cancelled; what was answered is not asked twice; another kind asks for the chosen one alone; a refused key stops the rest; one base that is refused leaves the others; an exception of the client is an answer, never thrown; after `Dispose` nothing is said; the log names base models, never a balance or a key.
- [ ] Tests `CivitaiSetTests`: trash and videos are left out and counted; 1,001 pictures; 8,192 and 8,193 characters, with the trigger word that is put in front counted; tags, sentences, mixed, none.
- [ ] See them fail, write it, see them pass, commit.

### Task 4: The window

**Consumes:** Tasks 1 to 3. **Produces:** `CivitaiDialog` (`Dataset`, `Version`, `Items`, `Trigger`, `OnWriteCaptions(CaptionForm)`, `OnCancel`), `ApiKeySaving.SaveAsync(IApiKeys, ApiKeyKind, string) : Task<string?>` (null: saved).

- [ ] Tests `CivitaiDialogTests` on `DatasetPagesContext` with `FakeCivitaiTraining` and the real `ApiKeys`:
  - the button on the Train step; off without pictures
  - no key: both boxes of the cost, why, three steps, "Create a key on Civitai" opens `https://civitai.com/user/account`; a key that works leads to the prices; one that is rejected can be saved anyway; one that cannot be a key cannot; the key is never in the markup
  - an unreadable key; a key that is removed meanwhile; 401
  - the prices in the list, one without a price says so, one being asked says so; choosing FLUX.1 dev puts 5 saved LoRAs and keeps its price
  - typing steps: no old price stays, one round of requests after the last key
  - the three kinds with their source, number, "Enough. … left afterwards", "… too little for this training"; the headline names the chosen kind; the line at the bottom; dollars only for bought ones
  - the balance is not told: the line with its link, and enough or not from the prices
  - "too little" from the price although the number is enough
  - an NSFW version: green is off and says why
  - what speaks against the set; each label sentence; "Write them as tags…" opens the caption dialog with tags
  - numbers nobody can train with
  - "Next" is off, the note leads to Civitai's trainer
  - every `select`, `input`, `textarea` and button in it has a tooltip
  - **with the real client over a made-up server: no file name, caption, trigger word, name or prompt in any request, no `externalId`, and the key only in the header**
- [ ] `AccountsSectionTests`: why and that the key is free; the button's words.
- [ ] See them fail, write it, see them pass, commit.

### Task 5: Look at it

- [ ] A copy of the sources in the scratchpad whose two addresses lead to a made-up server on this PC; own data folder, made-up dataset and key, `.electron` moved aside, a headless browser.
- [ ] At 1,000 × 650, 1,000 × 800 and 1,280 × 800, in both content modes: all three kinds and the price are in view without scrolling, the window has the same size on both pages and in every state, nothing moves when a base, a kind or a number changes. Problems found are fixed with a test where one can hold them.
- [ ] Delete the copy.

### Task 6: Documents and PR

- [ ] `CLAUDE.md`: "What a training at Civitai costs" under "Datasets"; "As built" in the research and a line in the mock-up's folder.
- [ ] `dotnet build DiffusionNexus.Studio.slnx` with 0 warnings, all test projects, script tests, licence gate; push; PR with "Closes #182".
- [ ] Three reviews, one after the other.

## Out of scope

Starting, uploading, the rules page, anything on disk (#183). The real server: the owner has not said yes to a request with their key. The requests that would be sent stand in the PR.
