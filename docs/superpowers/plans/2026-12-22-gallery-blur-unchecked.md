# Gallery in SFW mode: pictures nobody has checked are blurred (#89) — implementation plan

Issue: Into-The-Latent/DiffusionNexus.Studio #89, milestone "Gallery".
Branch: `feature/89-gallery-blur-unchecked`, on top of `feature/78-gallery-generation-data` (or of `main` once #78 is merged).
Read first: `CLAUDE.md` (the content mode, the Gallery, the image viewer, "Browse Civitai" and "Recipes" for how they blur),
the milestone design `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md` ("As built" of #75 and #78), and the issue.

## What the owner decided (2026-12-22, his words)

"In SFW Mode blurr unrated Images with the options to unblur and a hint why they are blurred."

Everything below that goes beyond this sentence is the plan's call, and is listed as such in the issue.

## What the user gets

- In SFW mode a picture or video that nobody has checked for NSFW is blurred in the Gallery, with the words "Not checked" on it.
- A button "Show" on the tile unblurs that one. A button beside the line that counts the unchecked files unblurs all, and
  blurs them again.
- The viewer blurs it too, says why, and has a button "Show picture" ("Show video"). While it is blurred the viewer shows
  nothing of how it was made, the picture cannot be zoomed, and a video does not play.
- Marking it Safe ends the blur for good. Marking it NSFW hides it in SFW mode, as today.
- NSFW mode blurs nothing.

## What is there already

- **"Not checked" is #75's:** `GalleryVerdictSource.NotChecked` in `GalleryItem.Verdict`, decided by the session (`Judge`); the
  page's line `ga-unchecked` ("1,400 pictures and 2 videos are not checked for NSFW.") with `GalleryView.PicturesNotChecked` /
  `VideosNotChecked`. While the library is not known, SFW mode shows nothing at all, so nothing is blurred then.
- **Blurring is done twice already, by CSS, and never taken away by a hover:** `.bc-blur` (Browse Civitai, #63) and `.rc-blur`
  (Recipes, #66) in `app.css`: the picture enlarged so the blur has no soft edge, its box clips it. Recipes also keep a prompt
  closed until "Show the prompt". Follow these; share nothing by force.
- **Flags on the item set by the session, drawn by the tile:** `GalleryItem.Favorite` / `SetFavorite` (#77) and the tile's
  `ShouldRender`; a click inside a tile through `TileTool`; the star's button with `aria-label`.
- **The viewer asks, the page does:** `ViewerSession.RequestMark` / `RequestFavorite`, `ViewerLink`, the 0.4 s rule.
- **The viewer's side panels** come from what an item implements; the generation data (#78) is read by
  `GallerySession.LoadGenerationAsync` when `GalleryPage.PrepareAroundAsync` asks.

## Decisions (all decided; do not reopen)

1. **Who is blurred:** an item whose verdict is `NotChecked`, while the content mode is SFW, the library is known, and the
   user has not unblurred it. The session decides and sets `GalleryItem.IsBlurred` (read by any thread, set by the session
   alone, as the favorite flag). The one constant `GalleryNsfwRules.UncheckedIsNsfw` stays `false`: such a picture is shown,
   selected and counted as before; only how it is drawn changes.
2. **Unblurring is this window's, for this session, and not saved.** `GallerySession` keeps the files the user chose to see, each as
   the file it was (path, size and last-write time): another file under the same path is blurred. A file that leaves the list, or
   is marked NSFW, is forgotten. `Unblur(IReadOnlyList<GalleryItem>)` and `BlurAgain(IReadOnlyList<GalleryItem>)` are about the
   files they are given; **there is no "all"** (changed in review round 1: "Show them" under a search also showed everything the
   search hid, and everything that came later). They change flags and raise `Changed`; **they arrange nothing** (the test counter
   `Arrangements` stays), and they never touch the library. A switch to NSFW mode and back keeps what was unblurred. A restart
   blurs again.
3. **A mark ends it by itself:** Safe makes the verdict a mark (not blurred), NSFW hides the file in SFW mode. No code beyond
   decision 1.
4. **The tile** (`GalleryTile.razor`): a blurred tile draws its preview with a class `ga-blur` (CSS as `.bc-blur`; strong enough
   at every tile size from 120 to 360 px: scale the blur with the tile, and check it on the screenshots), the words
   "Not checked" on it, and a real `<button type="button" class="ga-show">Show</button>` inside `TileTool`, with
   `aria-label` "Show {file name}" and the title "Blurred in SFW mode: nobody has checked this picture for NSFW yet.". The file
   name on hover stays. The star stays. A blurred video tile shows no moving picture and starts no playback. `ShouldRender`
   looks at the flag.
5. **The line on the page** (`ga-unchecked`), in SFW mode only:
   - all of them are blurred: "{n pictures and m videos} are not checked for NSFW, so SFW mode blurs them." + button
     `ga-unblur-all` "Show them";
   - b of them are: "{…} are not checked for NSFW. SFW mode blurs {b} of them." + "Show them" (review round 1);
   - none is: "{…} are not checked for NSFW. You chose to see them." + button `ga-blur-again` "Blur them again";
   - the button is about the files the line counts, those that are shown, and no others (review round 1);
   - in NSFW mode the sentence and the page are as today.
   The numbers are the ones the line has today. Real buttons, no words that are links.
6. **The viewer** (one viewer for all modules, so through an optional interface, as every panel):
   - `IBlurredItem { bool IsBlurred { get; } }` in `Services/Viewer/ViewerItems.cs`; `GalleryItem` implements it.
   - `ImageViewer.razor`: a blurred picture is drawn with a class `viewer-blur` (CSS as `.rc-blur`, clipped by the stage), over
     it the sentence "Blurred in SFW mode: nobody has checked this picture for NSFW yet." and a button `viewer-show`
     "Show picture" ("Show video" for a video). A blurred video renders **no** `<video>` element. While blurred, zoom is off
     (+, -, 0, Ctrl+wheel and the double-click do nothing; a new picture starts at Fit as always).
   - The button asks: `ViewerSession.RequestUnblur(IViewerItem item)` raises `UnblurRequested`; `ViewerLink` passes it on; the
     page calls `Session.Unblur([item])`. It is under the same 0.4 s rule as the mark and the star (one private check).
   - `ContentPanel` stays as it is: it says "Not checked" and offers Safe / NSFW, also for a blurred picture.
   - `GenerationPanel`: for a blurred picture the viewer draws, in its place, the heading "Generation data" and the sentence
     "Hidden while the picture is blurred." The page does not read the generation data of a blurred picture
     (`PrepareAroundAsync` skips it) and reads it when the picture is unblurred. Data that was read before (the picture was
     looked at in NSFW mode) is kept on the item and simply not drawn.
   - Docked and undocked: both draw from the item's flag; the `Viewed` record on the page holds it, so the viewer follows.
7. **Nothing else reveals a blurred picture:** no bigger preview on hover, no tags (a file without a rating has none), no
   generation data, no title change. Its file name is shown, as for every shown file.
8. **Selection, favorites, filters, counts, search:** unchanged. A blurred picture is a shown picture.
9. **A picture's address is for the file as it was listed** (review round 1). `DatasetMediaEndpoint` answers "not found" when the file on
   the disk no longer has the size and time the address was made for, for the small picture too, in every module. Otherwise a safe
   picture that is saved over shows the new one sharp under the old one's rating until the next look at the folders. The same check
   holds for the generation data and the size in the viewer's panel: of another file nothing is taken, and a look at the folders
   begins by itself (after review round 1).

## Tasks

Each task: `dotnet build DiffusionNexus.Studio.slnx` (0 warnings, 0 errors), the tests named, commit, push.

### Task 1: the session and the item

- Decisions 1 to 3: `GalleryItem.cs`, `GallerySession.cs`.
- Tests in `GallerySessionTests`: who is blurred in each combination of mode, verdict source and library state; unblur one,
  unblur all, blur again; a mark Safe and a mark NSFW; NSFW mode and back keeps what was unblurred; a new session blurs
  again; a file that changed on disk and lost its rating becomes blurred; nothing is arranged and the library is not asked by
  unblurring; another window's session is not unblurred.
- Check: `dotnet test tests/DiffusionNexus.Studio.Electron.Tests --no-build --filter "FullyQualifiedName~GallerySession"` green.

### Task 2: the tile and the page

- Decisions 4, 5, 7: `GalleryTile.razor`, `GalleryPage.razor`, `app.css` (the page's own block).
- Tests in `GalleryPageTests`: a blurred tile has the class, the words and the button, and a click on "Show" unblurs that tile
  only and neither selects nor opens it; the line's three states with their buttons and exact numbers; NSFW mode shows neither
  class nor button; the windowed grid still draws only near blocks; a tile that is not blurred renders as before (compare the
  markup of a checked picture with `main`'s test expectations).
- Check: the Gallery tests of the Electron project green.

### Task 3: the viewer

- Decision 6: `ViewerItems.cs`, `ViewerSession.cs`, `ViewerLink.cs`, `ImageViewer.razor`, `GalleryPage.razor`
  (`Viewed`, `PrepareAroundAsync`, the request), `app.css`.
- Tests: `ImageViewerTests` (a blurred picture: class, sentence, button, no zoom by key, wheel or double-click; a blurred
  video: no `<video>` element; the generation panel's sentence in place of the data, also when data is there; an item that
  does not implement the interface is drawn as before), `ViewerSessionTests` (the request and the 0.4 s rule),
  `GalleryPageTests` (the button unblurs the open picture, the panel then shows its data, read only then; a step to the next
  blurred picture is blurred again; marking Safe unblurs and keeps the picture open; marking NSFW moves on).
- Check: all tests of the solution green.

### Task 4: headless check, documents

- The recipe of #74 to #78 (read `…\scratchpad\g78\drive`): the built exe from a copy of the build output,
  `DIFFUSIONNEXUS_STUDIO_DATA` set for that one process to a new scratch folder `…\scratchpad\g89`, generated pictures only
  (each with a big number drawn on it, some rated through a generated old database as in #75's check, some with generation
  data as in #78's), playwright-core. Never `dotnet run`, never an Electron window, never the owner's settings or folders.
- Check and report, numbers against the files on disk:
  - SFW mode: every unchecked tile is blurred and every checked one is sharp (compare a sharp and a blurred tile's pixels:
    the blurred one has no edge of the drawn number; give the measure you used); at tile sizes 120, 180 and 360 px in both
    layouts;
  - "Show" on one tile, "Show them", "Blur them again"; the line's sentences and numbers;
  - the viewer: blurred, the sentence, "Show picture", no zoom while blurred, the generation panel's sentence and that no
    file was read for it before the click; a video;
  - marks: Safe sharpens for good (also after a reload), NSFW hides;
  - NSFW mode: nothing blurred;
  - a reload blurs again;
  - the time from a click on "Show" to the sharp tile, and from "Show them" to all sharp, at 6,000 and at 32,000 files.
- Screenshots (generated pictures) into `…\scratchpad\g89\shots`: the grid with blurred and sharp tiles at 180 and 360 px, the
  line in its two SFW states, the viewer blurred and after "Show picture".
- Documents: `CLAUDE.md` (the Gallery and the viewer: who is blurred, that unblurring is not saved, `IBlurredItem`), and in the
  milestone design an "As built" section for #89, and the old-app table: the old app shows unchecked pictures plainly.

## Known limits to write down (not to solve)

- The blur is drawn by the window; the picture's own address still gives the sharp file to anything that asks for it.
- Unblurring is not remembered across a restart, and not shared between two windows.
- With 32,000 files, pictures that were sharp in NSFW mode stay so for 2 to 5 frames (16 to 67 ms) after the switch to SFW mode.

## Out of scope

Tagging pictures in Studio (#82), which is what makes the unchecked ones fewer; any blur outside the Gallery; hiding the
file name of an unchecked picture; a setting that turns the blur off for good; the Image Editor.

## Rules for the builder

- Work only in the worktree of this branch. Commit and push after each task (`gh auth switch --user Into-The-Latent` right
  before every push). No pull request, no merge.
- Never run a check on the owner's settings, library, datasets or gallery folders; never read or write
  `%LocalAppData%\DiffusionNexus.Studio` or `%LocalAppData%\DiffusionNexus`. Stop only processes you started, by process id.
- No new package. FluentAssertions stays 7.2.2.
- A script over about 6,000 characters or with a double backslash goes into a file first. Read a file with the Read tool before
  you Edit or Write it. Never Read a file in the same step as the command that makes it.
- When the plan does not fit the code, stop and report instead of improvising.
