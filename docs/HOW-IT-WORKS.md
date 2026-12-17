# How nest-pack works

The details that used to be in the README: the engines, the website, what is done with an export, the API for work on nest-pack itself, and the tests.

Packs flat parts onto sheets for CNC cutting, from the export of Onshape's **Nest** and **Sheet layout** features (format
`nest-layout 4`, or the older `nest-layout 3`, which is being deprecated; documented in [`FORMAT.md`](../FORMAT.md), which is enough to write another layout tool or feature). It runs in the browser, in web
workers, and checks every layout before handing it back. Plain ES modules, no build step for hosts, no dependencies (the
engine's WebAssembly is built in `engine-sparrow/` and committed, inlined, in `src/sparrow/`).

To use it in your own tool: [`API.md`](../API.md).

The packer is **sparrow** (Jeroen Gardeyn, MIT) on **jagua-rs** (Jeroen Gardeyn, MPL-2.0), run as WebAssembly; see
"The sparrow engine" below. Every third-party notice (sparrow, SVGnest, Clipper, JSBN, the engine's crates) is in
`THIRD-PARTY.md`. Where WebAssembly can't run (a content security policy without
`wasm-unsafe-eval`), it falls back to SVGnest's method (Jack Qiao, MIT): no-fit polygons and a genetic algorithm. `src/vendor/` holds
SVGnest's `geometryutil.js` and `placementworker.js` and the Clipper library it uses (Angus Johnson, Boost Software
License). Each vendored file starts with a short note saying what was changed
to load it as an ES module.

## The FeatureScripts

`featurescript/` holds Nest and Sheet layout, the Onshape features that export parts in this format and apply the
layouts back: the source, its tests (run with fsrun, a local FeatureScript runner) and the PDF. They are published in
Nest's Onshape document,
https://cad.onshape.com/documents/c45956bd159c37926df1355b/w/b8cd47e74af2b458c63496aa/e/ccca6e0608827dc2613bed91 :
this repo and that document are the two places they live; the files here are what is uploaded there.

## Website

https://itsjupiter21.github.io/nest-pack/ : paste the export from Nest's External tab (or open Nest's Link,
`#nest=<export>`), nest it, and copy the layout back into Nest, or download it as a DXF to cut from. Everything runs in the browser. The page is
`index.html` and `site/` (`demo.json`, `demo-160.json`, `demo-laser.json`, `demo-6995.json` and `demo-texas.json`: the demos; the plates are from FRC teams' public Onshape documents, and 6995's elevator is published with JB's permission; Texas and Rhode Island (its mainland) are US Census Bureau outlines, public domain) in this repo, served by GitHub Pages from `master` (root); it loads `src/` as it is, so the
page always runs this version of nest-pack.

The page as one file, to keep or send, that runs offline from `file://`: `node site/build-onefile.mjs . nest-pack.html`
(everything, about 4.3 MB), with `--small` (without the two 1 MB plate demos) or `--tiny` (no demos, about 1.9 MB). The
library, the WebAssembly and the licences are inside it, and the sheet window (work in progress) is on in it.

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
  - The packer uses two tolerances (`LEVELS`: 2 and 0.5 mm, all straight; `coarse` is 0.1 mm); `dense` (1 µm) is what
    the checker uses, and keeps arcs exact.
- **The sparrow engine** (`sparrow.js`, `engine-sparrow/`): sheets are filled one by one. Each copy, biggest first,
  goes where sparrow's placement search finds a clear spot (its "lowest, then leftmost" rule); copies left over are then
  pushed in one at a time with sparrow's separator, which moves the parts apart again or gives up (the copy waits for a
  later sheet). The first pass skips the pushing and gives a whole layout within seconds; later passes use other seeds
  (another last sheet) and push harder (fewer sheets), on the helper workers, and the best is kept: fewest sheets, then
  the least of the last sheet's width. Outlines are the 0.1 mm packing polygons, simplified within 0.1 mm while still
  holding the part; jagua-rs grows each by half the distance (plus 5 µm). Parts are read in once per worker, so later
  passes are quick (on 160 robot plates: about 6 s to read them in, 0.3 s for a quick pass). Parts without a grain are
  tried at quarter turns from where their box is smallest, whatever angle they are drawn at (on 171 robot plates turned
  at random: 11 sheets at 64 % from their drawn angle, 10 at 70 % from the smallest box, against 71 % as exported), and every fourth pass in 45° steps from there; a part whose box fits the sheet at none of those also gets the
  angle where it fits best (solved, not swept), in every pass, so a plate that only fits on the slant still goes on.
