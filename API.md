# Using nest-pack in your own tool

nest-pack packs flat parts onto sheets, in the browser, in web workers. You give it an [export](FORMAT.md#the-export), it gives
back better and better [layouts](FORMAT.md#the-layout). This file is the whole public API. The
[nest-pack page](https://itsjupiter21.github.io/nest-pack/) uses only what is promised here, so your tool can do all that it does.

- [Quick start](#quick-start) · [Installing](#installing) · [What stays the same](#what-stays-the-same)
- [`parseExport`](#parseexport) · [`startNesting`](#startnesting) · [`checkLayout`](#checklayout) · [`svg`](#svg) · [`lastSheetUse`](#lastsheetuse) · [`canWatch`](#canwatch)
- [Watching it work](#watching-it-work) · [Without workers](#without-workers) · [Everything else](#everything-else) · [Common problems](#common-problems)

The parts and layouts themselves are described in [`FORMAT.md`](FORMAT.md). Types are in [`src/index.d.ts`](src/index.d.ts).

## Quick start

A whole page, with `src/` next to it, on any web server (opened as a file, a page can't load modules):

```html
<!DOCTYPE html>
<meta charset="utf-8">
<textarea id="export"></textarea>
<button id="nest">Nest</button> <button id="stop">Stop</button>
<p id="state"></p>
<div id="view"></div>
<textarea id="layout" readonly></textarea>
<style>.sheet, .margin { fill: none; stroke: gray } .part { fill: peachpuff; stroke: chocolate }</style>
<script type="module">
  import { parseExport, startNesting, checkLayout, svg } from "./src/index.js";
  const $ = (id) => document.getElementById(id);
  let run = null;

  $("nest").onclick = async () => {
    run?.stop();
    const { data, error } = parseExport($("export").value);
    if (error) { $("state").textContent = error; return; }

    const mine = run = startNesting(data, {
      onBest({ layout, sheets }) {
        $("view").innerHTML = svg(data, checkLayout(data, layout).placed, sheets);
        $("layout").value = JSON.stringify(layout);
      },
      onProgress({ tries }) { $("state").textContent = `${tries} tries`; },
    });
    try {
      const { layout, sheets, none } = await mine.done;
      if (run !== mine) return;                       // another run was started meanwhile
      $("state").textContent = none ? "No part fits on the sheet." : !layout ? "Stopped before the first layout." :
        `${layout.placements.length} parts on ${sheets} ${sheets === 1 ? "sheet" : "sheets"}`;
    } catch (e) {
      $("state").textContent = `Nesting failed: ${e.message}`;
    }
  };
  $("stop").onclick = () => run?.stop();
</script>
```

The first layout comes within seconds, better ones after it. It ends by itself after a minute without a better one, or when you call `stop()`.

## Installing

Plain ES modules, no dependencies, MIT (keep the licence files, [`THIRD-PARTY.md`](THIRD-PARTY.md) included, with your copy).

- **Copy it:** take `src/` as it is, all of it, and import `src/index.js`. No build step. Write down which version you took.
- **npm, from GitHub:** `npm install github:ItsJupiter21/nest-pack#<tag>`, then `import { startNesting } from "nest-pack"`.

**Bundlers.** The packing runs in one worker file, `nest-pack/worker` (`src/worker.js`), with the engine's WebAssembly inside it;
there is nothing else to copy.

- **Vite** finds the worker by itself.
- **Others** (esbuild, a browser extension): build `nest-pack/worker` as an entry of its own, and say how to start it:
  `startNesting(data, { createWorker: () => new Worker(workerUrl, { type: "module" }) })`. Leave `type` out if your bundle is a classic script.

**Content security policy.** Allow `'wasm-unsafe-eval'` in `script-src`, and the worker's address in `worker-src`. Without WebAssembly,
nest-pack falls back to an older, weaker packer, which can't do no-go zones or a sheet limit.

## What stays the same

Everything up to [Everything else](#everything-else) is stable: it keeps its name, its arguments and its meaning for as long as `API_VERSION`
(exported, now **1**) is the same, even when the packing engine is replaced. New optional settings and new fields may be added,
so ignore fields you don't know. The formats have [versions of their own](FORMAT.md#the-export).

Not promised: which layouts you get (a new version may pack differently), how fast, the text of messages, and what is under
Everything else.

## parseExport

`parseExport(text)` → `{ data }` or `{ error }`

Reads an export: JSON text, or the object itself. `error` is a sentence to show to the user; it never throws. Pass `data` to the
other functions as it is, and don't change it.

It reads `nest-layout 3` and `nest-layout 4`, exported as `FORMAT` and `FORMAT_ZONES` (3 is being deprecated: new features write 4), and at most 1000 copies in all (`MAX_COPIES`).

## startNesting

`startNesting(data, options?)` → `{ done, stop(), watch(on) }`

Starts packing in workers and returns at once. All options are optional:

| Option | Default | |
| --- | --- | --- |
| `onBest(best)` | | Called for every better layout. |
| `onProgress(progress)` | | Called as tries finish: `{ tries, rejected }`. |
| `quietMs` | 60000 | Ends after this many ms without a better layout. `Infinity`: only `stop()` ends it. |
| `workers` | the cores but one, at least 2 | How many workers in all. One hands out the work, the others pack. Use fewer when your page has other work to do, such as a 3D view. 1 works too (that worker packs alone and hands out nothing), but isn't recommended: keep at least 2. |
| `partsInHoles` | `false` | Put small parts in the holes of big ones. |
| `seed` | from the parts and settings | A number or text. The same seed, parts and version try the same things in the same order; only when it stops depends on time. Give another seed for another run. |
| `createWorker()` | nest-pack's own file | Gives a new Worker of `nest-pack/worker` ([bundlers](#installing)). Called once per worker. |
| `onFrame`, `watching` | | [Watching it work](#watching-it-work). |

`helpers` (`workers` − 1) is deprecated: it still works, but use `workers`.

**`best`**, what `onBest` gets:

| Field | |
| --- | --- |
| `layout` | The [layout](FORMAT.md#the-layout), ready for `JSON.stringify`. It has passed `checkLayout`. |
| `sheets` | How many sheets it uses. |
| `tries` | How many tries so far. |
| `tooBig` | The ids of parts that fit on no sheet at any allowed angle. |

**`done`** is a promise. It gives `{ layout, sheets, tooBig, tries, stopped, none }`: the last best, and

- `stopped`: `true` if `stop()` ended it.
- `none`: `true` if no part fits on the sheet. `layout` is then `null`.
- `layout` is also `null` when it was stopped before the first layout.

`done` rejects with an Error when a worker can't start or fails, or when a job needs WebAssembly and it can't run. `startNesting` itself doesn't throw.

**`stop()`** ends the workers right away, and `done` gives the best so far. Calling it twice, or after the end, does nothing.

**Copies without a place.** A layout can leave copies out: they are too big, or `maxSheets` was reached. Nothing is thrown, so tell
the user: `checkLayout(data, layout).missing` lists them.

## checkLayout

`checkLayout(data, layout, minGap?)` → `{ problems, placed, missing }`

Checks any layout, nest-pack's or not, against [the rules](FORMAT.md#what-a-layout-must-keep-to), measured on the true curves. `layout` is an
object (`JSON.parse` a text first) or just its list of placements. `minGap` asks for another distance than the export's.

- `problems`: sentences, one per broken rule. Empty: the layout is good.
- `placed`: every placed copy, for drawing: `{ id, copy, sheet, x, y, angle, flip, outline, holes, box }`. `outline` and `holes` are on the
  sheet, as lists of `{ x, y, b }` (`b`: the bulge of the piece starting there, 0 for a line); splines come as short lines. `box` is `{ x0, y0, x1, y1 }`.
- `missing`: `{ id, count }` for each part with copies left out.

nest-pack's own layouts are already checked; you call this for `placed` and `missing`. It also works in Node.

`MAX_LAYOUT_TEXT` (100000) is the longest layout text the Onshape features take; a longer one is a problem too.

## svg

`svg(data, placed, sheets, from?)` → text

Draws the sheets as SVG, one `<svg>` per sheet, ready for `innerHTML` (names are escaped). `placed` comes from `checkLayout`; `[]` draws empty
sheets. `from` (default 0) is which sheet the first one drawn is, for its no-go zones.

Sizes are in mm by `viewBox`, so the picture fills its container. Style it yourself with these classes: `sheet`, `margin`, `zone`, `part`
(with `k0` to `k5`, a colour per kind of part), `sheetname`, `label`.

## lastSheetUse

`lastSheetUse(data, placed)` → `{ sheet, covered, used, free, efficiency }`, or `null` with nothing placed

How full it is. `efficiency` (0 to 1) is for the whole layout: the parts' area over the sheet area used, without no-go zones and without the free strip at
the end of the last sheet. The others are about the last sheet: its number, the share of its area covered, the share of its width used, and the mm free at its right.

## canWatch

`canWatch()` → `true` or `false`

Whether WebAssembly runs on this page. If not, `onFrame` is ignored, and no-go zones and `maxSheets` can't be packed: say so before you start.
(The workers have their own content security policy; if only theirs is stricter, `done` rejects.)

## Watching it work

Give `onFrame` to show the packing as it happens. One worker does the watched pass and the others pack as usual, so it costs little.

`onFrame(frame)` gets `{ pass, sheet, stage, part, layout }`: which pass, which sheet is being filled, what is happening, the id of the part it happens to (or
`null`), and the parts where they are now.

| `stage` | |
| --- | --- |
| `place` | Parts are put where they fit. |
| `push` | A part is pushed in and the others move aside. |
| `gave up` | That didn't work; the part waits for a later sheet. |
| `press` | The last sheet is pressed together. |
| `fill`, `full` | With `partsInHoles`: `part` went into a hole, or no more fit. Also has `host`, `copy` and `inside`: whose hole, which copy, and how many are in it. |

- **`frameSvg(data, frame)`** → text: the sheet being filled, drawn as [`svg`](#svg) does. Parts that overlap also get the class `hot`, and a `clash`
  path, red unless you style it, lies over where they do.
- **A frame's `layout` is only for showing.** Parts overlap in it.
- Frames come faster than you can draw: keep the latest and draw it in `requestAnimationFrame`.
- `watching: false` starts without frames; the run's `watch(true)` and `watch(false)` switch them, from the next pass on.
- Expect new stages in later versions.

## Without workers

In Node, or inside a worker of your own, `pack(data, options)` packs on one thread with the same engine. It isn't part of the stable API.

- `onBest`, `onProgress`, `quietMs`, `seed` and `partsInHoles` are as for [`startNesting`](#startnesting). Every layout `onBest` gets has passed `checkLayout`.
- `maxTries` ends it after so many tries, and `shouldStop()`, asked after every try, when it gives `true`.
- It gives a promise of `{ best, tries, tooBig, none }`, with `best` `{ layout, sheets }` or `null`. It rejects when a job with no-go zones or `maxSheets` can't run
  because there is no WebAssembly.
- It keeps its thread busy until it ends, so don't call it on a page.
- The first call loads the engine (2 MB, about 0.2 s once it is there). `quietMs` counts from after that; leave the first call out when you time it.

```js
import { parseExport, pack } from "nest-pack";

export async function nest(text, maxTries = 10) {
  const { data, error } = parseExport(text);
  if (error) throw new Error(error);
  const { best } = await pack(data, { maxTries });
  return best && best.layout;                         // null: no part fits
}
```

## Everything else

The other exports are there to use, but **may change in any version**. If you need one of them to stay, ask.

| | |
| --- | --- |
| `partLoops(part, kind)` | A part's `{ outline, holes }` as polygons that hold all of it. `kind`: `"coarse"` (within `COARSE`, 0.1 mm), `"dense"` (within `DENSE`, 0.001 mm, arcs kept) or a tolerance. |
| `loopPolygon(loop, { tol, keepArcs, hole })` | The same for one loop. Throws when the loop is wrong. |
| `sampleLoops(part, count)` | Points on the true curves. |
| `splineAt(spline, u)` | A point of a spline, u from 0 to 1. |
| `place(loop, angle, x, y, flip, w)`, `mirrorLoop(loop, w)` | A polygon turned over, turned and moved as a layout says. |
| `area(loop)`, `box(loop)` | Of a polygon, arcs included. |
| `gap(a, b, limit)`, `gapEveryPiece(a, b)` | The distance between two placed parts; the second is slow, for tests. |
| `allowedAngles(part)`, `angleAllowed(part, angle)` | Which angles are tried, and whether one is allowed. |
| `pack`, `QUIET`, `LEVELS`, `EARLIER_SHEETS` | Packing without workers ([above](#without-workers)) and its defaults. Its options `levels`, `tolerance` and `nfp` are for the fallback packer, and `earlierSheets` (0.1) is how much the earlier sheets count in its score. |
| `engine`, `tolerance` in `best` | Which engine gave the layout, and at which tolerance. |

Files under `src/` other than `index.js` and `worker.js` are internal.

## Common problems

| | |
| --- | --- |
| The page does nothing at all | It was opened as a file. Use a web server. |
| `done` rejects at once | The worker didn't load: a bundler that didn't build it (`createWorker`), `worker-src`, or `src/` on another site than your page (a worker must come from the page's own). |
| It packs, but badly and slowly | No WebAssembly: `canWatch()` is `false`. Allow `'wasm-unsafe-eval'`. |
| "0 tries" for a long time | The worker file is about 2 MB. Serve it compressed and let the browser cache it: every worker loads it. |
| Parts are missing | Too big, or `maxSheets` reached: see `missing`. |
| The page is slow while it packs | Pass fewer `workers`. |
| A `nest-layout 4` export is refused | Your copy of nest-pack is older than no-go zones. Update it. |
