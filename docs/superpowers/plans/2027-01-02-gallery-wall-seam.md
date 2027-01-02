# Gallery: no seam where two parts of the masonry wall meet (#97)

Plan for issue #97 of `Into-The-Latent/DiffusionNexus.Studio`. One issue, one PR, branch `bugfix/gallery-wall-seam` from `main`.
Follow-up of #84 (`2026-12-23-gallery-masonry.md`; "As built" in `docs/superpowers/specs/2026-12-22-gallery-milestone-design.md`).

## Goal

No wide band of free space where a part of the wall that grew upward meets one that grew downward, nor at the top of a group or a list that is
reached from below.

What stays true: a picture that is drawn never moves; the top of a list and of a group is a straight line; the view does not jump while
something above it is laid out; from the top down the wall is unbroken; Grid and Showcase do not change.

## Measured first

`MasonryLayout` of today in a scratch program: 300 random walls for each kind of gallery and each of five column counts. Free space at the seam
beyond the gap, in the column where it is most, and on average over the wall:

| Gallery | 3 columns of 438 px | 7 of 183 px | 10 of 126 px | 16 of 186 px | 24 of 122 px |
|---|---|---|---|---|---|
| Mixed, 1:5 to 7:1: median / most | 718 / 2,118 px | 493 / 891 | 383 / 620 | 624 / 946 | 452 / 603 |
| the same, mean band: median / most | 423 / 1,283 px | 304 / 700 | 241 / 454 | 405 / 730 | 296 / 439 |
| 2:3 and 3:2: median / most | 619 / 1,331 px | 397 / 567 | 300 / 405 | 477 / 580 | 332 / 412 |
| All 2:3 | 0 | 566 | 1 | 575 | 1 |

These are the seams under a group's first block. Between two walls in the middle they are as big (mixed, 7 columns: 483 / 896 px).

## Decision: the block between two fixed edges fits both

The issue names two ideas. **The second one is built, and the first one is not needed.**

- "The side that is not on the screen gives way" alone moves the seam up to the group's first block, whose upper edge is fixed too, and there it is
  as big as anywhere (the table). The block that fits two edges is needed in any case, and it closes the meeting of two walls just as well. So
  nothing has to be forgotten above the view, and no height there changes but that of the block which is laid out.
- Going down, an older wall that is not on the page still gives way as since #84: the wall from the top stays what it is.

How a block fits two edges (`MasonryLayout.LayOutBetween`): a block of 120 pictures is free to be as high as it likes, so only the *differences*
between the columns have to come out right.

1. Its first pictures are laid out downward from the edge above, its last ones upward from the edge below, as in any other block, wide ones too.
2. The ones in the middle get one column each. Each goes where the wall is highest up among the columns that still have room for it; then
   pictures are swapped between columns, or moved to another, as long as that brings the columns' ends closer to the edge below. Only
   pictures near each other in the list are swapped (at most as many places apart as there are columns), so the reading order stays about what it is.
3. What is left is taken up by the middle's pictures: all of one column get a little higher or a little lower. The tile crops its picture by that
   much, as it does with every picture beyond 0.4 to 4.
4. It is tried with a middle of 4 pictures per column, 8, 12, and so on, and the first one that asks for 2 % or less is taken; else the one that
   asks for the least. The middle is small where that is enough, because there are no wide pictures in it.

**Never more than an eighth** higher or lower: what is then left stays free. Measured with a prototype, same walls:

| Gallery | Free at the meeting | Higher or lower than its picture: median / most |
|---|---|---|
| Mixed, or any shapes, 3 to 16 columns | 0 px | 0.4 to 1.3 % / 2.0 % |
| the same, 24 columns | 0 px | 1.9 % / 4.6 % |
| 2:3 and 3:2, 3 to 10 columns | 0 px | 1.5 to 2.6 % / 3.2 % |
| the same, 16 and 24 columns | 0 px | 4.3 and 6.8 % / 8.3 % |
| All of one shape | 0 px | 0 to 3.3 %, one case of 7 % |

