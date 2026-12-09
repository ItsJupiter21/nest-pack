# nest-pack

Packs flat parts onto sheets for CNC cutting, from the export of Onshape's **Sheet layout** feature (format
`nest-layout 3`, documented in `nest/README.md` of Jupiter's featurescripts repo). It runs in the browser, in web
workers, and checks every layout before handing it back. Plain ES modules, no build step, no dependencies.

Used by FRCDesignApp (a vendored copy) and meant for the 4481 CAM tools page as well.

The packer is SVGnest's method (Jack Qiao, MIT): no-fit polygons and a genetic algorithm. `src/vendor/` holds
SVGnest's `geometryutil.js` and `placementworker.js` and the Clipper library it uses (Angus Johnson, Boost Software
License; its notice is at the top of `clipper.js`). Each vendored file starts with a short note saying what was changed
to load it as an ES module.

## Website

https://itsjupiter21.github.io/nest-pack/ : paste the export from Nest's External tab (or open Nest's Link,
`#nest=<export>`), nest it, and copy the layout back into Nest. Everything runs in the browser. The page is
`index.html` and `site/` in this repo, served by GitHub Pages from `master` (root); it loads `src/` as it is, so the
page always runs this version of nest-pack.

## What it does with an export

- **Reading** (`format.js`): `parseExport(text)` checks the text and gives `{ data }` or `{ error }` (a sentence for
  the user). Loops are exact: lines, arcs as bulges (any sweep below a full turn, so |bulge| may exceed 1) and B-splines
  (`{ degree, knots, points, weights?, periodic? }`, evaluated by de Boor over knots `degree` to `n − 1 − degree`, as
  Onshape does; a spline must start at its entry's point and end at the next one's, within 5 µm, or the export is
  refused). A loop of one entry is a closed spline. Loops are put the right way round (outline counterclockwise, holes
  clockwise) from their true curves, whatever the export says.
- **Polygons**: every curve becomes straight pieces that **hold the whole part**: where it bulges out of the part, the
  pieces are lines touching it (their corners lie outside it); where it bulges in, they are chords (outside the
  material). With the material always on the left of a loop, this rule covers holes too. No point is more than the
  tolerance from the curve.
  - The packer uses three tolerances (`LEVELS`: 2, 0.5 and 0.1 mm, all straight); `dense` (1 µm) is what the checker
    uses, and keeps arcs exact.
