# nest-pack

**Try it: https://itsjupiter21.github.io/nest-pack/**

Packs flat parts onto sheets for CNC cutting, from the export of Onshape's **Nest** and **Sheet layout** features (format
`nest-layout 3`, or `nest-layout 4` with no-go zones, documented in [`featurescript/README.md`](featurescript/README.md#format)). It runs in the browser, in web
workers, and checks every layout before handing it back. Plain ES modules, no build step for hosts, no dependencies (the
engine's WebAssembly is built in `engine-sparrow/` and committed, inlined, in `src/sparrow/`).

Used by FRCDesignApp (a vendored copy) and meant for the 4481 CAM tools page as well.

The packer is **sparrow** (Jeroen Gardeyn, MIT) on **jagua-rs** (Jeroen Gardeyn, MPL-2.0), run as WebAssembly; see
"The sparrow engine" below and `THIRD-PARTY.md`. Where WebAssembly can't run (a content security policy without
`wasm-unsafe-eval`), it falls back to SVGnest's method (Jack Qiao, MIT): no-fit polygons and a genetic algorithm. `src/vendor/` holds
SVGnest's `geometryutil.js` and `placementworker.js` and the Clipper library it uses (Angus Johnson, Boost Software
License; its notice is at the top of `clipper.js`). Each vendored file starts with a short note saying what was changed
to load it as an ES module.

## The FeatureScripts

`featurescript/` holds Nest and Sheet layout, the Onshape features that export parts in this format and apply the
layouts back: the source, its tests (run with fsrun, a local FeatureScript runner) and the PDF. They are published in
Nest's Onshape document,
https://cad.onshape.com/documents/c45956bd159c37926df1355b/w/b8cd47e74af2b458c63496aa/e/ccca6e0608827dc2613bed91 :
this repo and that document are the two places they live; the files here are what is uploaded there.

## Website

https://itsjupiter21.github.io/nest-pack/ : paste the export from Nest's External tab (or open Nest's Link,
`#nest=<export>`), nest it, and copy the layout back into Nest. Everything runs in the browser. The page is
`index.html` and `site/` (`demo.json` and `demo-texas.json`: the demos; Texas and Long Island are US Census Bureau outlines, public domain) in this repo, served by GitHub Pages from `master` (root); it loads `src/` as it is, so the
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
  tried at quarter turns, and every fourth pass in 45° steps; a part whose box fits the sheet at no quarter turn also
  gets the angle where it fits best (to 0.5°), in every pass, so a plate that only fits on the slant still goes on.
- **Parts in holes** (sparrow engine; `startNesting`'s `partsInHoles`, the engine's `pack(data, { fillHoles: true })`): before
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

## API (`src/index.js`, types in `src/index.d.ts`)

```js
import { parseExport, startNesting, checkLayout } from "nest-pack";

const { data, error } = parseExport(exportText);
const run = startNesting(data, { onBest: ({ layout, sheets }) => show(layout), quietMs: 60000 });
// run.stop() whenever; run.done resolves with { layout, sheets, tooBig, tries, stopped, none }.
```

- `startNesting(data, { onBest, onProgress, quietMs, seed, workers, createWorker, partsInHoles })`: the entry point for hosts.
  Starts `workers` module workers in all (default: the cores but one, at least 2; `helpers` is the older way to say `workers − 1`), joined by
  MessagePorts, so no worker starts another. It stops by itself after `quietMs` (default 60 s) without a better layout.
  `createWorker: () => Worker` is for hosts whose bundler builds workers itself: give it a Worker of nest-pack's one
  worker file, `nest-pack/worker`. Without it, nest-pack starts that file from next to `index.js`.
  `partsInHoles: true` puts small parts in big parts' holes first (see Parts in holes above; default false). The page
  ticks it by default.
- `onFrame(frame)` (an option of `startNesting`): watch it work. One helper works out the watched pass while the others
  pack as they would (never the first pass: it gives the first layout), so it costs little; with no helper, every pass
  is watched, one at a time. `watching` (default true) says whether frames come from the start, and the run's
  `watch(on)` turns them on and off from the next pass sent. It sends every step of one pass at a time, faster than
  the eye (the page plays them back at its own pace):
  `{ pass, sheet, stage, part, layout }`. `stage` is
  `place` (copies put where they fit), `push` (a copy pushed in while sparrow's separator moves the others aside),
  `gave up` (the push failed: that copy waits for a later sheet) or `press` (the last sheet pressed towards x = 0);
  `part` is the id being pushed in. With parts in holes, the fill comes first, watched when watching is on from the start:
  stage `fill` (`part` went in a hole) or `full` (no room left for it), with
  `host`, `copy` and `inside` (how many are in it so far), the layout being that host copy on the first sheet with what
  is in its holes. Parts overlap in a frame while they are moved apart, so frames are for showing
  only: they are not checked, and never a layout for Onshape. The page's "Watch it work" uses it. Only the sparrow
  engine sends frames: where WebAssembly can't run, `canWatch()` is false and `onFrame` is left out (it packs as
  without it, on every worker). `canWatch()` tries on the page that calls it, so a page with a Content-Security-Policy
  needs `'wasm-unsafe-eval'` in its `script-src` (this page has it); the workers have their own policy.
- `pack(data, { onBest, onProgress, quietMs, maxTries, shouldStop, nfp, levels, tolerance })`: the same without workers
  (Node, tests). `levels` replaces `LEVELS`; `tolerance` packs at that one level only.
