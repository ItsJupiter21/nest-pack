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
| `nestExternal.fs` | The External tab: export and layout reading (Nest and Sheet layout) |
| `sheetLayout.fs` | The Sheet layout feature |

Uploading: leaves first (`nestCommon.fs`, `nestRects.fs`, ...), putting each new microversion into the import lines of
the files that import it, then those.

Released: the document's version "V24" (2026-12-10) holds these files exactly (holes near a curved side included):
https://cad.onshape.com/documents/c45956bd159c37926df1355b/v/7f27235ec38971792cdf279d

Icon and hover picture: `doc/icon.svg` (20 x 20, grey only, as Onshape shows feature icons) and
`doc/description.png` (Onshape shrinks it to about 300 px), uploaded into Nest's document. `nest.fs` imports them by
element id, which only works in that document (pasted elsewhere, drop the two `import` lines and the `"Icon"` and
`"Description Image"` entries). Sheet layout's icon is `doc/sheet-layout-icon.svg`, imported the same way. Locally, `fsrun-imports.json` maps those ids to the files (fsrun from local-featurescript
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
in any other tool (a web page, SVGnest, your own app). The one made for it is nest-pack's page,
https://itsjupiter21.github.io/nest-pack/ (released together with this feature; it links back here). Parts, distance and sheet are shared: switching tabs keeps them,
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

Each box holds up to 100,000 characters (six side plates take about 4,000). An app should use Sheet layout instead (below).

### Format

Millimetres. **y points up** (SVG points down: flip it). Sheets and copies count from 0. Nest exports what is there
and changes nothing: no padding, no growing, no curve turned into points. Flattening and keeping the distance are the
layout tool's job.

Exported (`forTool`, or the Sheet layout attribute):

    {"format":"nest-layout 3","units":"mm",
     "settings":{"sheet":{"width":1000,"height":600,"margin":10},"distance":7,"grain":"width"},
     "parts":[{"id":"Side plate","copies":2,"w":618.504,"h":300.888,"t":12,"up":"any",
               "check":"618504,300888,10638546",
               "outline":[0,0,0, 594.216,0,0.767327, 606.36,45.321,0, ...],
               "holes":[[140.2,141.788,-1, 76.2,141.788,-1], ...],
               "angles":[0,180]}]}

- `settings`: as set in the dialog. `distance` is the smallest gap between parts. Parts keep `margin` from the sheet's
  edges. `grain` is the way the sheet's grain runs.
- `format`: `nest-layout 4` is `nest-layout 3` plus two settings, both optional; nest-pack reads both, and an export
  that uses neither stays `nest-layout 3` (the features here write only that).
  - `settings.keepOut`: no-go zones, such as an area already used, a clamp, or everything outside a sheet that isn't a
    rectangle: `[{"sheet":0,"outline":[0,0,0, 400,0,0, 400,600,0, 0,600,0],"holes":[...]}]`. Outlines and holes are written
    as a part's, in sheet coordinates (from the sheet's corner, not its margin), and may reach past the sheet. `sheet` counts
    from 0, and is one sheet or a list (`"sheet":[1,2,3]`); without it the zone is on every sheet. Zones may overlap. Parts
    keep `distance` from a zone (not `margin`: make the zone bigger for more). A zone's hole is free. For example, on
    1000 × 600 mm sheets:
    - a clamp in the corner of every sheet: `"keepOut":[{"outline":[0,0,0, 80,0,0, 80,50,0, 0,50,0]}]`
    - the first sheet already used up to 600 mm, the others full:
      `"keepOut":[{"sheet":0,"outline":[0,0,0, 600,0,0, 600,600,0, 0,600,0]}]`. Sheets are filled in order, so partly used
      ones go first.
    - a sheet of another shape: a zone past all its edges, with the shape as its hole (`site/demo-texas.json`).

    All sheets are one size: for a smaller piece, what it lacks is a zone.
  - `settings.maxSheets`: how many sheets there are. What they can't take is left out of the layout.

  The layout that comes back has the settings without `keepOut`.
