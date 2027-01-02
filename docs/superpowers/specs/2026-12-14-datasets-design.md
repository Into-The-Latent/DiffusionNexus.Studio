# DiffusionNexus Studio: real dataset management

Date: 2026-12-14. Status: approved by the owner on 2026-12-14.

## Intent

Studio's Datasets pages are a mockup with sample data. The owner wants "the same feature-rich dataset management
from the old DiffusionNexus app, with versioning, upvote, downvote, but not with the image edit, captioning, batch
crop scale, batch upscale. At least not for now."

That is the old app's **Dataset Management tab**, without the four other tabs of the LoRA Dataset Helper. When this
is done, everyday dataset work (collect, sort, version, caption by hand, export) no longer needs the old app.

The owner picked the look from a clickable mockup made from real datasets: "Layout A is great" (2026-12-14). The
mockup is git-ignored; this document is the authority.

## Three issues, three PRs

The old tab has three parts. Each is an issue and a PR of its own that can be judged on screen.

1. **Datasets and pictures: this document.**
2. Training runs: checkpoints, notes, presentation pictures, their export. They go into the Train step.
3. Dataset quality: the picture and caption checks with their score, in the side panel.

## Goals

- The real datasets show up in Studio without an import, with the same versions, captions and ratings as in the old app.
- Everything listed under "What the user can do" works on the real folders.
- The old app can go on working with the same folders. Nothing Studio writes breaks it or is lost on it.
- No dataset work in Studio destroys a file: what is deleted or replaced can be brought back from the Recycle Bin.

## Non-goals (this PR)

- Image Editor (owner: hands off until told otherwise), auto-captioning, batch crop / scale, batch upscale.
- Training runs and quality checks (PR 2 and PR 3). Studio shows how many training runs a version has, and no more.
- "Send To…" on dataset pictures. Every destination is a module that does not exist yet, so the menu would be empty
  promises. It comes back with the first real destination.
- Adding pictures from the Gallery: the Gallery is still a mockup.
- Editing the list of categories. Studio uses the imported ones (or Character, Style, Concept).
- Moving or renaming datasets, and reordering pictures. The old app has neither.

## Anti-goals (a failure even if it technically works)

- **A lost caption, rating or picture.** Text that could not be saved stays on screen and says so.
- **"Moved to the Recycle Bin" when the file is gone for good.**
- **A number that does not agree** with the list it describes, or with the same number elsewhere on the page.
- **A setting the old app wrote and Studio drops**, for example the training runs in a dataset's settings file.
- A second search box, a second SFW switch, or selection clicks handled outside the shared grid.

## Approaches

| | How it works | For | Against |
|---|---|---|---|
| **A. The folders are the data** (picked) | Studio reads and writes the dataset folders directly, in the old app's format | no import, both apps agree at any time, nothing to get out of step | the folders are read on every visit (all 42 versions on the owner's PC: about 300 ms) |
| B. An index in Studio's database | like the LoRA library | fast with thousands of datasets | goes stale whenever the old app or Explorer changes a file; two places to keep in step |
| C. A new format of Studio's own | import once, then Studio's | free of old limits | locks the old app out; the existing datasets would exist twice |

The picture screen had two candidates. The owner picked **the Studio layout** (many small pictures, captions in their own step)
over the old app's cards (picture, buttons and caption together, about six per screen).

## What the user can do

### The overview (`/datasets`)

- Datasets in groups by category, in the category order; a dataset without a known category is under "Uncategorized".
- A card shows the first picture of the newest visible version, the name, that version's description, how many
  pictures, videos and captions, a badge with the number of versions, and one with the number of training runs.
  The numbers cover the visible versions; hidden ones are named ("1 version hidden").
- **Flatten versions:** one card per version. The switch saves itself, like the LoRA Viewer's sort order.
- **Type filter:** All types, Image, Video, Instruction. Not saved.
- **Search:** the header's one box. It matches the dataset's name and the descriptions of its visible versions, with the
  same rule in the box's list and on the page.
