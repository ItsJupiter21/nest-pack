// The packing engine behind startNesting: swap this module to change how nest-pack packs. Nothing outside nest-pack
// sees it. An engine gives
//   pack(data, { seed, quietMs, shouldStop, run, helpers, onBest, onProgress }) -> { tries, tooBig, none }
//     run(task, payload) -> Promise: one of its tasks, worked out on a helper worker (or here when there is none);
//     helpers: how many helper workers there are; onBest({ layout, sheets, tries, tooBig, ... }) for every better layout;
//   tasks: { name: (payload) => result }, the jobs its helper workers run.
// It must be self-contained in the worker bundle: no files a host would have to copy (inline WASM, if any).
// worker.js checks every layout it gives before it leaves nest-pack.
//
// The engine is sparrow's (sparrow.js, WebAssembly); where WebAssembly can't run (a content security policy without
// wasm-unsafe-eval), SVGnest's (packer.js), as before.
import { outerNfp } from "./shapes.js";
import { pack as svgnest } from "./packer.js";
import * as sparrow from "./sparrow.js";

export function pack(data, options) {
  if (!sparrow.ready() && (data.settings.keepOut?.length || data.settings.maxSheets)) {
    throw new Error("No-go zones and a sheet limit need WebAssembly, which can't run here.");
  }
  return sparrow.ready() ? sparrow.pack(data, options) : svgnest(data, options);
}

/** Where the frames of the next solves with `watch: true` go (null: none): one sink at a time. */
export const watch = (sink) => sparrow.watch(sink);

export const tasks = { nfp: ({ A, B }) => outerNfp(A, B), solve: (req) => sparrow.solve(req), fill: (data) => sparrow.holesPlan(data) };
