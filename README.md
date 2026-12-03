# Nest feature

Lays picked flat parts on sheets inside a Part Studio, for Onshape CAM. `nest.fs` is the source of truth; paste it
into a Feature Studio. Derive the parts into a separate Part Studio first: Nest moves the parts it is given.

- **Nest button:** packs the parts' rectangles and stores the result. Rebuilding only applies the stored result, so a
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
- Stored positions are whole micrometres (why: nothing is lost when Onshape saves the parameters).

Not yet: nesting by real outline (parts in holes or beside curves). Placements already hold any angle for that.

## Local test

    fsrun run tests/nest-test.fs --import-root . --step /tmp/nest.step                  # layout, pocket side
    fsrun run tests/nest-test.fs --import-root . --entry distances --step /tmp/nest.step # distance between parts
    fsrun run tests/nest-test.fs --import-root . --entry turned --step /tmp/nest.step   # source parts turned
    fsrun run tests/nest-test.fs --import-root . --entry changes --step /tmp/nest.step  # changes, grain, errors
    fsrun run tests/nest-test.fs --import-root . --entry thickness --step /tmp/nest.step # all parts of one thickness

(fsrun: `~/Projects/local-featurescript`, `cargo build --release --features occt --bin fsrun`.) Each prints `ok:` lines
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
8. Sheet solids on: CAM accepts the sheet as stock, and the toolpaths survive a rebuild.
9. All with the thickness: the right parts move; change the thickness in the dialog (nests again); close, reopen and
   rebuild: nothing moves (the stored rows hold parts found by the feature, not picked by hand).