- **+ New dataset:** name, category, type, NSFW. It is created with an empty V1 and opened.
- **Card menu (⋯):** Open folder, Delete….
- **SFW mode** hides NSFW versions and datasets that have no other version, and says how many.

### One dataset (`/datasets/{name}?v=2&step=images|captions|train`)

- The header: `Datasets › name`, the version menu, the steps Images / Captions / Train.
- **The version menu** lists the visible versions, newest first, each with its counts and its description or, without
  one, the version it was made from. Below: New version…, Mark / Unmark as NSFW, Delete V2….
- **The side panel** (Images and Captions steps):
  - the version's counts: pictures, videos, how many have no caption;
  - Ready, Trash and Not rated with their counts, each with a Select button (Images step only);
  - the version's description, the dataset's category and type. Each saves when the field is left or changed;
  - Open folder.

**Images step**

- Small square tiles on the shared grid. A tile shows a thumb when it is rated, "no caption" when it has none, and
  fades when it is Trash.
- Pointing at a tile shows 👍, 👎 and ⋯ (Open in the viewer, Replace picture…, Show in Explorer, Delete…). A click on the
  thumb that is already set clears the rating.
- The bar above rates, clears and deletes the selection. Keys 1, 2, 3 do the same as in the viewer, Delete deletes.
- Double-click opens the shared image viewer, with caption, rating and delete.

**Captions step**

- One row per picture: the picture, its name, its caption in a text box, Undo and Redo.
- **A caption is saved when its box is left.** There is no Save button. The row says "Saved", or why it could not be saved.

**Train step**

- The version's counts, and **Export for training…**.
- The number of training runs, with the note that they come in the next PR.

### Adding pictures

- By dropping files, folders or ZIP files anywhere on the Images step, or with "Choose files…" / "Choose folder…" from the
  Add tile. The originals stay where they are.
- A folder gives the files directly inside it, not those of its subfolders (as the old app).
- Caption files (`.txt`) come along with the picture of the same name. One that belongs to no picture in the version
  or in the batch is left out, and the result says how many were.
- **A name that is already there** brings up the comparison: both pictures side by side, and Override, Rename the new one or
  Ignore, per picture or for all. A picture and its caption are always decided together.

### New version

- Start empty, or copy from any visible version. For a copy: which ratings (Ready, Not rated, Trash), and what to take
  along: pictures, videos (offered when the version has some), captions, ratings. The dialog shows how many that is.
- The new version gets the next number after the highest one, also counting hidden ones.
- It is NSFW when the version it was made from is.

### Marking a version as NSFW

- In SFW mode the open version is then hidden, so the page moves to the newest visible version and says so. Switching to
  NSFW goes back to it. A dataset without a visible version shows "This dataset is hidden by SFW mode", without its name.
  These are the mockup page's rules, kept as they are.

### Delete

- **One or more pictures**, with their captions and ratings.
- **Versions:** a list with check marks. When all versions are ticked, the whole dataset goes.
- In SFW mode the list shows only visible versions and says how many are hidden. Hidden versions are never deleted, so
  the dataset's folder then stays.
- Everything goes to the Recycle Bin, after a confirmation that says what goes.

### Export

