# Nest feature

Lays picked flat parts on sheets inside a Part Studio, for Onshape CAM. `nest.fs` is the source of truth; paste it
into a Feature Studio. Derive the parts into a separate Part Studio first: Nest moves the parts it is given.

## Files

One Feature Studio per file, each a tab of the same name in Nest's document, importing the others by element id
(`fsrun-imports.json` maps the ids to these files for fsrun):

| File | What it holds |
| --- | --- |
| `nest.fs` | The feature (imports and re-exports the rest) |
| `nestCommon.fs` | Enums, bounds and constants, units, how a part lies flat, the settings |
| `nestRects.fs` | Packing rectangles; free spots for parked parts |
| `nestOutline.fs` | Outlines seen from above; sliding parts together by them |
| `nestPack.fs` | Packing by outline, sheet by sheet |
| `nestUi.fs` | The dialog's shared parameters and the Nest button |
| `nestPlace.fs` | Applying stored placements; parking what no longer fits |
| `nestExternal.fs` | The External tab: export and layout reading |

Uploading: leaves first (`nestCommon.fs`, `nestRects.fs`, ...), putting each new microversion into the import lines of
the files that import it, then those.

Icon and hover picture: `doc/icon.svg` (20 x 20, grey only, as Onshape shows feature icons) and
`doc/description.png` (Onshape shrinks it to about 300 px), uploaded into Nest's document. `nest.fs` imports them by
element id, which only works in that document (pasted elsewhere, drop the two `import` lines and the `"Icon"` and
`"Description Image"` entries). Locally, `fsrun-imports.json` maps those ids to the files (fsrun from local-featurescript
main 7d9f3c0 on).

- **Nest button:** packs the parts and stores the result. Rebuilding only applies the stored result, so a
  CAM setup is not rearranged. Press Nest again after changing parts, copies or sheet.
- **Changed or new parts** that do not fit their stored slot are parked left of the sheets, with a warning.
- **Choose parts by:** picking them, or all with a thickness (0.01 mm tolerance, measured lying flat). The second takes
  every other solid in the Part Studio above the feature, hidden ones too; "Leave out" excludes some. Its Parts list is
  only for parts that need copies, a top face or a grain. Sheets and parts of an earlier Nest are skipped.
- **One thickness per Nest.** A second Nest starts above the first, or at a picked mate connector.
- **Default side:** the largest flat face goes down, so pockets face up. A picked top face overrides that.
- **Grain:** per part, an edge along the grain; the sheet's grain runs along its width or height.
- **Distance between parts:** one field, never less between any two parts. Changing it in the dialog nests again; if a
  variable changes it, the layout stays and a warning shows. The sheet edge margin is separate.
- **Fit by outline** (on by default): parts are packed by their real outlines, with all four quarter turns, so one can
  lie in another's hollow. The sheet is cut into strips and a part covers stretches of them; afterwards parts slide left
  and down until their exact outlines are the distance apart. Sheets are filled one by one. Each is
  tried in a few fixed ways and then in random ones (the same parts always give the same result; more parts get fewer
  tries), and the try that fills most wins. The plain rectangle packing competes too. The winner has the fewest sheets,
  then the biggest clean strip left on the last sheet. Curves
  become straight pieces with an allowance, so the gap at a curve can be up to about 0.2 mm more than the distance,
  never less. A part whose side bulges past its edges (a round side) counts as its rectangle. Parts do not go inside
  holes, and only turn by 90 degrees. Plain rectangles only: skipped.
- **Interlocked parts** are measured on every rebuild: if one changed within its rectangle and is now too close to
  another, one of the two is parked with a warning.
- Stored positions are whole micrometres (why: nothing is lost when Onshape saves the parameters).

Not yet: parts in holes, other angles. Placements already hold any angle for that.

## External tab

