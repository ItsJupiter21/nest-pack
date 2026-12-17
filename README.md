# nest-pack

The nesting engine behind [nest-bench](https://nest.spunwave.com), the Nest feature for Onshape and FRCShaper: it
packs flat parts onto sheets for CNC, laser cutting and 3D printing, in the browser.

**[Quick demo](https://nest.spunwave.com/#arm)** · [nest-bench](https://github.com/ItsJupiter21/nest-bench) ·
[Nest FeatureScript for Onshape](https://cad.onshape.com/documents/c45956bd159c37926df1355b/w/b8cd47e74af2b458c63496aa/e/ccca6e0608827dc2613bed91)

nest-pack uses [sparrow](https://github.com/JeroenGar/sparrow), run as WebAssembly: an iterative nester that keeps
improving the layout until it is stopped. It runs in web workers on your own computer, and checks every layout before
handing it back.

## Features

- **Exact parts:** lines, arcs and splines as drawn, not meshes, so curved parts fit closely and margins and gaps
  are measured exactly.
- **Every layout checked:** margins, gaps, grain, turning over and copies, before it is used.
- **Parts in holes,** as deep as the holes allow (a small gear in a big gear in a plate's ring).
- **Grain and turning over:** each part's allowed angles, and whether it may be flipped.
- **No-go zones:** part-used sheets, clamps, or a sheet of any shape.
- **Common-line cutting:** two parts' straight edges lined up so that one cut does both.
- **DXF out,** with kerf compensation for lasers.
- **No dependencies, no build step:** plain ES modules. Where WebAssembly isn't allowed, it falls back to SVGnest.

## Use it

- **In the browser:** [nest-bench](https://nest.spunwave.com) for files (DXF, SVG, STEP, 3MF, ...), or the plain page
  at https://itsjupiter21.github.io/nest-pack/ for a Nest export.
- **In Onshape:** the Nest and Sheet layout features in [`featurescript/`](featurescript/), published in
  [Nest's document](https://cad.onshape.com/documents/c45956bd159c37926df1355b/w/b8cd47e74af2b458c63496aa/e/ccca6e0608827dc2613bed91).
- **In your own tool:** a stable API ([`API.md`](API.md)); parts go in as [`FORMAT.md`](FORMAT.md) describes.

```js
import { parseExport, startNesting } from "nest-pack";

const { data, error } = parseExport(exportText);
const run = startNesting(data, { onBest: ({ layout, sheets }) => show(layout) });
// run.stop() whenever; run.done gives the last best.
```

## Development

```
npm test               # in Node
npm run test:browser   # in headless Chromium
```

How it works inside, the website and all the tests: [`docs/HOW-IT-WORKS.md`](docs/HOW-IT-WORKS.md).

## Licence

MIT. The engine is sparrow (Jeroen Gardeyn, MIT) on jagua-rs (Jeroen Gardeyn, MPL-2.0); the fallback is SVGnest
(Jack Qiao, MIT) with Clipper (Angus Johnson, Boost Software License). Every notice is in
[`THIRD-PARTY.md`](THIRD-PARTY.md).