Reading order: a picture stands at most 1.1 to 2.5 rows (median) below one that comes after it in the list; in an ordinary wall 0.4 to 1.6.

**Why the pictures give a little at all:** in a gallery of one shape every swap changes nothing. One picture too many or too few for full rows left one
row with holes as high as a picture, which is the seam again. A crop of 1.5 % at each side is not seen; a hole is.

Ruled out: wider gaps in place of higher tiles (the gap is the one thing the eye compares); two-by-two pictures to fill a row (a portrait as big
as four others has no reason the user could see); laying out everything above anew from the meeting (moves the seam, see above).

## Which block it is (`SelectableGrid`)

- A block that is laid out downward, from the one before it or as the group's first, while the block after it is known and belongs to a wall that is
  on the page (`IsOnThePage`): it cannot give way, so the block fits both. In all other cases as before.
- So also a drawn block whose picture got another shape between two that stay (`FollowTheShapes`).
- It remembers both neighbours (`Wall.Before`, `Wall.After`). The group's first has only the one after it.

## Tasks

1. Tests that fail on today's code: `MasonryGridTests` (from below to the top of a list and of a group, to a part that is known from above, in small and
   big steps; the random walk checks every gap; the two tests that hold today's seam turn round) and `MasonryLayoutTests`
   (`LayOutBetween`: two cases worked out by hand; no overlap, inside its box, no hole, never more than an eighth, for random walls and for those of one shape).
2. `MasonryLayout.LayOutBetween`, then the grid. Check: `dotnet build` without a warning, all tests green.
3. In a real browser, headless, scratch data folder, some thousand made-up pictures: End and up to the top in steps, grouped and not, after another tile
   size too. For each step: no tile that stays drawn moves but by the step, no two overlap, the biggest gap in any column, one frame at a time.
   Compared with `main`.
4. `CLAUDE.md` and the design's "As built" name the seam as a known limit: corrected.

Out of scope: that the wall is laid out anew after coming back to the page; any other known limit of #84.

## As built

The table under "Decision" is the prototype's. Of the code as it is, the same 300 walls for each case:

- **Step 4 is another one** (review rounds 1 and 2). Sought to the last percent, the middle often took the whole block, and in it no picture is wide: of a gallery of 2:3 and 3:2 in ten columns
  nothing was left of the wide ones. It is now tried row by row, and each picture that loses its second column has to spare the others 0.3 %. A price for each row (round 1) was too low in wide windows, where a
  row is a seventh of the block, and it cost portraits something, which lose nothing. Of the wide pictures an ordinary block has, in a gallery of 2:3 and 3:2:

  | Columns | 7 | 10 | 14 | 17 | 22 |
  |---|---|---|---|---|---|
  | To the last percent | 12 % | 0 % | - | 0 % | - |
  | 1 % for each row | 70 % | 56 % | 36 % | 19 % | 9 % |
  | 0.3 % for each landscape picture (built) | 71 % | 63 % | 54 % | 46 % | 29 % |
  | What the pictures give then, in the middle case | 4.8 % | 5.7 % | 7.5 % | 8.1 % | 8.6 % |

- Free at the meeting: 0 to 20 px in the median case. At most 110, 46, 31, 47 and 30 px for 3, 7, 10, 16 and 24 columns: that is the quarter column a wide picture may leave beside it, as
  everywhere in the wall. 0 in a gallery of one shape.
- Higher or lower than its picture, median / most: mixed 1.6 to 3.9 % / 3.3 to 9.9 %; 2:3 and 3:2 2.3 to 9.1 % / 5.3 to 12.5 %. Never more than an eighth.
- A layout takes up to about 10 ms in the median case of a debug build (24 columns), some 70 ms at most; 2 ms in a release build. Once for each meeting.

Seen in a headless browser, against a build of `main`: the table in the design, "No seam where two walls meet (#97)".