- `earlierSheets` (default `EARLIER_SHEETS`, 0.1): how much the earlier sheets' widths count against the last sheet's in the
  score; 1 is SVGnest's score. The earlier sheets are used whole, so the offcut that counts is the strip on the last one.
- `seed` (number or text): the search's random numbers come from it, so the same seed and parts give the same layouts
  at the same try counts, on any machine and helper count. Default: the parts and settings, so the same export always
  runs the same way; pass another seed for a different run. The page uses the pasted text as it is, so a space
  added anywhere gives another run. Only where it stops depends on time (`quietMs`, Stop).
- `checkLayout(data, layout, minGap?)` → `{ problems, placed, missing }`; `svg(data, placed, sheets)` draws it;
  `lastSheetUse(data, placed)` → `{ sheet, covered, used, free }`: on the last sheet, the share of the area inside the
  margins the parts' outlines cover, the share of its width they reach to, and the mm left at its right.

### Stable API (`API_VERSION` 1)

So that a host (the 4481 page, FRCDesignApp, an extension) never has to change when the packing inside changes, nest-pack
keeps these the same within an `API_VERSION`:

- **The format** in and out: `nest-layout 3`, `nest-layout 4` (no-go zones, a limit on the sheets) and the layout above.
- **`startNesting`**: its options, the `onBest` fields `layout`, `sheets`, `tries`, `tooBig`, the `onProgress` fields
  `tries`, `rejected`, and what `done` and `stop()` give. Every layout it hands over has passed `checkLayout`. That
  check runs outside the packing engine (`src/run.js`), so no engine can skip it.
- **One worker file**, `nest-pack/worker`. How many workers do what is nest-pack's business, and the file holds the
  whole engine, so a host bundles it once. An engine never needs other files (WASM would be inlined).
- `parseExport`, `checkLayout`, `lastSheetUse`, `svg`, `MAX_LAYOUT_TEXT`, `FORMAT`, `FORMAT_ZONES`, and the types `ExportData`,
  `Layout`, `Placement`, `PlacedPart`, `Point`, `Best`, `Progress`, `NestResult`, `NestOptions`.
- **Seeds:** the same seed, data and nest-pack version give the same run. A new engine may run other tries for
  the same seed.

What belongs to today's engine (sparrow's, with SVGnest's as the fallback, `src/engine.js`) and may change with it:
`pack` and its options (`maxTries`, `nfp`, `levels`, `tolerance`, `earlierSheets`), `LEVELS`, `QUIET`,
`EARLIER_SHEETS`, extra `onBest` fields such as `tolerance` and `engine` ("sparrow" when sparrow gave the layout), and
the geometry helpers below. A new engine replaces `src/engine.js`, keeps the shape it
describes (`pack` plus `tasks` for the helpers), and needs no change in any host.

**Hosts that share the page** (inside Onshape, next to a 3D view): pass a `workers` below the core count, for example
half the cores. The default leaves one core free, which suits the nest-pack page, where nesting is the only job.

For other tools that only need the geometry:

- `splineAt(spline, u)` → `{ x, y }`: an exported B-spline (rational or not) at u from 0 to 1.
- `loopPolygon(loop, { tol, keepArcs, hole })` → `[{ x, y, b }]`: one exported loop (flat triples) as a polygon that
  holds the part, at most `tol` mm outside it (default 0.001). `keepArcs` keeps arcs as bulges `b`; `hole` says which way
  round it should run. Throws an Error naming what is wrong.
- `partLoops(part, "coarse" | "dense" | tolerance)` → `{ outline, holes }`, both of the above for a whole part (cached);
  `sampleLoops(part, count)` points along the true curves; `place(loop, angle, x, y, flip, w)`, `mirrorLoop`, `area`,
  `box`, `gap`, `gapEveryPiece` (the same answer, slowly, for tests).

Bundling: Vite picks up the worker from the literal `new Worker(new URL("./worker.js", import.meta.url), { type: "module" })`
in `index.js`; a page without a bundler can load `src/index.js` as it is. Other bundlers (esbuild, a browser extension):
build `nest-pack/worker` as an entry of its own and pass `createWorker: () => new Worker(<its URL>, { type: "module" })`
(or a classic worker, if the bundle is an IIFE).

## Tests

- `npm test` (`node --test test/*.test.js`): the reader (polygons hold the part, against brute force, for arcs past
  a half circle, rational splines, a spline with a corner at a double knot, a periodic spline hole given the wrong way
  round), the checker (Nest's own layout and Sheet layout's teardrop sample pass; broken ones, wrong checks, settings
  and flips are caught; a flip matches x → w − x), growth, the packer (bounded tries), and `gap` against
  `gapEveryPiece` on 1500 random pairs from Nest's own v3 exports and the synthetic parts, a disc often inside a hole. The worker shell (`host.test.js`): a fake engine's broken layout never reaches the host,
  and the engine's tasks go through the host's runner.
- `npm run test:browser` (`node test/browser-run.js`, then with `factory`: the host's `createWorker` and `workers`): runs
  `startNesting` in headless Chromium (`chromium-browser`),
  with real module workers, and checks the layout it gives.
- `python3 test/site_test.py chromium` (or `firefox`; needs the `websockets` package): the website in a real browser,
  served from this repo: the messages, a pack of Sean's plates that passes the check, Stop, and a `#nest=` Link.
  `--url https://itsjupiter21.github.io/nest-pack/` tries the live page instead.

The fixtures `sample-*.json` are the 4481 page's "nest-layout 2" samples (read as v3 by `test/helpers.js`);
`external-sample-teardrop-*.json` come from `featurescript/doc/`.