Nest has two tabs at the top: **Local** (the feature packs the parts, as above) and **External**, for laying parts out
in any other tool (a web page, SVGnest, your own app). The one made for it is the Nest tab of the team's CNC page,
https://itsjupiter21.github.io/4481-cnc-web/#nest (released together with this feature; it links back here). Parts, distance and sheet are shared: switching tabs keeps them,
and keeps each tab's own layout. On the External tab, Fit by outline and the Nest button give way to Export,
*Exported parts*, *Link* and *Layout*:

1. **Export** fills *Exported parts* with JSON, and *Link* with the web page's link carrying the same text after
   `#nest=` (what follows `#` never reaches a server). Paste the link into a browser: the page opens with the parts.
   For another tool, copy *Exported parts* instead. Like *Exported parts*, *Link* is empty until Export; the
   feature puts it back if changed.
2. Paste the tool's answer into *Layout*. It is applied on every rebuild. These are errors (the feature fails, nothing
   moves, the parts to fix are highlighted): a part new or changed since Export (its box, or its footprint: the area
   it stands on, so the outline and holes through it, not pockets), parts closer than the distance, parts past the
   margins, unknown parts or copies, bad JSON. Parts the layout leaves out are parked left of the sheets with a
   warning.

In the link only `%`, `#` and spaces are encoded (`%25`, `%23`, `%20`; a browser may encode more): the page reads
it with `decodeURIComponent(location.hash.slice(6))`. An export too long for the link leaves *Link* empty.

Each box holds up to 100,000 characters (six side plates take about 4,000). An app can do the same through the API: read the feature's `forTool` parameter after pressing Export, write
`layout`.

### Format

Millimetres. **y points up** (SVG points down: flip it). Sheets and copies count from 0.

Exported (`forTool`):

    {"format":"nest-layout 2","units":"mm",
     "sheet":{"width":1000,"height":600,"margin":10},
     "distance":10.02,
     "parts":[{"id":"Side plate","copies":2,"w":618.5,"h":300.89,
               "outline":[0,0,0, 594.22,0,0.767327, 606.36,45.32,0, ...],
               "holes":[[140.2,141.79,-1, 76.2,141.79,-1]],
               "angles":[0,180]}]}

- `outline`: the part seen from above, lying flat with its box's low corner at (0, 0); flat x, y, bulge triples,
  counterclockwise. Each point starts a piece to the next point (the last one back to the first): straight when
  bulge is 0, else an arc, as in DXF: bulge = tan(angle / 4), positive turning counterclockwise, so 1 is a half
  circle. No arc is more than a half circle (a round hole is two). Flat arcs are exact; other curves (splines,
  ellipses) are straight pieces. A part whose outline is not one simple loop exports its rectangle.
- `holes`: the same, clockwise, only holes through the part (never pockets), and only those big enough for the
  smallest part.
- `angles`: only for a part that keeps its grain: the angles it may lie at. Without it, any angle.
- `distance`: the gap the tool must keep between parts: the feature's distance plus 0.02 mm for rounding to 0.01 mm,
  plus room for curves drawn as straight pieces if there are any. Parts keep `margin` from the sheet's edges.