- `outline`: the part seen from above, lying flat with its box's low corner at (0, 0), counterclockwise. Sheet layout
  exports each part turned as it lies in its Part Studio (along its grain when it keeps one): the layout tool turns the
  parts itself. (Nest's own packer packs boxes, so it turns each part to its box of least area first; for outlines that
  can turn a plate so it only fits the sheet on the slant.) It is a flat
  list of x, y, edge triples. Each triple starts a piece that runs to the next triple's point (the last one back to the
  first; a loop of one triple runs back to its own point). `edge` is one of:
  - `0`: a straight piece.
  - A number: an arc, as in DXF: bulge = tan(sweep / 4), positive turning counterclockwise. 1 is a half circle; a
    full circle is two half circles.
  - An object: an exact B-spline, `{"degree":3,"knots":[0,0,0,0,0.4,1,1,1,1],"points":[x,y, x,y, ...]}`, plus
    `"weights"` when rational (ellipses come out as rational splines) and `"periodic":true` for a periodic one. As in
    Onshape, there are `degree + 1 + points` knots, and the curve is u from 0 to 1 (knots number `degree` to
    `knots - 1 - degree`). Clamped (not periodic): knots start and end with `degree + 1` equal knots, and the first and
    last control points are the piece's ends. Periodic: `degree` helper knots on each side lie outside 0 to 1, and the
    last `degree` control points repeat the first (to be confirmed in Onshape); evaluate it with plain de Boor over
    0 to 1.
  - A loop of one triple is a closed spline (one edge that ends where it starts), periodic or clamped. Full circles
    are always two half circles.

  The outline comes from the faces lying flat at the bottom and the top: the larger of the two, when it holds the
  other. Otherwise (or for a part without flat faces) it is the part's rectangle. A hole near a curved side counts as
  inside it: the side's arcs are followed to within 5 µm for that test (before 2026-12-10 such a part went out as its
  rectangle). A part whose side sticks out between the bottom and the top (rounded across the thickness, a lip) goes out
  as Sheet layout's cut of a copy at half its thickness (holes that go through kept), or as its rectangle when that cut
  doesn't reach every side either (Nest External's Export, in editing logic, can't cut: the rectangle).
  A hole with no match on the other side (a stepped top, a hole coming out where the part is thinner) still goes out when
  nothing of the part lies straight above it.
- `holes`: the same, clockwise: every hole through the part, whatever its size; never pockets. Where the hole is
  narrower at one side (a counterbore), the narrower outline.
- `t`: thickness. `up`: `"any"` when the part is the same either side up (only faces lying flat at its bottom or top
  or standing upright, and no picked top face), so the layout may turn it over. `"fixed"` when it has a top side
  (pockets, chamfers, a picked top face).
- `angles`: only for a part that keeps its grain: the angles it may lie at. Without it, any angle.
- `check`: what the part was when exported, as whole numbers: its box (micrometres), its footprint (hundredths of mm²),
  then the footprint's edges: how many, how long (micrometres), how far their middle sits from the box's middle along x
  and y (micrometres, either way), and how they spread about it (thousandths of mm³: xx, yy, xy). Moving a hole changes
  the last ones where the area stays. A layout tool echoes it back without reading it, so a part changed since can be
  told apart. Older exports have the first three only; they are still read.