- **Coarse to fine**: the search runs at 2 mm, where a no-fit polygon is about 8 times quicker than at 0.1 mm (on a
  robot's plates: 82 against 626 ms) for the same layouts. Once the search has found no better order for `settleMs`
  (`SETTLE`, 10 s), its best order is placed again at 0.5 and then 0.1 mm while the search goes on, closing the last
  millimetres; before stopping by itself it does so for the final best order too. On a big job that takes minutes,
  so placing every better order would only place orders the search has already beaten. With 3 helpers or more, a
  third of them are kept for the finer placing while it runs, and help the search otherwise. Every level holds the whole part,
  so every layout from any level is valid; `onBest` says which level a layout came from (`tolerance`).
- **Packing** (`packer.js`): each part grows by half the distance plus 5 µm (Clipper offset, mitred), then SVGnest
  packs. A part with `up: "any"` may be turned over: it is mirrored (x → w − x) before turning, and the layout says
  `"flip": true`. Only the part's `angles` are used when it has them (grain), else 0, 90, 180 and 270 degrees.
  Holes are not used for packing (no parts inside other parts' holes yet).
- **Checking** (`check.js`): `checkLayout(data, layout)` measures margins and gaps exactly on arcs and on the dense
  polygons, and checks grain angles, turning over (`up`), copies, each placement's `check` (it must be the part's,
  unchanged), the `settings` echo, and that the text fits Sheet layout's "Layout" (100000 characters). The packer only
  passes on layouts with no problems. `gap` skips pieces by their boxes, and holes that no part lies in or crosses, so
  the many small through holes cost almost nothing; it gives the same answer as comparing every piece (`gapEveryPiece`).
- **The layout** is what Sheet layout's "Layout" parameter takes, as JSON:
  `{ "settings": <the export's, as they were>, "placements": [{ "id", "copy", "sheet", "x", "y", "angle", "flip"?, "check" }] }`.
  The part's frame is mirrored (when `flip`), turned about its origin by `angle` degrees, then moved by (x, y).

## API (`src/index.js`, types in `src/index.d.ts`)

```js
import { parseExport, startNesting, checkLayout } from "nest-pack";

const { data, error } = parseExport(exportText);
const run = startNesting(data, { onBest: ({ layout, sheets }) => show(layout), quietMs: 60000 });
// run.stop() whenever; run.done resolves with { layout, sheets, tooBig, tries, stopped, none }.
```

- `startNesting(data, { onBest, onProgress, quietMs, helpers })`: the page's entry point. Starts one module worker for
  the genetic algorithm and `helpers` (default: cores − 1) for no-fit polygons, joined by MessagePorts, so
  no worker starts another. It stops by itself after `quietMs` (default 60 s) without a better layout.
- `pack(data, { onBest, onProgress, quietMs, settleMs, maxTries, shouldStop, nfp, levels, tolerance })`: the same without workers
  (Node, tests). `levels` replaces `LEVELS`; `tolerance` packs at that one level only.
- `checkLayout(data, layout, minGap?)` → `{ problems, placed, missing }`; `svg(data, placed, sheets)` draws it.

For other tools that only need the geometry:

- `splineAt(spline, u)` → `{ x, y }`: an exported B-spline (rational or not) at u from 0 to 1.
- `loopPolygon(loop, { tol, keepArcs, hole })` → `[{ x, y, b }]`: one exported loop (flat triples) as a polygon that
  holds the part, at most `tol` mm outside it (default 0.001). `keepArcs` keeps arcs as bulges `b`; `hole` says which way
  round it should run. Throws an Error naming what is wrong.
- `partLoops(part, "coarse" | "dense" | tolerance)` → `{ outline, holes }`, both of the above for a whole part (cached);
  `sampleLoops(part, count)` points along the true curves; `place(loop, angle, x, y, flip, w)`, `mirrorLoop`, `area`,
  `box`, `gap`, `gapEveryPiece` (the same answer, slowly, for tests).

Vite picks up the workers from the literal `new Worker(new URL("./pack-worker.js", import.meta.url), { type: "module" })`
in `index.js`; a page without a bundler can load `src/index.js` as it is.

## Tests

- `npm test` (`node --test test/*.test.js`): the reader (polygons hold the part, against brute force, for arcs past
  a half circle, rational splines, a spline with a corner at a double knot, a periodic spline hole given the wrong way
  round), the checker (Nest's own layout and Sheet layout's teardrop sample pass; broken ones, wrong checks, settings
  and flips are caught; a flip matches x → w − x), growth, the packer (bounded tries), and `gap` against
  `gapEveryPiece` on 1500 random pairs from Nest's own v3 exports and the synthetic parts, a disc often inside a hole.
- `npm run test:browser` (`node test/browser-run.js`): runs `startNesting` in headless Chromium (`chromium-browser`),
  with real module workers, and checks the layout it gives.
- `python3 test/site_test.py chromium` (or `firefox`; needs the `websockets` package): the website in a real browser,
  served from this repo: the messages, a pack of Sean's plates that passes the check, Stop, and a `#nest=` Link.
  `--url https://itsjupiter21.github.io/nest-pack/` tries the live page instead.

The fixtures `sample-*.json` are the 4481 page's "nest-layout 2" samples (read as v3 by `test/helpers.js`);
`external-sample-teardrop-*.json` come from the featurescripts repo's `nest/doc/`.
