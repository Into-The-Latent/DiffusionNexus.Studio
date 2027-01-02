# Studio can train LoRAs on Civitai

Civitai has a public, documented API that trains LoRAs, and DiffusionNexus Studio can use all of it from a PC without a server of its own. Studio uploads each picture to `POST /v2/consumer/blobs`, sends one `training` step with captions to `POST /v2/consumer/workflows`, asks for the state by long polling, and downloads one `.safetensors` per checkpoint. The price is known beforehand: the same request with `?whatif=true` costs nothing, and Civitai's own client gets its price with a placeholder dataset, so no picture has to leave the PC for it. A default run costs 500 Buzz ($0.50) for SDXL and 2,000 for FLUX.1. Three things decide whether the feature is safe: **a paid start must carry its own `externalId`**, or a lost answer can charge twice; **Pony and Illustrious must name their base checkpoint**, or they silently train on plain SDXL; and **a run can be held for human review for up to 48 hours**, which is neither "queued" nor "failed". Start with the personal key Studio already stores, behind a seam that OAuth can replace, because Civitai tells makers of third-party apps to use OAuth. Nothing here was tested with an account: refunds, the largest picture and Blue Buzz for mature sets stay open until the owner tries them.

**How sure each fact is.** **[doc]** is Civitai's developer, help or legal text. **[schema]** is the published OpenAPI document. **[source]** was only read in Civitai's public code, commit `2fe613c` of 1 January 2027; it describes their website and promises nothing to others. **[user]** is one person's report. **[proposal]** is this report's own conclusion. All was read on 1 and 2 January 2027.

## Six calls carry a training from price to file