- **Parts in holes** (sparrow engine; the export's `settings.partsInHoles`, the engine's `pack(data, { fillHoles: true })`): before
  packing, the holes a part could go in are filled (`holesPlan`, the engine's `fill`; on a helper, alone, as passes
  beside it only slowed it down): the parts with the smallest
  holes first, each hole a container of its own (shrunk by half the distance), and the biggest part that finds a clear
  spot goes in (sparrow's placement search; where it finds none, a second try that slides an overlapping part into a
  gap, for tight fits such as laser cutting's), again until none does; a part filled so can then go in a bigger part's
  hole with what is in it, so parts nest as deep as their holes allow (`smallFirst: false`: the biggest parts first,
  and the holes of what went in filled after, 3 deep). Synthetic jobs with known answers: test/holes-cases.js,
  `node bench/holes-cases.mjs`. A part with parts in its holes is then packed as one; the layout comes back with the contents placed with it, and is checked again. Only parts at quarter turns hold others,
  and only those whose angles stay right whichever way the host turns go in (quarter turns, or angles of their own that
  a quarter turn keeps, such as every 15°), and only parts whose box fits a hole are
  read in for it. On 160 robot plates: 15 parts in 8 parts' holes (a small gear in a big gear in a plate's ring), the
  fill about 3–5 s on one thread.
  `{ openHoles: true }` is the other way tried: holes opened to the outside by a 0.02 mm channel in the outline the
  packer sees (grown here, the engine's narrow notches kept), so sparrow fills them while it packs; slower, and
  less packed (bench/RESULTS.md).
  `engine-sparrow/build-wasm.sh` rebuilds `src/sparrow/` (Rust, wasm32-unknown-unknown, wasm-bindgen-cli 0.2.130).
- **Common-line cutting** (the export's `settings.commonLine`; `commonline.js`, ported from Nestbolt, MIT): straight
  outer edges of two parts that face each other exactly the kerf apart (`settings.kerf`, else the distance) are cut once,
  down the middle (`commonLines` finds them: at least 10 mm long, within 0.01 mm). With a kerf under the distance, parts
  may be that close there and only there; the distance holds everywhere else. Every best then has its parts moved a little, one at a time, where
  that lines up more edges (`shareCuts`, Nestbolt's search: at most 1 % more material, never another sheet), and the DXF
  draws the shared cuts once on `COMMON`. On Nestbolt's 13 common-line development jobs (0.2 mm kerf, 60 s, one core,
  three seeds): median 14.5 % less cutting, against Nestbolt's 13.0 %, but more on only 4 of the 13 jobs (far more on
  the two mechanical jobs, less on the box and rectangle jobs), for 0.2 % more material at the median.
- **SVGnest fallback, coarse to fine**: the search runs at 2 mm, where a no-fit polygon is about 8 times quicker than at 0.1 mm (on a
  robot's plates: 82 against 626 ms) for the same layouts. When it stops by itself, its best order is placed once more
  at 0.5 mm and kept if that is better. Placing parts one by one with finer outlines moves them a little rather than
  packing them tighter (on a 53-part job: no better at 0.5 or 0.1 mm), so the finer step is not run during the search.
  Every level holds the whole part, so every layout from any level is valid; `onBest` says which level a layout came
  from (`tolerance`).
- **SVGnest fallback, packing** (`packer.js`): each part grows by half the distance plus 5 µm (Clipper offset, mitred), then SVGnest
  packs. A part with `up: "any"` may be turned over: it is mirrored (x → w − x) before turning, and the layout says
  `"flip": true`. Only the part's `angles` are used when it has them (grain), else 0, 90, 180 and 270 degrees.
  Holes are not used for packing (no parts inside other parts' holes).
- **Checking** (`check.js`): `checkLayout(data, layout)` measures margins and gaps exactly on arcs and on the dense
  polygons, and checks grain angles, turning over (`up`), copies, each placement's `check` (it must be the part's,
  unchanged), the `settings` echo, and that the text fits Sheet layout's "Layout" (100000 characters). The packer only
  passes on layouts with no problems. `gap` skips pieces by their boxes, and holes that no part lies in or crosses, so
  the many small through holes cost almost nothing; it gives the same answer as comparing every piece (`gapEveryPiece`).
- **The layout** is what Sheet layout's "Layout" parameter takes, as JSON:
  `{ "settings": <the export's, as they were>, "placements": [{ "id", "copy", "sheet", "x", "y", "angle", "flip"?, "check" }] }`.
  The part's frame is mirrored (when `flip`), turned about its origin by `angle` degrees, then moved by (x, y).
- **DXF** (`dxf.js`): `toDxf(data, layout)` draws the layout to cut from, DXF R2000 in mm: outlines and holes on layers of their
  own, arcs as the export's bulges, splines as clamped `SPLINE`s (a periodic one is clamped by knot insertion; the same curve),
  every loop closed end to end; each part a block and each copy an `INSERT`, each sheet's edges on `SHEET`. With a `kerf` (`offset.js`),
  the cut paths instead: outlines half the kerf out, holes half the kerf in, outside corners rounded, so a laser's parts
  come out true (with common-line cutting, the shared stretches meet on `COMMON` and are cut once). Checked with ezdxf (reads and audits clean; every point on the copies `checkLayout` places).

## API

[`API.md`](../API.md) says how to use nest-pack in your own tool: the functions, what stays the same between versions
(`API_VERSION`), and what doesn't. In short:

```js
import { parseExport, startNesting } from "nest-pack";

const { data, error } = parseExport(exportText);
const run = startNesting(data, { onBest: ({ layout, sheets }) => show(layout) });
// run.stop() whenever; run.done gives the last best.
```

For work on nest-pack itself:

- Every layout is checked outside the packing engine (`src/run.js`), so no engine can skip it.
- A new engine replaces `src/engine.js`, keeps the shape it describes (`pack` plus `tasks` for the helpers), has no files of its own
  (WebAssembly is inlined), and needs no change in any host. A new engine may run other tries for the same seed.
- The workers are joined by MessagePorts, so no worker starts another.

## Tests

- `npm test` (`node --test test/*.test.js`): the reader (polygons hold the part, against brute force, for arcs past
  a half circle, rational splines, a spline with a corner at a double knot, a periodic spline hole given the wrong way
  round), the checker (Nest's own layout and Sheet layout's teardrop sample pass; broken ones, wrong checks, settings
  and flips are caught; a flip matches x → w − x), growth, the packer (bounded tries), and `gap` against
  `gapEveryPiece` on 1500 random pairs from Nest's own v3 exports and the synthetic parts, a disc often inside a hole. The worker shell (`host.test.js`): a fake engine's broken layout never reaches the host,
  and the engine's tasks go through the host's runner.
- `npm run test:browser` (`node test/browser-run.js`, then with `factory`: the host's `createWorker` and `workers`): runs
  `startNesting` in headless Chromium (`chromium-browser`),
  with real module workers, and checks the layout it gives. `test/api-doc-page.js` does the same with the page in `API.md`.
- `api-doc.test.js` and `format-doc.test.js` run the code and examples in `API.md` and `FORMAT.md`, and want every export in `API.md`.
- `python3 test/site_test.py chromium` (or `firefox`; needs the `websockets` package): the website in a real browser,
  served from this repo: the messages, a pack of Sean's plates that passes the check, Stop, and a `#nest=` Link.
  `--url https://itsjupiter21.github.io/nest-pack/` tries the live page instead.

The fixtures `sample-*.json` are old "nest-layout 2" samples (read as v3 by `test/helpers.js`);
`external-sample-teardrop-*.json` come from `featurescript/doc/`.