- For SVG (y down): a piece from p to q with bulge b is `A r r 0 large sweep q` with r = |pq| / (2 sin(2 atan|b|)),
  large = 1 when |b| > 1 and sweep = 1 when b < 0. (Flipping y keeps the picture, so b > 0 still turns
  counterclockwise on screen, and SVG's sweep 1 is clockwise on screen.)

Layout (`layout`), either this or just the list:

    {"settings":{"sheet":{"width":1000,"height":600,"margin":10},"distance":7},
     "placements":[{"id":"Side plate","copy":0,"sheet":0,"x":10,"y":10,"angle":0,"check":"618504,300888,10638546"},
                   {"id":"Side plate","copy":1,"sheet":0,"x":628.5,"y":590,"angle":180,"flip":true}]}

Each part's outline is first mirrored if `flip` is true: x becomes w - x, the part turned over about its own y axis
(only for `"up":"any"`). It is then turned counterclockwise by `angle` degrees about (0, 0), and moved by (`x`, `y`) from
the sheet's lower left corner (the sheet's own corner, not the margin's). `copy` may be left out: copies are then
taken in turn. `sheet` defaults to 0, `angle` to 0. Parts left out of the layout are parked.

- `settings` (optional): the settings the layout was made for. When they differ from the dialog's, Nest fails and
  Sheet layout warns.
- `check` (optional for Nest, needed for Sheet layout): the part's `check` from the export. A placement whose check
  differs is not used: the part is parked with a warning.

Samples: `doc/external-sample-export.json` (Jupiter's side plate, a plate with a hole and a pocket, a disc; 1000 x 600
sheet, distance 10), `doc/external-sample-layout.json` (Nest's own layout of them, as a layout tool would send it) and
`doc/external-sample-sean-export.json` (two sets of Sean's plates), `doc/external-sample-teardrop-export.json` and
`-layout.json` (a hole with a 280° arc, bulge over 1; the second copy turned over). Samples with splines, an ellipse
and a periodic spline hole follow once fsrun can run them.

Format 2 (before December 2026) is not read any more: export again.

## Sheet layout

`sheetLayout.fs` is the External tab on its own, for layout tools that work through Onshape's API (FRCDesignApp). It
has the same parts and sheet settings as Nest, plus *Layout*, and no buttons. It never packs and does nothing slow:

- On every rebuild, it writes the export onto the parts as attribute `nestSheetLayout`. Every part listed gets
  `{feature, id}`, and the first also gets `export` (the text above), except while the layout fits (below). The ids
  are `"1"`, `"2"`, ... in list order.
  A tool reads them with one call to the FeatureScript evaluate endpoint, returning
  `getAttributes(context, { "entities" : qHasAttribute("nestSheetLayout") })`, and maps ids to part ids through the
  bodies the attributes sit on.
- The same text is also a variable to look at in the Variable table, one per Sheet layout: `#sheetLayout` for the first in
  the Part Studio, `#sheetLayout2`, `#sheetLayout3`… for the ones after it. Tools read the attribute, not the variable.
- The tool writes its layout into the feature's `layout` parameter. Each placement needs the part's `check`.
- Then it moves the parts there. It only checks what is cheap: ids, copies, checks, the margins. It does not measure
  the distance between parts (the tool keeps it). Problems are warnings, never errors (an error would undo the export):
  the part is parked left of the sheets, or for a layout that cannot be read nothing moves.
- **While the layout fits, there is no export.** Reading the outlines is most of a rebuild, so Sheet layout skips it
  when the layout places every copy of every part, on the same sheet and distance, and every part is still what its
  full `check` says. Then no part carries `export` and the variable is `""`; the parts keep `{feature, id}`. Anything
  else exports as before: a part changed or added, a copy left out, other settings, a layout that cannot be read, or
  a check of the older, three-number kind. A tool that finds a Sheet layout with a layout but no export knows it is laid
  out and up to date. To lay out again it first writes an empty layout, rebuilds, and reads the export.
- What the check misses: a change that keeps the box, the area, the number and length of the footprint's edges, and
  where they sit and how they spread, such as two equal holes swapping places, or a hole moved to its mirror place
  about the box's middle.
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
    fsrun run tests/nest-test.fs --import-root . --entry sheet --steps 900000000      # flip, settings echo, Sheet layout
    fsrun run tests/nest-test.fs --import-root . --entry splines --steps 900000000    # exact splines (needs evApproximateBSplineCurve)
    fsrun run tests/nest-test.fs --import-root . --entry sean --steps 900000000 --step /tmp/nest.step     # Sean's plates
    fsrun run tests/nest-test.fs --import-root . --entry rim --steps 900000000      # holes near a curved side
    fsrun run tests/nest-test.fs --import-root . --entry bulge --steps 900000000    # a side sticking out between bottom and top
    fsrun run tests/nest-test.fs --import-root . --entry stepped --steps 900000000  # holes through a part with a stepped top
    fsrun run tests/nest-test.fs --import-root . --entry rounded --steps 900000000  # a side rounded over at its top and bottom edges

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
12. Format 3: Export a part with a spline side and a spline hole (also cut through after an extrude, and an ellipse). Check
    the spline's ends match its neighbours' points and it runs the outline's way. A counterbored hole exports its narrow
    side. `up` is `"any"` for a plain plate and `"fixed"` with a pocket or a chamfer.
13. Sheet layout: insert it, pick parts, rebuild. The FeatureScript evaluate call with `qHasAttribute("nestSheetLayout")`
    returns the export. Write a layout through the API: the parts move. Change a part: it is parked with a warning. Write
    bad JSON: a warning, nothing moves, the export is still readable. A placement with `flip`: the part turned over.
    Rebuild time with 30 parts, with an empty layout and with a layout that fits (no export then). The check stays the
    same when the part is moved or turned upstream (evApproximateMassProperties on its edges is exact enough there).
