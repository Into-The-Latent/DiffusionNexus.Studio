# Image Comparer: design

Date: 2026-12-27. Status: approved by the owner on 2026-12-27, after trying the sample. One issue, one PR.

The owner's order: "implement the Image Comparer with all the features the original Diffusion Nexus had, but make it better in terms of
usability." What is his is marked "owner"; every other decision is Claude's call and can be overruled.

## Intent

The owner compares **upscales and edits with their originals**: single pictures, and pictures from one or several datasets (owner). The old
app makes him pick both pictures by hand each time. Studio finds the pairs by file name, and he steps through them.

## Goals

- From a dataset with two versions to the first pair on screen: one choice. From there each next pair is one key.
- Everything the old comparer could do is here, or under "Left out" with its reason.
- Its faults are gone (table below).
- A **Clear** button that empties the comparer (owner).
- Pictures can be pulled in **from any folder** (owner).
- The Gallery and the datasets can send pictures here.

## Non-goals

- Videos, a "difference" picture, more than two pictures at once, saving a comparison as a picture, rating or deleting from this page.
- "Generate and Compare" of the old Image Editor, and the before/after panels of Batch Upscale, Workflows and the dataset fixers. They come with
  those pages and then use the same stage component. Nothing is built for the Image Editor (owner, 2026-12-12).

## Anti-goals

- A pair that Studio guessed and presents as certain: both names are always on screen.
- A picture hidden or left out without the page saying how many.
- An NSFW picture in SFW mode that Studio knows to be NSFW.
- A second search box, a second NSFW switch, anything that opens because the mouse passes over it.
- Changing, moving or deleting any file.

## Approaches