- For SVG (y down): a piece from p to q with bulge b is `A r r 0 large sweep q` with r = |pq| / (2 sin(2 atan|b|)),
  large = 0 (no arc passes a half circle) and sweep = 1 when b < 0. (Flipping y keeps the picture, so b > 0 still
  turns counterclockwise on screen, and SVG's sweep 1 is clockwise on screen.)

Layout (`layout`), either this or just the list:

    {"placements":[{"id":"Side plate","copy":0,"sheet":0,"x":10,"y":10,"angle":0},
                   {"id":"Side plate","copy":1,"sheet":0,"x":628.5,"y":590,"angle":180}]}

Samples: `doc/external-sample-export.json` (Jupiter's side plate, a plate with a hole and a pocket, a disc; 1000 x 600
sheet, distance 10), `doc/external-sample-layout.json` (Nest's own layout of them, as a layout tool would send it) and
`doc/external-sample-sean-export.json` (two sets of Sean's plates).

Each part's outline is turned counterclockwise by `angle` degrees about (0, 0), then moved by (`x`, `y`) from the
sheet's lower left corner (the sheet's own corner, not the margin's). `copy` may be left out: copies are then
taken in turn. `sheet` defaults to 0, `angle` to 0. Parts left out of the layout are parked.

## Local test

    fsrun run tests/nest-test.fs --import-root . --step /tmp/nest.step                  # layout, pocket side
    fsrun run tests/nest-test.fs --import-root . --entry distances --step /tmp/nest.step # distance between parts
    fsrun run tests/nest-test.fs --import-root . --entry turned --step /tmp/nest.step   # source parts turned
    fsrun run tests/nest-test.fs --import-root . --entry changes --step /tmp/nest.step  # changes, grain, errors
    fsrun run tests/nest-test.fs --import-root . --entry thickness --step /tmp/nest.step # all parts of one thickness
    fsrun run tests/nest-test.fs --import-root . --entry gaps --steps 900000000 --step /tmp/nest.step # by outline, at many distances
    fsrun run tests/nest-test.fs --import-root . --entry shapes --steps 900000000 --step /tmp/nest.step   # hollows, grain, odd sides
    fsrun run tests/nest-test.fs --import-root . --entry plates --steps 900000000 --step /tmp/nest.step   # Jupiter's side plates
    fsrun run tests/nest-test.fs --import-root . --entry speed --step /tmp/nest.step    # 30 shaped parts
    fsrun run tests/nest-test.fs --import-root . --entry external --steps 900000000 --step /tmp/nest.step # External tab
    fsrun run tests/nest-test.fs --import-root . --entry sean --steps 900000000 --step /tmp/nest.step     # Sean's plates

Sean's plates come from `tests/data/sean-plates.step` through `tests/step_plates.py` (any flat plates from an Onshape
STEP export: `python3 -I tests/step_plates.py <file.step> <PREFIX> <out.fs>`).

(fsrun: `~/Projects/local-featurescript`, `cargo build --release --features occt --bin fsrun`, main 7d9f3c0 or later:
the icon import map and `parseJson`.) Each prints `ok:` lines
and stops at the first `FAILED`. Tests call the editing logic directly, so the button, hidden parameters and the
remembered values are only checked in Onshape (list below).

## To check in Onshape

1. Pick several derived parts in **Parts** (each becomes its own row), set the sheet, press **Nest**: parts move.
2. **Distance between parts:** change it in the dialog: parts re-nest. Measure a gap. Set it with a variable and change
   that: a warning, nothing moves until Nest is pressed. Reopening the dialog alone must not nest again.
3. Close and reopen the dialog, then rebuild: nothing moves.
4. Change a source part's size so it grows: warning, that part parked, the rest unmoved. Press Nest: fixed.
5. Two rows with copies; a top face; a grain edge; a second Nest for another thickness (it starts above the first).
6. Turn a source part by 90 degrees: its nested copy does not move. (A plain plate turned over in its source does turn
   over here, unless a top face is picked.)
7. About 30 parts: rebuild time (the parts are measured on every rebuild, packed only by the button). 100+ copies: the
   dialog stays usable (one hidden row per copy).
8. Sheet > Solids on: CAM accepts the sheet as stock, and the toolpaths survive a rebuild.
9. All with the thickness: the right parts move; change the thickness in the dialog (nests again); close, reopen and
   rebuild: nothing moves (the stored rows hold parts found by the feature, not picked by hand).
10. Fit by outline: side plates lie in each other's hollows; no warning may show right after pressing Nest; how long the
    button takes with 30 parts (here 4 s more than without it; 120 parts: 7 s more), and the rebuild time (interlocked pairs are measured), 1 s here for 30 parts.
11. External tab: switch tabs back and forth (settings stay). Export, then copy the text out of the box (about 4,000 characters for six side plates: does the
    box hold it, and does it copy whole?). Paste a layout back; change a part and see it parked.
