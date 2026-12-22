# DiffusionNexus Studio: the download dialog picks its folder with real controls (#71)

Date: 2026-12-22. Status: approved by the owner on 2026-12-22.

## Intent

In the download dialog's block "Goes to", the folder and the sorting are changed through words inside a sentence
("The folder you chose, sorted as set in Settings. Do not sort · Change folder…"). Owner, 2026-12-22: "Clickable texts?
Why not use proper UI elements like a dropdown for the folder selection and a checkbox for the paths."

Browse Civitai's row "Downloads go to" (#63) already has a dropdown and two ticks for the same job. The dialog gets the
same controls, so the app has one way to say where a download goes.

## Approaches

| | The dialog shows | For | Against |
|---|---|---|---|
| **Two ticks** (owner's choice, 2026-12-22) | a dropdown, "Base model folder", "Category folder" | the same controls as Browse Civitai and Settings; the user sees and decides which subfolders are made; no sentence has to explain it | the download code takes one on/off switch today and has to take the two ticks |
| One tick | a dropdown, "Sort into subfolders" | small: the download code stays | a second control for the job the two ticks do; what "sort" means is only visible in the path |

Not considered further: keeping the text buttons and only restyling them (the owner's complaint is the control, not its
colour), and a "Browse…" button beside the dropdown in place of the entry "Another folder…" (the owner chose the
picture with the entry).

## What it does

```
GOES TO
┌──────────────────────────────────────┐
│ D:\Models\Lora                     ▾ │      D:\Models\Lora
└──────────────────────────────────────┘      E:\More\Loras
[x] Base model folder   [x] Category folder   Another folder…

D:\Models\Lora\Anima\Character
```

### LoRAs

- **The dropdown** lists the enabled LoRA folders that have a path, in the order of Settings, each once. When the
  dialog's folder is none of them (it opened beside a version the user has, or a folder was picked by hand), that folder
  is one more entry after them. The last entry is always "Another folder…".
  - It shows the folder the files go to: the one of Settings (`DownloadFolders.ForLoras`) until the user chooses.
  - "Another folder…" opens the Windows folder picker, as "Change folder…" → "Another folder…" does today. A picker
    that is closed without a choice puts the dropdown back on the folder it showed.
  - A picked folder that is one of the listed folders selects that entry; no second entry is made for it.
- **Two ticks**, "Base model folder" and "Category folder", with the wording and tooltips of Browse Civitai's row.
  - They start as Settings has them (`loraSortByBaseModel`, `loraSortByCategory`). Opened beside a version the user has
    (the LoRA Viewer, `DownloadAsk.Folder`), both start off, as "not sorted" does today.
  - They hold for whatever folder the dropdown shows, also one picked by hand.
  - **They count for this download only.** The dialog writes nothing to Settings, as today. (Browse Civitai's row is
    the place that changes Settings from a page.)
- **The path** stays under the controls: the folder, and the part the ticks add in the accent colour. For several LoRAs
  it shows "base model" and "category" as words, as today, each only while its tick is on.
- **Sentences:** "Your LoRA folder for downloads, sorted as set in Settings." and "The folder you chose, sorted as set
  in Settings." go: the controls say it. "Beside the version you have." stays as a line under the path while the folder
  is still that one and both ticks are off. The warning "This folder is not one of your LoRA folders, so the LoRA will
  not show in the LoRA Viewer." stays as it is.

### Models (checkpoints, VAEs, …, and a Hugging Face file)

- **The same dropdown**, with the enabled model folders that have a path, the folder picked by hand when there is one,
  and "Another folder…". No ticks: a model is not sorted.
  - A listed model folder means what the model folder of Settings means today: the file goes into the kind's subfolder
    (`checkpoints`, `vae`, …) below it. New: the user can choose another of his model folders in the dialog; today only
    the folder picker is offered.
  - A folder picked by hand is taken as it is, as today (#46). One that is a listed model folder counts as that entry.
- **The path** stays, with the kind's subfolder in the accent colour. For several models the line "Each kind has its
  own subfolder." stays under it, because the path can only say "kind" there; the other two sentences ("Your folder for
  models. …", "The folder you chose.") go.
- The warning "This folder is inside one of your LoRA folders. …" stays as it is.

### No folder set

"No LoRA folder is set." / "No model folder is set." stay, followed by two normal buttons, "Open Settings" and
"Choose a folder…", in place of the two text buttons. After a folder was chosen the block is the one above.

### Look

The dropdown has the look of the dialog's own "Kind" select, which sits right above it (corrected while planning: Browse
Civitai's look would have put two kinds of dropdown into one dialog). It takes the block's width, cuts a long path with an
ellipsis and holds the whole path in its tooltip. The two ticks are laid out as in Browse Civitai's row, and the two buttons
without a folder have the look of the dialog's plain buttons. The block contains no `text-button` any more.

## How it is built (my calls)

- **The download code takes the choice as one value.** `ICivitaiOffers.RequestsAsync` and `TargetDirectoryAsync` take
  `string? folder, bool sort` today, and `IHuggingFaceOffers.RequestAsync` a `string? folder`. They get one value in
  their place that says one of three things: "as Settings say" (what `null, true` is today), "this folder as it is"
  (`folder, false`), or "below this folder: for a LoRA these two ticks, for a model its kind's subfolder" (new). Every
  caller outside the dialog (Browse Civitai, the LoRA Viewer's versions, the two recipe pages, the waitlist) passes the
  value that means what it passes today; none of them changes what it does.
- **The dialog keeps its own component.** It does not use `BrowseTarget`, which reads and saves Settings. It shares
  the rule for a `select` whose options change (a new element whenever its options change, #63 review round 1), and every
  return from the folder picker makes a new one too, which puts the dropdown back after a closed picker.
- The home-made list (`.dl-folders`) and its state go.

## Checks

- bunit tests of the dialog for: the entries of the dropdown on both sides; the extra entry for a "beside" folder and a
  picked one; the ticks' start values (Settings; both off beside a version); the path for each combination of ticks;
  a closed folder picker; a listed model folder giving the kind's subfolder; no `text-button` inside `.dest`.
- Tests of the offers for the three meanings of the new value, LoRA and model.
- The existing tests that click "Do not sort" / "Change folder…" are rewritten onto the controls; no behaviour they
  check is dropped.
- On screen (BenQ, own data folder): the dialog from Browse Civitai (LoRA, model, several), from the LoRA Viewer
  (beside a version) and from a Hugging Face link; a path long enough to be cut.

## Not part of this

- "Open on Civitai" and "Open on Hugging Face" in the dialog: they open a web page and stay as they are.
- Text buttons on other pages and in the Downloads panel.
- Browse Civitai's row and the Settings page.
- Saving the dialog's choice as the new default.

## As built

- The one value is `TargetChoice` (`AsSet`, `Exactly`, `Below`), in `DiffusionNexus.Studio.Downloads`.
- "Beside the version you have." comes back when the user returns to that folder with both ticks off while it is still an
  entry; once another folder was chosen, the beside folder is no entry any more ("Another folder…" finds it again).
- Seen in a headless browser, not in a window: a LoRA, several LoRAs, a model, several models, a Hugging Face file, a long
  path, a closed folder picker and no folder at all. The dialog beside a version (from the LoRA Viewer) and a folder really
  picked are covered by bunit tests only.
- The dropdown is a new element whenever it is drawn anew: after "Another folder…", and when a choice drops the extra
  entry. The old element took the keyboard focus with it, so Esc closed the dialog only after a click or Tab into it. The
  new dropdown is given the focus (review round 1).