The host is `https://orchestration.civitai.com`, and every call needs `Authorization: Bearer <token>` ([authentication](https://developer.civitai.com/orchestration/guide/authentication.md)). An official OpenAPI document describes it all ([v2-consumers.json](https://orchestration.civitai.com/openapi/v2-consumers.json)). There is no .NET client, and the Python one is retired ([civitai-python](https://github.com/civitai/civitai-python)). A small hand-written client is the right size.

| Purpose | Request | Answer |
|---|---|---|
| Upload a picture | `POST /v2/consumer/blobs`, raw bytes, `Content-Type: image/png` | 201 with a `Blob`; 400, 401, 413, 415, 422 |
| Is it ready? | `HEAD /v2/consumer/blobs/{id}` | 204 ready; 404 gone; 503 with `x-scan-status` **[source]** |
| Price | `POST /v2/consumer/workflows?whatif=true` | `cost.total`, `transactions.insufficientBuzz` |
| Start | `POST /v2/consumer/workflows?wait=0` | 200, 202; 400, 401, 402, 403, 429 |
| Look | `GET /v2/consumer/workflows/{id}?wait=30&until=change` | 200, 202 |
| Cancel | `PUT /v2/consumer/workflows/{id}` with `{"status":"canceled"}` | |

Two more are needed around them. `GET /v2/consumer/workflows?tags=…&fromDate=…&take=100&hideMatureContent=false` finds runs again. `GET /v2/consumer/blobs/{id}?download=true&filename=…` redirects to a file ([schema](https://orchestration.civitai.com/openapi/v2-consumers.json)). The list hides mature runs by default, so always send `hideMatureContent=false` ([QueryWorkflows](https://developer.civitai.com/orchestration/reference/operations/QueryWorkflows.md)). Do not use `POST /v2/consumer/recipes/training`: it waits until the end and is cancelled when the connection drops ([submitting work](https://developer.civitai.com/orchestration/guide/submitting-work.md)).

### The request

This body is put together from the documented fields; it was not sent.

```json
{
  "externalId": "4f1c…32 hex digits",
  "tags": ["civitai", "training", "diffusionnexus-studio", "submit:4f1c…"],
  "metadata": { "v": 1, "name": "My character", "loraType": "character",
                "imageCount": 24, "trigger": "ohwx" },
  "currencies": ["blue"],
  "upgradeMode": "manual",
  "steps": [{
    "$type": "training",
    "name": "train",
    "priority": "normal",
    "retries": 2,
    "input": {
      "engine": "ai-toolkit",
      "ecosystem": "sdxl",
      "model": "urn:air:sdxl:checkpoint:civitai:795765@889818",
      "trainingData": { "type": "blobs", "items": [
        { "air": "urn:air:other:other:orchestrator:blob@<id>",
          "caption": "ohwx, red dress, standing" } ] },
      "steps": 2000, "epochs": 10, "batchSize": 4,
      "lr": 0.0005, "trainTextEncoder": true, "textEncoderLr": 0.00005,
      "lrScheduler": "cosine", "optimizerType": "adafactor",
      "networkDim": 32, "networkAlpha": 32,
      "triggerWord": "ohwx",
      "samples": { "prompts": ["ohwx in a park"], "negativePrompt": "blurry" },
      "trace": "events"
    }
  }]
}
```

`engine: "ai-toolkit"` is the only documented engine ([training](https://developer.civitai.com/orchestration/recipes/training.md)). `kohya`, `comfy` and the older step `imageResourceTraining` stand only in the schema.

| Field | Limits | Left out |
|---|---|---|
| `trainingData.items` | 1,000 at most; `caption` up to 8,192 characters | required |
| `steps` | 1 to 10,000 | 2,000 (LTX 3,000) |
| `epochs` (saved checkpoints) | 1 to 200; the website offers 1 to 20 | steps ÷ 200 |
| `batchSize` | 4 for `sdxl`, `sd1`; 2 for `zimageturbo`, `zimagebase`, `ernie`, Klein 4b; else 1 | 1 |
| `lr`, `textEncoderLr` | 0 to 1; 0.1 or more only with Prodigy **[source]** | 1e-4; 5e-5 for SDXL and SD 1.5 |
| `networkDim`, `networkAlpha` | 1 to 256 | 32 (16 for `flux1`, `chroma`, `qwen`); alpha = dim |
| `lrScheduler` | `constant`, `constant_with_warmup`, `cosine`, `linear`, `step` | `constant` |
| `optimizerType` | `adamw`, `adamw8bit`, `adam8bit`, `lion`, `lion8bit`, `adafactor`, `adagrad`, `prodigy`, `prodigy8bit`, `automagic` | `adamw8bit`; SDXL `adafactor` |
| `captionDropoutRate`, `noiseOffset` | 0 to 1 | noise 0; SDXL 0.1 |
| `shuffleTokens`, `keepTokens` (tags only) | bool; 0 to 10 | false; 0 |
| `minSnrGamma` (`sdxl`, `sd1` only) | 0 to 20 | 5 |
| `continueFrom` | AIR of a LoRA of the same ecosystem | |
| `externalId` | 1 to 128 of `A-Z a-z 0-9 _ -` | |
| `tags` | 20, each up to 200 characters | |

Sources: [schema](https://orchestration.civitai.com/openapi/v2-consumers.json), [training](https://developer.civitai.com/orchestration/recipes/training.md), [submit](https://developer.civitai.com/orchestration/reference/operations/SubmitWorkflow.md), [trainingModels.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/data/trainingModels.ts). A response schema speaks of 10 tags instead of 20, so stay below 10.

**Always send `steps` together with `epochs`.** Epochs alone fall back to an older flat price ([training](https://developer.civitai.com/orchestration/recipes/training.md)). Never send `resolution`: some documented examples have it, but the schema does not, and a code comment says the server drops it ([trainingModels.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/data/trainingModels.ts)). Fields that were ignored come back as `steps[].warnings[]` with `code: "fieldIgnored"` **[source]** ([training-options.ts](https://github.com/civitai/civitai/blob/2fe613c/packages/civitai-shared/src/training-options.ts)).

### The pictures

Accepted are jpg, png, webp, mp4, webm, mp3 and wav ([training](https://developer.civitai.com/orchestration/recipes/training.md)). Studio's export already turns BMP and GIF into PNG, and the same step fits here. A ZIP is no way in: only Hugging Face or Civitai's own storage may host it, and the blob endpoint refuses it ([training](https://developer.civitai.com/orchestration/recipes/training.md)).

**An upload can succeed and still be a refusal.** A 2xx answer with a `blockedReason` and no `url` means the picture was blocked; 413, 415 and 422 are final for that file **[source]** ([upload.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/upload.ts)). The `Blob` also carries `nsfwLevel` (`pg`, `pg13`, `r`, `x`, `xxx`, `na`), so Studio knows before the start which pictures make the set mature ([UploadConsumerBlob](https://developer.civitai.com/orchestration/reference/operations/UploadConsumerBlob.md)).

A fresh blob may still be in the scanner. The start then answers 400 with `trainingDataNotReady` **[source]**. Civitai's client reads `HEAD` eight at a time with 15 seconds each; 503 with `x-scan-status: pending` means wait, and 204 with `x-blocked-reason` means unusable ([upload-readiness.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/upload-readiness.ts)). Blobs live about 30 days, and each use restarts that clock ([training](https://developer.civitai.com/orchestration/recipes/training.md)). Remember the blob id with the file's hash, so that a second run uploads nothing twice.

The docs allow each blob once per request. Civitai's own client repeats one under different `path` values **[source]** ([train-core.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/train-core.ts)). Leave repeats out, and drop a second item whose returned id is the same: whether equal pictures get equal ids is not documented.

### What to offer first, and with which settings

A bare API call does not train like the website, because the API's defaults differ (learning rate 1e-4, batch 1, constant scheduler). Studio should therefore send the website's values as visible numbers the user can change **[proposal]**.

| Base | `ecosystem` and extras | `model` AIR | Labels | Epochs | LR / text encoder | Dim / alpha | Batch | Scheduler, optimizer | 2,000 steps |
|---|---|---|---|---|---|---|---|---|---|
| SDXL 1.0 | `sdxl` | `urn:air:sdxl:checkpoint:civitai:101055@128078` | tags | 10 | 5e-4 / 5e-5 | 32/32 | 4 | cosine, adafactor | 500 |
| Pony | `sdxl` | `urn:air:sdxl:checkpoint:civitai:257749@290640` | tags | 10 | same | 32/32 | 4 | same | 500 |
| Illustrious | `sdxl` | `urn:air:sdxl:checkpoint:civitai:795765@889818` | tags | 10 | same | 32/32 | 4 | same | 500 |
| NoobAI Eps 1.1 | `sdxl` | `urn:air:sdxl:checkpoint:civitai:833294@1116447` | tags | 10 | same | 32/32 | 4 | same | 500 |
| SD 1.5 | `sd1` | `urn:air:sd1:checkpoint:civitai:127227@139180` | tags | 10 | same | 32/32 | 4 | same | 500 |
| Z-Image Turbo | `zimageturbo` | none | sentences | 10 | 1e-4 / none | 32/32 | 2 | constant, adamw8bit | 1,000 |
| FLUX.2 Klein | `flux2klein`, `modelVariant` `4b` or `9b` | none | sentences | 10 | 1e-4 / none | 32/32 | 2; 9b: 1 | constant, adamw8bit | 500; 1,000 |
| FLUX.1 dev | `flux1`, `modelVariant` `dev` | none | sentences | 5 | 5e-4 / none | 32/16 | 1 | cosine, adamw8bit | 1,900 |

AIRs, labels and settings are **[source]** ([trainingModels.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/data/trainingModels.ts)); prices follow from the documented rates. The website also lists batch 2 for Klein 9b, where the schema allows 1.

**The base model holds four traps.** Without `model`, Pony and Illustrious "both ran on plain SDXL 1.0" ([train-core.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/train-core.ts)). Only `sd1`, `sdxl` and `anima` honour a custom base; every other family ignores it and charges for its official one. For the official Anima the field must be left out, or a licence fee is billed per checkpoint ([training.orch.ts](https://github.com/civitai/civitai/blob/2fe613c/src/server/services/orchestrator/training/training.orch.ts)). Qwen-Image needs `version: "2509"`, because the default points at a resource that does not resolve. All four are **[source]**.

Wan is documented and priced, yet it is missing from the live schema's ecosystems ([Wan](https://developer.civitai.com/orchestration/recipes/training-wan.md), [schema](https://orchestration.civitai.com/openapi/v2-consumers.json)). Leave it out until a price request proves it. Keep the list of bases as data in one place: **no endpoint says which bases can be trained today**, and Civitai can switch single ones off ([training-blocked-models.ts](https://github.com/civitai/civitai/blob/2fe613c/src/utils/training-blocked-models.ts)).

Two label rules need code. `triggerWord` works only for `sd1`, `sdxl`, `flux1`, `chroma`, `zimagebase`, `zimageturbo` and `flux2klein` ([schema](https://orchestration.civitai.com/openapi/v2-consumers.json)). The website also puts the word in front of every label that lacks it ([Studio guide](https://education.civitai.com/civitais-guide-to-training-studio/)). Whether the API does that too is not stated, so Studio should do it itself and show it.

## A safe start takes five steps and its own key

**Price first, without the pictures.** The formula is steps × rate + epochs × surcharge, never below 80 % of the default run ([training](https://developer.civitai.com/orchestration/recipes/training.md)). Halving the steps therefore saves at most a fifth. Show the `whatif` answer and never a price of Studio's own: many newer families have no published rate, and prices changed shape in June 2026 ([archived announcement](https://civarchive.com/articles/31288/training-tuned-smarter-defaults-per-step-pricing-and-train-further)).

Civitai's client prices with `"trainingData": {"type":"zip","sourceUrl":"https://fake","count":20}` in place of the real set. It always sends at least one sample prompt, because licence fees are only priced when a run makes samples **[source]** ([orchestrator-core.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/orchestrator-core.ts)). The docs bill sample pictures extra; Civitai's developers got the same quote for 1, 3 and 6 prompts in September 2026. Trust the answer, not either statement.

**The order [proposal]:**

| Step | What Studio does | Why |
|---|---|---|
| 1 | Price with the placeholder; no `externalId` | Nothing leaves the PC, nothing is spent |
| 2 | Show the rules and what is sent, then upload after a yes | Uploads cannot be deleted |
| 3 | `whatif` with the real body, still without `externalId` | Finds files that are not ready and the final price |
| 4 | Write key, body and price to disk, then start once with `wait=0` | Survives a crash in the worst moment |
| 5 | Save the workflow id at once, then watch | The run belongs to Studio again after a restart |

If step 3 costs more than what the user agreed to, ask again.

**The same `externalId` returns the same workflow instead of a second charged one.** It also returns one left by an earlier `whatif` ([SubmitWorkflow](https://developer.civitai.com/orchestration/reference/operations/SubmitWorkflow.md)). A price request that carries the id would block the real start, so never send it there. Make a new id for each deliberate start, and reuse it only to repeat that very start. After a timeout, a 408 or a 5xx, ask the list for the tag `submit:<id>` before sending again. Civitai's own client works this way with its tag and starts nothing when it cannot ask **[source]** ([train-core.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/train-core.ts)). How long an id is remembered is not documented, so look the tag up first after a long break.

The danger is real. A developer on Civitai's app platform saw a start reported as unconfirmed although it ran and was charged **[user]** ([issue 541](https://github.com/civitai/civitai-app-starters/issues/541)). PaintDeck, the one other desktop program found that trains this way, repeats its paid start without any key ([repository](https://github.com/sressky12-ux/PaintDeck)). Do not copy that part.

### The user picks the Buzz

1,000 Buzz are one dollar ([train.tsx](https://github.com/civitai/civitai/blob/2fe613c/src/pages/train.tsx)). Blue is earned, green is bought by card, yellow by crypto ([Buzz colours](https://education.civitai.com/buzz-colors-blue-yellow-and-green/)). Without `currencies` the API takes blue, then green, then yellow, and mixes them as needed. **`upgradeMode` is `automatic` by default, which may swap the charge to yellow by itself** ([submitting work](https://developer.civitai.com/orchestration/guide/submitting-work.md)).

Always send the colours the user chose and `upgradeMode: "manual"`. Leave `allowMatureContent` out, as Civitai's client does: `true` forces yellow. The literals are `blue`, `green` and `yellow`; the schema's `fakeRed` is not for users. Take green away as soon as one upload is rated `r` or higher, because such a set cannot be paid with it ([Studio guide](https://education.civitai.com/civitais-guide-to-training-studio/)).

For blue and mature sets three Civitai sources contradict each other. The API page says blue is for SFW work only, the guide says it needs a membership, and the code says blue always pays for training. Show the choice, and let the server's answer decide.

The balance is not in `GET /api/v1/me`. It sits behind an internal call, `buzz.getUserAccount`, with the right `BuzzRead` ([Buzz limits](https://developer.civitai.com/site/oauth/buzz-limits.md)). The website's own call is `buzz.getBuzzAccount`; tried once on 2027-01-02 with the owner's saved key, it answers 200 with one number each for blue, green and yellow. It is not documented, so it is for showing alone. When it does not answer, `transactions.insufficientBuzz` in the price answer says whether the user has too little ([schema](https://developer.civitai.com/openapi/v2-consumers.json)). It does not reveal an app's spending cap, and a cap and an empty account look alike.

### Key now, OAuth before many people use it

| | Personal key | OAuth |
|---|---|---|
| Civitai's word | For scripting one's own account | For apps other users sign in to ([OAuth](https://developer.civitai.com/site/oauth.md)) |
| Effort | Studio already stores and checks one | Registration, browser sign-in, token renewal |
| Rights | Full unless narrowed; some keys cannot train **[source]** ([api-key.schema.ts](https://github.com/civitai/civitai/blob/2fe613c/src/server/schema/api-key.schema.ts)) | `AIServicesWrite` (32768), `AIServicesRead` (16384) |
| Spending cap | Optional on the key **[source]** | The user sets it at consent |

The terms allow automated access through the public API with one's own credentials ([ToS 11.4](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/tos.md)), and nothing found forbids a pasted key. **Recommendation: build on the existing key, put a small "give me a token" seam in front of it, and ask Civitai before the feature reaches a Stable release.**

OAuth suits an open-source app, because a "Public" client has no secret, only PKCE. Its traps are in the details:

- **Redirect address:** it must match character for character, so the port on localhost must be fixed and registered ([registration](https://developer.civitai.com/site/oauth/register-app.md)).
- **Tokens:** an access token lives one hour, a refresh token 30 days, and each renewal invalidates the old refresh token. Two running Studios that share one settings folder would sign each other out unless renewal is locked **[proposal]**.
- **Host:** call `auth.civitai.com` directly, because .NET drops the Authorization header on the redirect from the old address ([endpoints](https://developer.civitai.com/site/oauth/endpoints.md)).

## Runs wait, stall and expire, so Studio must too

### Progress

Long polling replaces webhooks, which a desktop app cannot receive. `wait=30&until=change` answers as soon as the status or a step changes ([GetWorkflow](https://developer.civitai.com/orchestration/reference/operations/GetWorkflow.md)). Use it while the page is open and a plain look every 30 to 60 seconds otherwise **[proposal]**. Keep `wait` well below the HTTP client's timeout. **These calls must not go through the pacer that Studio's other Civitai calls share:** a request that waits 30 seconds there would hold up every search.

| The API says | Studio shows |
|---|---|
| `unassigned`, `preparing`, `scheduled` | Waiting, with `queuePosition.precedingJobs`, or what `preparation[]` is loading |
| `processing` | Training, with step and time left |
| any of these with `moderationStatus: underReview` | **Waiting for review by Civitai**, usually within a day, 48 hours at most |
| `succeeded` | Finished |
| `failed` with `rejected` | Not approved; the same set must not be sent again |
| `failed`, `expired`, `canceled` | Failed (with `output.errors[]`), not reviewed in time or timed out, cancelled |
| no answer, 401, 429, 5xx | **Not reachable right now**, never "failed" |

States are **[schema]**; the review wording is **[source]** ([training-review.ts](https://github.com/civitai/civitai/blob/2fe613c/packages/civitai-shared/src/training-review.ts)). A run can be held at the start and again after its last epoch. A run may also move back from `scheduled` to `preparing`.

`estimatedProgressRate` is a rough share. Real steps need `trace: "events"`: each epoch then has a `traceUrl`, a stream of JSON lines with `step`, `maxSteps` and `secondsPerStep` ([training](https://developer.civitai.com/orchestration/recipes/training.md)). It answers 404 until its first line, lines may be missing, and it is signed anew at every look, so compare it without its query **[source]** ([trace.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/trace.ts)). Phase names differ between docs and code, so an unknown one is shown neutrally.

Promise no minutes. The docs say 5 to 15 minutes for SDXL ([SDXL](https://developer.civitai.com/orchestration/recipes/training-sdxl-sd1.md)), while one logged run took two hours **[user]** ([issue 541](https://github.com/civitai/civitai-app-starters/issues/541)).

### Results

`output.epochs[]` holds `epochNumber`, `model`, `samples[]` and `traceUrl`. An epoch can be fetched as soon as `model.available` is true, also while later ones still train ([schema](https://orchestration.civitai.com/openapi/v2-consumers.json)). **Finished runs and files are kept for about 30 days, and their addresses expire earlier** ([results](https://developer.civitai.com/orchestration/guide/results-and-webhooks.md)). Studio should bring every checkpoint home by itself.

The download queue should keep the lasting blob address, not the signed one, which would be stale after a pause and is a secret of sorts **[proposal]**. The answer has no hash and no size. Check each file by its own safetensors header, as Studio already does with AI-Toolkit's, and take base model and trigger word from Studio's own record: whether the file names them is not documented.

### Errors

Errors are `application/problem+json`; a 400 has an `errors` map. Do not repeat 400, 401, 403 or 404. For 429 and 5xx obey `Retry-After`, back off up to about 30 seconds and stop after about five tries ([errors](https://developer.civitai.com/orchestration/guide/errors-and-retries.md)). The only exceptions are `trainingDataNotReady`, where waiting helps, and the paid start, which follows the rule above.

**Read answers tolerantly.** The docs write `Approved`, the schema `approved`. The docs mention `steps[].jobs[]`, which the schema does not have. Ecosystems and fields arrive every few weeks. Compare without case, keep an unknown value as "unknown", and ignore unknown fields. In C# that means plain strings instead of strict enums, and no polymorphic reading by `$type`: both throw on a value they do not know.

### Money back

The website's guide says failed runs are refunded automatically, and that editing advanced settings gives up a refund ([Studio guide](https://education.civitai.com/civitais-guide-to-training-studio/)). Whether that loss covers failed runs, or an API run with explicit settings, is unclear. The API docs promise nothing for trainings. Deleting a workflow "may" refund work that has not started ([DeleteWorkflow](https://developer.civitai.com/orchestration/reference/operations/DeleteWorkflow.md)). Show the `credit` rows in `transactions.list[]` and promise nothing. Warn before a cancel that the Buzz may be gone. Never call `DELETE`, which removes the run itself.

## Rules belong in front of the upload, not after it

Every picture is scanned, and a set that was denied stays on record **[source]** ([training.constants.ts](https://github.com/civitai/civitai/blob/2fe613c/src/shared/constants/training.constants.ts)). So the user has to know the rules before the first byte leaves the PC. The ToS of 14 December 2026 forbids **any likeness of a real person, living or dead, famous or private** ([tos.md](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/tos.md)). An older trainer guide still allowed oneself with consent; the ToS makes no such exception, and it wins. That rules out the most common private LoRA. Minors in any sexual context and photorealistic minors are banned too. Users must be 18 or older and hold the rights to their pictures.

What the user gives away deserves a plain sentence. He keeps his rights but grants Civitai a worldwide, irrevocable licence on uploads ([ToS 9.2](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/tos.md)). Sets stay private unless published and are kept 30 days. **Captions are later readable in the finished LoRA's metadata** ([data policy](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/training/data-policy.md)). No call to delete a blob exists. The United Kingdom and Australia are blocked ([UK](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/gb-region-block.md), [Australia](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/au-region-block.md)); whether the training host blocks them as well was not found.

Studio itself is at little risk as long as it only passes the user's own account through. The service is licensed for personal, non-commercial use, and access may not be sold (ToS 6.1, 11.10). Whether the App Developer Terms of November 2026 reach an outside desktop app is unclear ([terms](https://github.com/civitai/civitai/blob/2fe613c/src/static-content/app-developer-terms.md)). That is a reading, not legal advice.

### Publishing is a button that opens the browser

No documented call creates a model page ([Site API](https://developer.civitai.com/site/reference/)). The website has an address that turns one checkpoint into a draft:

`https://civitai.com/models/train/from-orchestrator?workflowId=<id>&epoch=<n>`

With `&target=existing` it becomes a version of a LoRA the user already has. The page **refuses a run without the tag `training`**, one that is not approved, one whose files are gone and an unsupported base. The user must be signed in with the account that paid **[source]** ([from-orchestrator.tsx](https://github.com/civitai/civitai/blob/2fe613c/src/pages/models/train/from-orchestrator.tsx)). Two real runs went through it, both started on Civitai's own app platform **[user]** ([issue 541](https://github.com/civitai/civitai-app-starters/issues/541)).

The website's list of trainings asks for **both tags, `civitai` and `training`**, and reads name, type, picture count and trigger from `metadata` **[source]** ([trainingRows.ts](https://github.com/civitai/civitai/blob/2fe613c/apps/training-studio/src/lib/data/trainingRows.ts)). The docs' examples send only `training`. Send both from the first version on, so that no early run is left out. A run opens at `https://civitai.com/training-studio?run=<id>`. The website later writes `published`, `modelId` and `modelVersionId` into the same `metadata`; Studio may read them but must not overwrite them.

## Contradictions and open questions, with who can settle them

| Question | What is known | What to do until then |
|---|---|---|
| Wan trainable? | [doc] yes, [schema] no | Leave out |
| `resolution` | [doc] examples, [schema] no, [source] dropped | Never send |
| Same blob twice | [doc] no, [source] yes with other `path` | No repeats |
| Blue for mature sets | Three sources, three answers | Let the server answer |
| Upload format | Reference page: multipart; training page and code: raw bytes | Raw bytes |
| Sample price | [doc] extra, [source] same quote for 1, 3, 6 | Show `whatif` |
| Refund after failure, rejection, cancel | Website guide: failure yes; API docs silent | Promise nothing |
| Largest picture, smallest set, runs at once, real rate limit | Not published | Say what the server says |
| Does `whatif` need the right to spend? | Not found | Show the server's reason |
| Quality against local training | Opinions only; several users find AI-Toolkit weaker than Kohya on Illustrious ([one of them](https://civarchive.com/articles/37731/ai-toolkit-for-illustrious-loras-it-just-doesnt-work)) | Claim nothing |

These checks need the owner's account and his yes each time. None needs to happen before the first piece is planned.

| Check | Costs | When |
|---|---|---|
| A. `whatif` with the placeholder, once per base in the first list, also Wan | Nothing, per the docs | Before piece 1 |
| B. Ask Civitai: may a distributed desktop app use the user's own key, and do the App Developer Terms apply? | Nothing; the owner sends it | Before piece 2 reaches a Stable release |
| C. Upload a few harmless pictures of his own, one very large; read `nsfwLevel` and `HEAD` | No price found; files stay 30 days | While building piece 2 |
| D. One real SDXL run with both tags and an `externalId`, then the same request again | About 500 Buzz; must charge once | End of piece 2 |
| E. Does D show in the website's list, and does the publish page take it (stop at the draft)? | Nothing more | Pieces 2 and 6 |
| F. Cancel a run that has started; look at `credit`; do tags and metadata survive the `PUT`? | 400 to 500 Buzz | Piece 2, or leave cancel out |
| G. Blue, then yellow for a mature set | One run | Only if the owner wants it |

Check D cannot be made much cheaper: the SDXL floor is 400 Buzz ([SDXL](https://developer.civitai.com/orchestration/recipes/training-sdxl-sd1.md)). A rejected set should not be provoked on purpose, because it stays on the account's record.

## Seven pieces, each useful on its own

Each piece is one issue and one PR. Pieces 1 to 3 are the milestone's core; after them a user can train at Civitai and have the LoRAs in his library.

| # | What the user gets | What it holds | Done when |
|---|---|---|---|
| 1 | **"What would it cost at Civitai?"** on the Train step: base, steps and checkpoints with a live price | The client's price call, the table of bases, the website's settings, checks of the set (count, types, caption length, tags or sentences), "each picture is seen about N times" | A price shows for every offered base and no picture was sent |
| 2 | **"Train at Civitai…"**: start a run and see how it goes | Rules and consent, upload with progress and ratings, choice of Buzz, final price, the safe start, record on disk, all states with review, both tags, "Open on Civitai" | Closing Studio at any moment neither loses nor doubles a run |
| 3 | **The LoRAs come home** | Every checkpoint through the download queue, then into a LoRA folder and the library like a local training's; a warning before the 30 days end | The LoRA Viewer shows the run as one card with a version per checkpoint |
| 4 | **See it learn** | Live steps and time left, test pictures as the existing table of steps and prompts | Test pictures stay after the run has expired at Civitai |
| 5 | **Seen on every page** | Cloud runs in the footer's training cell, slow looks in the background, ends and reviews announced | A finished run is noticed on any page, also after a restart |
| 6 | **"Publish on Civitai…"** and "Train further" | The publish address per checkpoint; a new run with `continueFrom` and its own price | A draft opens with the chosen checkpoint |
| 7 | **"Sign in with Civitai"** | OAuth with PKCE, fixed port, locked token renewal, spending cap | Training works without a pasted key |

Piece 2 is the largest and cannot be split further: a paid start without recovery or review state would be unsafe to hand out. It stays usable before piece 3, because the website offers the downloads. **Piece 7 moves up to right after piece 2 if Civitai answers check B with "OAuth only".** Cancel belongs to piece 2 only when check F is done; until then the website's page is the way.

Five decisions for the plans **[proposal]**:

- **Own record for cloud runs.** Studio's file of local trainings holds AI-Toolkit job ids, and an older Studio would ask AI-Toolkit for them. Keep paid runs app-wide, with a pointer to the dataset version, so that deleting a dataset loses no paid run.
- **All calls live in the Civitai project**, with an HTTP client of their own beside the paced one.
- **SFW mode applies.** A run of an NSFW version follows its version, and pictures that Civitai rated `r` or higher count as NSFW.
- **The log gets no key, no signed address and no caption** in its messages.
- **No layer for other providers yet.** fal.ai and rented machines share the five steps of price, upload, start, state and file, but not Buzz, review or checkpoints.

Left out on purpose: Kohya (documented only by its schema, and the website carries a switchable warning that it fails more often), video and audio, edit LoRAs, custom base checkpoints, and publishing through Civitai's internal calls.

## Conclusion

The API itself is the easy part: eight requests, one JSON body, no server. What makes this feature different from everything Studio does today is that a click spends money on a machine nobody here controls, for a result that arrives minutes or days later and vanishes after a month. So the quality of the feature lies in the record on disk, in the words for "waiting for review" and "not reachable", and in never guessing a price or a refund.

The first piece tests the bet cheaply. It spends nothing, uploads nothing and proves the client, the key and the table of bases against the real server. If Civitai changes its contract again, as it did several times in 2026, a price preview is also the first place where Studio will notice.

## As built

### The price (#182, 2027-01-02)

Plan: `docs/superpowers/plans/2027-01-02-civitai-training-price.md`. Built as the mock-up shows its first two pages, the key and the price; the other pages are #183.

What differs from the mock-up, or was decided while building:

- **The reason why there is no price stands right under it**, where the mock-up has its last line. At 1,000 × 650 with the balance not told it was out of view at the end of the panel. It has two lines; a longer one scrolls, and the tooltip has all of it.
- **The saved LoRAs are each base model's own until the user types a number** (10 in the SDXL family, 5 for FLUX.1 dev), so that choosing a model costs what the list said. A typed number holds for all. Learning rate, size and pictures at once go back to the model's own with every choice.
- **"Next: what is sent" is off for now**, and a line under the steps says that Studio cannot start a training yet, with a link to Civitai's trainer.
- **Green Buzz is off for a version that is marked NSFW**, with the reason in its line.
- **"Write them as tags…"** goes to the Captions step and opens "Write captions…" for all pictures with tags chosen. Without an engine it says where the step leads on.
- "Too many requests" is waited for up to 30 seconds and tried three times; a longer wait is said at once, with "Try again". The wait holds for all prices.
- When the window comes back to the front, the balance and the chosen model's price are asked for anew: the user may have got Buzz in the browser. So are the prices of the list that failed or are older than a minute.

**Not tried: the real server.** Everything was built and looked at with a made-up Civitai. Whether every base model of the list gets a price is open until the owner says yes to these requests with his key. They are free by Civitai's own pages:

- one `GET https://civitai.com/api/trpc/buzz.getBuzzAccount` (tried once on 2027-01-02, it works);
- nine `POST https://orchestration.civitai.com/v2/consumer/workflows?whatif=true`, one for each base model, with blue Buzz. Only when the balance is not told come two more for the chosen model, with green and yellow.

The body, here for Illustrious with the settings it starts with and a set of 57 pictures; the others differ in `ecosystem`, `model`, `modelVariant` and the numbers:

```json
{
  "steps": [{
    "$type": "training", "priority": "normal",
    "input": {
      "engine": "ai-toolkit", "ecosystem": "sdxl", "model": "urn:air:sdxl:checkpoint:civitai:795765@889818",
      "trainingData": { "type": "zip", "sourceUrl": "https://fake", "count": 57 },
      "samples": { "prompts": ["sample prompt", "sample prompt"] },
      "steps": 2000, "epochs": 10, "batchSize": 4, "lr": 0.0005, "textEncoderLr": 0.00005, "trainTextEncoder": true,
      "lrScheduler": "cosine", "optimizerType": "adafactor", "networkDim": 32, "networkAlpha": 32, "noiseOffset": 0.1
    }
  }],
  "currencies": ["blue"],
  "upgradeMode": "manual"
}
```
