# Nest feature

Lays picked flat parts on sheets inside a Part Studio, for Onshape CAM. `nest.fs` is the source of truth; paste it
into a Feature Studio. Derive the parts into a separate Part Studio first: Nest moves the parts it is given.

- **Nest button:** packs the parts' rectangles and stores the result. Rebuilding only applies the stored result, so a
  CAM setup is not rearranged. Press Nest again after changing parts, copies, sheet or gaps.
- **Changed or new parts** that do not fit their stored slot are parked left of the sheets, with a warning.
- **One thickness per Nest.** A second Nest starts above the first, or at a picked mate connector.
- **Default side:** the largest flat face goes down, so pockets face up. A picked top face overrides that.
- **Grain:** per part, an edge along the grain; the sheet's grain runs along its width or height.
- **Gap between parts** = tool diameter + extra gap. The sheet edge margin is separate.
- Stored positions are whole micrometres (why: nothing is lost when Onshape saves the parameters).

Not yet: nesting by real outline (parts in holes or beside curves). Placements already hold any angle for that.

## Local test

    fsrun run tests/nest-test.fs --import-root . --step /tmp/nest.step                  # layout, pocket side
    fsrun run tests/nest-test.fs --import-root . --entry changes --step /tmp/nest.step  # changes, grain, errors

(fsrun: `~/Projects/local-featurescript`, `cargo build --release --features occt --bin fsrun`.) Each prints `ok:` lines
and stops at the first `FAILED`. Tests call the editing logic directly, so the button, hidden parameters and the
remembered values are only checked in Onshape (list below).

## To check in Onshape

1. Pick several derived parts in **Parts** (each becomes its own row), set the sheet, press **Nest**: parts move.
2. Close and reopen the dialog, then rebuild: nothing moves.
3. Change a source part's size so it grows: warning, that part parked, the rest unmoved. Press Nest: fixed.
4. Two rows with copies; a top face; a grain edge; a second Nest for another thickness (it starts above the first).
5. Sheet solids on: CAM accepts the sheet as stock, and the toolpaths survive a rebuild.
