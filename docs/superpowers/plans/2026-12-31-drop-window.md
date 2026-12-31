# The window for dropped pictures stays put, shows them, and explains itself (#164)

What the owner found while testing the stable build 0.1.4.986. Decided by the owner on 2026-12-31, unless it says "my call".

## What was wrong and what is decided

1. **The window jumped** when "What is it?" changed from a style to a character: it was centred and as high as its content. The windows "New dataset" (with dropped pictures)
   and "Write captions…" have one size now, whatever is in them; what grows scrolls inside. Every other dialog is as before (my call: nobody had trouble with them, and small questions belong in the middle).
2. **Settings on the left, the pictures on the right,** each one whole (never cropped), so that one sees what goes into the set.
3. **The prompt is on screen:** "What the engine is told", as it is sent, with the word limit. In "Write captions…" the box is as high as its text, and the sentence Studio adds stands below it.
4. **Tooltips** on every field and choice of both windows.
5. **Why the button is off** is said in a warning colour, with what to do ("Every picture has a caption. To write new ones, choose “All pictures” at the top.").
6. **"Datasets" in the sidebar leads back** to the dataset, version and step that were open, when it is clicked on another page. From inside a dataset it leads to the list, as before (my call).
7. **Names:** "Newer models (1024 px)" in the Check step in place of a list of them; "Recaption" in place of "Write again".

## How

- `NewDatasetDialog.Beside` (a fragment that gets whether the set is going to be NSFW) and `DroppedPictures`; `ImportPlan.ReadNew` gives the files as `DatasetMedia`, so `DatasetThumb` draws them.
- `DroppedPictures` draws itself only for other files or when SFW mode begins or ends to hide them: the window around it is drawn with every key.
- **SFW mode** (my call): the pictures are treated as the dataset they go into will be. When it is going to be marked NSFW they are not shown, only counted. Nobody asks the Gallery what it knows of a
  dropped file: a moment later the dataset shows it as well.
- `Dialog.SummaryWarns`. `Sidebar` remembers the last address below `datasets` of its window; nothing is saved.

## Out of scope

- Starting AI-Toolkit from Studio: comes with the registered installations of the Installer Manager, the next step (owner).

## Checks

`dotnet test` for `DropToDatasetTests`, `WriteCaptionsDialogTests`, `ShellTests`, `CaptionBoxTests`, `DatasetImportTests`; both windows in a browser at 1400 × 860 and 1000 × 700: the place of the window
and of "What is it?" is the same for a style and a character.