| | What it is | Trade-off |
|---|---|---|
| **A. Pairs** (owner's choice, 2026-12-27) | Two sources, Before and After; Studio matches the names; the strip shows pairs | Needs matching rules, and a way to correct a wrong match |
| B. Two free sides | The old layout without its faults | Least work, but 100 upscales are 200 choices |
| C. One picture and all its versions | The original with every edit and upscale in a row | Best for many edits of one picture; most work; weak for two unrelated folders |

Ruled out: a compare mode inside the image viewer. The viewer knows one list and cannot compare two datasets.

## What you see

A clickable sample with made-up pictures is in `.superpowers/brainstorm/image-comparer/index.html` (not in git).

```
Image Comparer  [Slider | Side by side]  48 pairs                    (SFW) [Search…]
Before [Portraits v] [V1 · 48 v] [Folder…]  [Swap]  After [Portraits v] [V2 · 50 v] [Folder…]      [Clear]
+--------------------------------------------------------------------------------+
| Before · Portraits V1            |                       After · Portraits V2  |
| img_012.png                     <|>                              img_012.png   |
| 1024 x 1024                      |                               2048 x 2048   |
+--------------------------------------------------------------------------------+
[<] Pair 12 of 48 [>]        [Fit | Fill | 1:1]  50 %  [Reset]        [Pairs 48 | All pictures · 2 unpaired]
[010|010] [011|011] [[012|012]] [013|013] [014|014] …
```

### Sources

- Each side has one source: **a dataset version, a folder, or pictures that were sent or dropped.** Datasets are in a dropdown, the version in a
  second one with its number of pictures. "Folder…" opens Windows' folder dialog. Sub-folders are not read, as in the old app.
- **The first choice fills both sides,** so one choice shows pairs. A dataset: After is its newest version, Before the one that was made from, else the one before it. A dataset with one
  version, or a folder: both sides are that one place. After that each side changes alone; another dataset on one side starts with its newest version.
- Choosing another source keeps the picture on screen when the new list has it too (V2 to V3 stays on `img_012`).
- **Dropping from Explorer:** on an empty comparer, what is dropped (files, or one folder) is one set in which pairs are looked for. On a filled one, the
  left half takes it as Before, the right half as After, and each half says so while something is dragged over it.
- A folder without pictures says "No pictures in this folder." and changes nothing. The old app said nothing at all.
- **Clear** empties both sources, the pairs and the stage at once, without a question, because no file is touched. The page then says what can be done.
- Both sources are read again when the window gets the focus back, so a finished upscale appears by itself. The pair on screen stays.
- What is open stays while the user visits other pages. Studio starts with an empty comparer.

### Pairs

The rules are plain C# in Core. A name is compared without its extension and without regard to case.

1. **Two different sources:** the same name is a pair (batch upscale into a new version keeps the name).
2. **A result's name:** `x_upscaled`, `x_edited_001`, `x-upscale2`, `x edited`: a space, `_` or `-`, then `upscale(d)` or `edit(ed)`, and an optional number.
   Endings are taken off one at a time, and the nearest that exists is the partner: `x_edited_001_upscaled` belongs to `x_edited_001`, else to `x`.
   In one and the same source this is the only rule.
3. The direction does not matter: when Before holds the result and After the original, it is the same pair.
4. **A bare number is no pair** (`x_2`, `x (3)`): ComfyUI numbers everything it makes, and unrelated pictures would be matched.
5. One original with several results makes one pair per result. Of `x.png` and `x.jpg` the one with the same extension wins, else the first by name.
6. **Exactly two pictures sent or dropped are always a pair,** whatever their names. By rule 2 if it applies, else the older file is Before.

**By hand.** "All pictures" shows two rows, Before and After, those without a partner first. A click puts a picture on that side. "Add as pair" then keeps the
two in the list, in place of the automatic pair of that After picture, until a source changes. Nothing about it is saved. "Unpaired" counts each picture once, also when both sides are the same place. When a set has no pairs, this
view opens by itself with the first two pictures on the stage, as the old app showed a selection from its gallery.

### The stage

- **Slider** (Before left, After right) or **Side by side**. Fit, Fill and 1:1 work in both; in the old app side by side was one of the fits.
- **Both pictures are drawn in the same size**, so an upscale lies exactly over its original. 1:1 is one pixel of the larger picture per screen pixel. When the
  proportions differ by more than 1 % (a crop, an extended picture), the frame is that of the larger picture, the other one is shown whole and centred in it, and a line says so.
- The mouse wheel zooms at the pointer, from a tenth of Fit to ten times the picture's own pixels, both pictures together. The number shown is of the larger picture's pixels.
- Dragging moves the picture when it is larger than the stage; else it moves the slider. The line itself always moves the slider, and a click puts it there. The
  middle button always moves the picture, as before.
- **Zoom, place and slider stay for the next pair,** so one spot can be checked through a whole batch. **Reset** puts back all three.
- **Swap** makes Before After, sources and labels included.
- Hold Space: both pictures take turns in the same place (Studio's addition; the slider hides small changes under its line).
- The two pictures change together, once both are loaded; the neighbours are loaded ahead. One that cannot be loaded says so (`ViewerWords.CannotBeShown`).
- Keys: ← → previous and next pair, Home / End, + − zoom, 0 reset, X swap, Space.

### Numbers, search, small window

- The header counts the pairs that are shown. A line under the sources appears only when there is something to say: "2 videos left out · 5 pairs hidden by SFW mode · 3 blurred".
- The app's one search box narrows the strip by file name; the pair on screen stays until another is picked.
- At 1,000 × 650 px with the sidebar open nothing overlaps; the sources wrap to a second row and the strip's pictures get lower.

## SFW mode

- **The rules are the ones that exist.** A dataset's pictures follow the mark of their version, and versions that SFW mode hides are not offered but counted. All others
  follow the Gallery's rule: the user's mark, else a rating that counts, else not checked. A file in the folder of an NSFW dataset version is NSFW, however it got here.
- **A pair is judged as one,** because both show the same subject: when one is NSFW, the pair is hidden and counted; when one is blurred, both are, with one button "Show".
  "Show them" in the line does it for all counted pairs. As in the Gallery this is never saved.
- A blurred pair has no zoom. While the library cannot be asked, SFW mode shows no picture that needs its answer, and says why.
- Switching the mode works on what is open: nothing has to be chosen again after the way back to NSFW.

## Sending pictures here

- The Gallery's bar gets "Send To…" with the entry "Comparer", its first real destination. So do the datasets' Images step and the viewer in both.
- **One picture is enough.** The entry needs two today; `Destinations.Comparer` gets a minimum of 1, because the viewer always has exactly one. Studio looks for the partner: for a dataset picture in the version
  its version was made from, else the one before, else the one after; then in the picture's own folder. Which of the two is Before follows from the version or the name. Found: the pair is on screen. Not found: the picture is Before, and the page asks for the other.
  A single picture sent while the page waits like this becomes After.
- Videos in the selection are left out and counted. What is sent replaces what was open.

## The parts

| Where | What |
|---|---|
| `Core/Comparing/PicturePairs.cs` | The matching rules, pure |
| `Core/Comparing/ComparerFolder.cs` | A folder's pictures, by `DatasetFiles`' lists; writes nothing |
| `Electron/Services/Comparing/ComparerSession.cs` | Scoped, one per window: sources, pairs, the pair on screen, pairs by hand, SFW verdicts, `Clear`, `Swap`, `Send` |
| `Electron/Components/Comparing/CompareStage.razor` | The two pictures, slider, zoom and pan. Knows only two pictures, so later pages can use it |
| `Electron/Components/Pages/ImageComparer/` | The page, its sources row and its strip |
| `wwwroot/shell.js` | `compareStage`: the mouse work. No round trip to C# per mouse move |

- Pictures are served by the datasets' media parts as they are (`DatasetMedia`, `DatasetMediaKeys`, `DatasetPreviews`), as for the Gallery.
- The strip is no selectable list: it has one current pair and no selection, like the viewer's previous and next. So it does not use `SelectableGrid`. It draws only tiles near the view and stays
  fluent with 2,000 pairs.
- `SearchKind.Comparer` is new: only this page narrows by it, and it has no group in the list under the box.
- The setting `comparerView` keeps Slider or Side by side, `comparerBar` whether the strip is shown, hides itself or is hidden. Nothing else is saved.
- The log (#99): one Info line per read ("48 pairs, 2 unpaired"), a warning for a folder that cannot be read. Names go into the detail only.
- `Mockups/ImageComparerPage.razor` goes. `MockPagesTests` uses it as its placeholder example and takes another one; `SelectionBarTests` expects a minimum of 2 for the Comparer and changes with it.

## The old comparer, point by point

| Old app | Studio |
|---|---|
| Left and right picture with a slider; Fit, Fill, 1:1 | Yes. In 1:1 an upscale did not lie over its original; now it does |
| Side by side, without any zoom | With zoom and pan, both pictures together |
| Wheel zoom (always to the middle), pan with the middle button only | Zoom at the pointer, pan by dragging as well |
| "Reset" centres the slider and leaves zoom and place as they are | Resets all three |
| "Swap" exchanges the pictures; between two datasets the labels are wrong afterwards | Sources and labels go along |
| Dataset and version per side, "Same / Different datasets" | Two sources; the same one twice is allowed, so the switch goes |
| "Folder" per side | "Folder…" per side, and dropping from Explorer |
| With one dataset both sides start on the same picture | Starts on the first pair |
| Tray that opens under the mouse and makes the picture smaller, "Pin" | A strip that stays, hides itself or is hidden, by one switch. With "Auto-hide" it slides over the picture, which keeps its size |
| Strip with L / R badges; left click = left, right click = right; "Assign on click" without effect on the click | "All pictures": one row per side |
| Search in the tray | The app's one search box |
| Pictures from the gallery, two or more | One or more, and from datasets and the viewer |
| A note with the mouse buttons for three seconds | Tooltips on the buttons; dragging needs no explanation |
| "⋯" button, always off | Left out: it never did anything |

## Tests

- Core: every matching rule as a table of names, both directions, chains of endings, bare numbers, several results, equal names with different extensions; the folder reader on temp folders.
- Session: After filled by itself, the picture kept on a change of source, Clear, Swap, pairs by hand, one or two or many pictures sent, SFW hiding, blur of a pair, a library that does not answer, a reread on focus.
- Page and stage (bunit): what each state shows, the counts agree with the strip, keys, "Send To…" in the Gallery, the datasets and the viewer.
- Mouse work and layout: headless in a real browser at 1,000 × 650 and 1,400 × 860, because bunit sees neither. Then once in the real app with a data folder of its own, on the BenQ monitor.

## Left to the builder

Class and CSS names, how the strip draws only what is near, how the script keeps the zoom between pairs, the exact wording of tooltips.

## As built

Built on 2026-12-27 as designed (#113, plan `docs/superpowers/plans/2026-12-27-image-comparer.md`). What the design left open or what differs:

- **One picture dropped on an empty comparer** is treated like one that was sent: its partner is looked for, and without one it is Before and waits for the other.
- **"Add as pair"** also replaces an earlier pair by hand of the same After picture. "All pictures" stays open after it.
- **A pair that SFW mode hides** leaves the stage at once for the next pair it shows, and comes back with NSFW mode.
- **Clear takes the zoom, the place and the slider back,** like "Reset". Fit, Fill or 1:1 stays as it was chosen.
- **The keys also work after a click on the menu, on the button that folds it and on the mode switch.** These keep the focus, and whoever came back by the menu
  pressed → for nothing (seen in the real window only).
- **Another list in the strip starts at its first tile** or at the pair on the stage, not where the last list was scrolled to.
- A version without pictures stands in its list and cannot be chosen.
- **Swap only turns the pairs.** They are not looked for again, so a pair corrected by hand stays corrected, and the strip keeps its order. "Add as pair" after a swap
  replaces the pair of the result, which is Before then: one result has one original, whichever side it is on.
- **A choice for one side leaves the other side's alone** while both are being read, whichever is there first.
- **The pictures of an NSFW dataset stay NSFW** when the dataset is deleted or renamed while they are open. A dataset that is marked and deleted while the user is on
  another page is not known here: its last pictures are judged like any other file then.
- **Files that are gone or cannot be read** among those dropped or sent are counted on the page, like videos; the Console names them.
- When SFW mode hides every pair but not every picture, the stage leads to "All pictures", and what is clicked there is shown.
- **What lies directly in the folder of an NSFW dataset is NSFW,** also when it is no version of it. NSFW is a dataset whose versions all are: with one that is not, the Gallery's
  rule decides about such files.
- **A single picture that waits keeps its side:** after a swap it is After, and the next one that is sent becomes Before.
- **The strip has a switch** (asked for by the owner after the first try): "Show bar", "Auto-hide", "Hide bar" at the end of the tools row, kept for the next start. Hidden or
  hiding itself, it gives its room to the pictures, and the arrows still go from pair to pair. "Pairs" and "All pictures" bring a hidden one back, because they only say what is
  in it. A sentence that sends the user to it names the way there.
- **Auto-hide:** a narrow edge stays below the tools. The strip slides up when the mouse has been at that edge, or at the window's footer below it, for 0.12 s, and goes 0.4 s after
  the mouse has left it and the tools, which go up with it. It lies over the pictures: they keep their size and place. A mouse that uses the tools, passes by or drags the slider
  opens nothing. Tab reaches the edge and opens it as well, and it goes when the keys go elsewhere. Opened by "Pairs" or "All pictures" it waits 1.5 s for the mouse.

Checked in headless Edge against the running app with made-up pictures, 222 points at 1,000 × 650 and 1,400 × 860: an upscale lies on its original, to within 0.2 px, in Fit, Fill,
1:1 and zoomed; the point under the pointer stays; 11 steps without one empty frame; nothing of a hidden pair after the switch to SFW mode, and no unchecked picture sharp for
one frame; nothing overlaps. A step in a strip of 2,000 pairs took 41 to 81 ms, the check's own wait of up to 50 ms included, with fewer than 60 tiles drawn.
Then once in the real window, on a data folder of its own: menu, dataset, steps, slider, wheel, a dropped folder, two dropped files on the right half, the folder dialog, "Send To…"
from the Gallery.