- **Into a folder:** a new subfolder `<dataset>_V2` in the folder the user picks (`<dataset>_V2 (2)` when it exists).
- **Into a ZIP file:** the save dialog proposes `<dataset>_V2-2026-12-14.zip`.
- **Into AI-Toolkit:** its `datasets` folder, under a name the user can change (default: the dataset's name). When that
  folder has files, the dialog says how many and offers to keep them (same names are replaced) or to empty it first.
  - The first time, the user picks the AI-Toolkit folder; Studio remembers it and shows it with a "Change…" link.
    Both known layouts work: `datasets` directly inside it, or inside its `AI-Toolkit` subfolder.
  - The folder name follows the same rules as a dataset's name, so it can never point outside `datasets`. "Empty it first"
    uses the Recycle Bin.
- Which ratings go along is chosen as in New version. Each picture goes with its caption.
- At the end Explorer shows the result.

### The dataset folder

- It comes from the import (`datasetStoragePath`). Without one, or when it is not there (a drive that is off), the
  overview says so and offers "Choose folder…".
- Settings gets a real section "Dataset folder" with the path and "Change…".

## How it works on disk

The format is the old app's. Nothing in it changes.

```
<dataset folder>\
  My dataset\
    .dataset\config.json      category, type, descriptions, NSFW marks, branches, training runs
    V1\  picture.png  picture.txt  .ratings.json
         TrainingRuns\…       not touched in this PR
    V2\  …
```

- **Versions** are the folders `V<number>`, in any case. A dataset with pictures directly in its folder and no version folder is
  read as V1; its files move into a real `V1` when a new version is made (as the old app).
- **Pictures:** .png .jpg .jpeg .webp .bmp .gif. **Videos:** .mp4 .mov .webm .avi .mkv .wmv .flv .m4v. The old app's
  `_thumb` pictures and `.thumbnails` folder are never shown as pictures.
- **Captions:** the `.txt` with the picture's name, UTF-8 without a byte order mark. "Has a caption" means the file is there and not
  empty, everywhere a number is shown.
- **`config.json`:**
  - Studio reads the file again right before it writes, changes only its own value and keeps everything else, also
    values it does not know.
  - It never adds a key of its own: the old app rewrites the file from a fixed list and would drop it.
  - It writes a temporary file and moves it into place.
  - A file that cannot be read is never overwritten: the page says so, and what it holds cannot be changed.
  - A category is the number of its place in the list. A number without a category is kept as it is.
  - The old `.dataset.json` is read when there is no `config.json`, and replaced on the first change.
- **Ratings** follow the old app's rules exactly (`ImageRatingStore`, #317 there), because both apps write them:
  - `.ratings.json` per version, with `Approved` and `Rejected`. Once it exists, it alone decides.
  - Without it, the old `.rating` files count. The first change of a rating converts the folder.
  - An unreadable file is not overwritten; a damaged one is set aside as `.ratings.json.bad`.
- **Studio makes no empty `Epochs`, `Notes` or `Presentation` folders.** The old app did on every opening.

### Never half done

- A new version is copied into a temporary folder beside the versions and gets its name when it is complete. So a cancelled or
  failed copy leaves no version behind.
- Adding, copying and exporting show their progress ("12 of 160") and can be cancelled. Files that were already added stay,
  and the result says how many.
- Overriding or replacing a picture first copies the new file beside the old one under a temporary name, then moves the old
  one to the Recycle Bin, then gives the new one its name. When a step fails, the old picture stays. "Replace picture…" keeps the old name, the
  caption and the rating (with the new file's extension). "Override" takes the new caption, if there is one, and clears the rating.
- **A picture and its namesake** (`a.png`, `a.jpg`) share a caption file. It is deleted only with the last of them.
- **Recycle Bin:** through Electron (`Shell.TrashItemAsync`), which refuses a file that the bin cannot take instead of deleting it.
  It answers only yes or no, so on a no the page names both likely reasons: a file that is in use, or a drive without a
  Recycle Bin. What could not be moved stays where it is, and "Delete for good" is offered as a second, separate
  confirmation.

### When something else changes the files

- The list and the open dataset are read again when the page opens and when Studio's window gets the focus back. Selection,
  scroll position and a text being typed stay.
- **A caption file that changed since it was read** is not lost: Studio saves the user's text and puts the other text one
  Undo step back, and the row says so.
- Working on the same dataset in both apps at the same time stays a risk on the old app's side: it holds the settings file in
  memory and can write its older copy back. Studio cannot prevent that. It is written down here and in the PR.

## Building blocks

- **`Core/Datasets/`** (no UI, no EF; tested on temp folders): the reader, the settings file, the ratings, the captions, the import plan
  (conflicts, pairs, renames), the version copy, the export, the name rules, the search rule, and plain records for the pages.
  Writes to one dataset run one after the other.
- **`Electron/Services/Datasets/`:** the one cached list of datasets (the overview and the search both read it; it raises `Changed`), the
  picture endpoint, the small previews, the desktop dialogs.
- **`Electron/Components/Pages/Datasets/`:** the overview, the dataset page and its steps, the dialogs.
- **Shared parts that grow:**
  - `Dialog`: Studio's first modal frame (title, content, a line with the result, buttons, Esc, focus). Every dialog here uses it.
  - `CaptionBox`: text box, Undo, Redo, saved state. The Captions step and the viewer's caption panel both use it.
  - The viewer learns to play a video and gets a Delete button for pictures that can be deleted.
  - `RatingBar` gets the thumbs.
- **The picture endpoint** serves only files Studio has listed, under an opaque key made from the path, the size and the time of the
  last change. A path in a request is never used. A changed file gets a new key, so the browser can cache for good.
- **Small previews** (480 px, WebP) are made on first use and kept in `cache\datasets`. Those not used for 90 days are removed at start.
  They respect a photo's stored rotation. Needs **SkiaSharp**, see below.
- **Videos** show the old app's preview picture when there is one, else their first frame through Chromium, else an icon
  for a type Chromium cannot play. No FFmpeg. Since #93 a picture made by Windows comes before the first frame and the icon.
- **Dropped files:** `shell.js` asks Electron for the path of each dropped file and hands the paths to the page. A file dropped anywhere
  else in Studio is ignored instead of opening in place of the app.
- **The mockup goes:** the dataset pages, their store and their search source in the two `Mockups` folders are deleted.
  Gallery, Image Editor and the others stay as they are.
- Steps and failures of long work (import, copy, export, delete) are logged through `ILogger`.

### A new package: SkiaSharp

The datasets hold pictures of 2 to 3 MB each. Measured on one real version with 50 pictures: 137 MB as they are, 1.2 MB as small
previews, made in one second. Without previews, opening a version of 160 pictures would read and decode about 400 MB.

SkiaSharp 3.119.4 is MIT, published by Microsoft. The parts built into its DLL (Skia, libpng, libjpeg-turbo, libwebp, zlib, FreeType,
Adobe's DNG SDK and others) have their own licences, which allow commercial use when their notices are shipped. Its notices file also names
libmicrohttpd (LGPL), which belongs to Skia's developer tools: the DLL shows no trace of it. The old app uses the same version. It adds about
12 MB to the installed app. The alternative, Electron.NET's own picture functions, goes through Windows' GDI+ and cannot read WebP.

The owner asked for the licence to be open source and free for commercial use (2026-12-14); this is the check.

## Tests and checks

- **Core:** every rule above on temp folders: both dataset layouts, the settings file with unknown keys, a damaged and a locked file,
  the ratings' conversion (with the old app's test cases), shared captions, conflicts and renames, a cancelled copy, a full
  disk in the middle, names that Windows does not allow.
- **Round trip with the old app's rules:** a settings file and a ratings file written by Studio, read with the old app's classes copied into the test.
- **bunit:** the overview (groups, flatten, filter, search, hidden notes), the steps, every dialog's numbers, the SFW switch while a version
  is open, a failed caption save.
- **Real folders, read only:** counts of all datasets compared with an independent count; the folders' file list and times are
  unchanged after browsing.
- **In the real window, on a copy of one dataset in a scratch folder:** drop a file, a folder and a ZIP; rate; caption; new version; delete and bring
  back from the Recycle Bin; all three exports; then open the copy in the old app.
- **First task of the plan:** prove in the real window that a dropped file's path and the Recycle Bin work through Electron. If either does
  not, the plan changes before anything is built on it.

## Delivery

One issue ("Datasets: real datasets, versions, ratings, captions and export"), one branch, one PR into `main`, up to three review
rounds before asking for the merge. The licence inventory is regenerated with the new package.

## My calls (the owner may overrule any of them)

- Names are checked when a dataset is made: 2 characters or more, nothing Windows forbids, no duplicate. The two-character rule is the old app's.
- "Copied from" is remembered as the version a copy was really taken from. The old app noted the open version, even when another one was copied.
- The captions' Undo lasts as long as the page is open.
- Saving an empty caption writes an empty file, as the old app does.
- A picture restored from the Recycle Bin comes back without its rating.

## As built

What differs from the text above, or was settled while building (2026-12-14):

- **A settings file that cannot be read** makes its versions count as NSFW: the marks may be in it, and SFW mode must not show
  them. The pictures can still be rated and captioned.
- **Captions dropped from another folder** find their picture when only one in the batch has their name.
- **A caption on its own** for a picture that has one shows both texts and two choices: take the new one, keep the old one.
- **ZIP files** are unpacked folder by folder, not flattened as in the old app: a picture can never get the caption of another
  folder's picture.
- **A picture file that is cut off** shows the part that is there. One that is no picture says "No preview".
- **A caption typed while the window closes**, or before the page is loaded again, is saved: the script leaves the box and holds the
  page for 0.3 s. Found missing in the real window.
- **An old dataset without version folders** takes its training runs along into `V1` when it gets a second version. The old app
  leaves them behind.
- **In AI-Toolkit**, "keep" also removes the caption of a picture that is replaced by one without a caption.
- **`DIFFUSIONNEXUS_STUDIO_DATA`** gives a test run of the app its own data folder.
- The import section in Settings no longer lists the dataset folder: it has its own section now.
- **A version in the Recycle Bin keeps its entries** in `config.json`, so a restored one has its NSFW mark, description and runs
  again. Deleting for good forgets them.
- **A deletion can be stopped** between two items. The notice then says what went, and tells the Recycle Bin and "for good" apart.
- **Ratings that cannot be read** at the moment stay on the screen as they were, with the reason above them.
- **Captions in UTF-16 or the old Windows code page** are read as what they are; a save writes UTF-8.
- **An AI-Toolkit export onto the dataset itself**, a folder above or inside it, or another dataset with versions is refused in the
  dialog. The copies are made beside the target first, so a cancelled export leaves what was there.
- **Deleting for good** takes all of a version or nothing: a file in use stops it before the first file goes.
- **When the folder goes away** while a caption is not saved, the page stays and says so. Without such a text it closes as before.
  Switching to SFW mode hides an NSFW version all the same.
- **An old dataset that got version folders meanwhile** (by the old app) is not changed through its old place: the action is refused.
- **A dataset whose folder cannot be read** counts as NSFW when its settings mark any version, or cannot be read either.
- **ZIP files and sticks from a Mac:** `__MACOSX` and `._` files are left out without a word.

Known and left as it is:

- A version number is used again after its version went to the Recycle Bin, as in the old app. Restoring the old one then makes
  Explorer ask whether to merge the two folders.
- Pictures that lie beside the version folders belong to no version and are not shown, as in the old app.
- Files dropped while others are still being added are not taken.

Checked on the owner's folders, read only: 22 datasets, 42 versions, 1,951 pictures and 3 videos, the same as an independent count;
none of 4,753 files and folders changed. The list takes 20 ms, the biggest version (160 pictures) opens in under a second, and its
first previews take another 0.7 s.

## As built: pictures dropped on the overview (issue 157)

The whole Datasets page takes files, folders and ZIP files. "New dataset" opens with the name of the one folder or ZIP file, says how many pictures, videos and captions are there and what is left out, and offers to write the missing captions like last time (with everything that decides how) and to check the set after that. While captions are missing, neither is done unasked (issue 172): "Also create captions" is off at every drop, and the check's tick comes with it. Without an engine that can write, one
sentence stands there instead, and the page opens at the Images step. "Create" makes the dataset, adds the files and opens it; the captions and the check are begun there, by the same ways as their buttons.

Without a picture or a video nothing can be created, and it says why; sub-folders are counted and not looked into. A folder of a version that is marked NSFW makes an NSFW set. When every picture has a caption, only the check is offered; it is ticked then, and the page opens there.

Known and left as it is:

- When the user leaves the new dataset while the captions are written, they go on, and the check begins when he is back.
- When the page is left while the files are being added, that stops. What has arrived stays, nothing more is begun, and the set says so when it is opened.
- A second set that is dropped while the captions of the first are written gets none: there is one run at a time, and the dialog says so.
- A ZIP file is unpacked as soon as it is dropped, to say what is in it.
- A name that is proposed is only free among the datasets the list knows. "Create" looks once more and says so.
