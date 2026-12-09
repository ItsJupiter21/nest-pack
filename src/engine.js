// The packing engine behind startNesting: swap this module to change how nest-pack packs. Nothing outside nest-pack
// sees it. An engine gives
//   pack(data, { seed, quietMs, shouldStop, run, onBest, onProgress }) -> { tries, tooBig, none }
//     run(task, payload) -> Promise: one of its tasks, worked out on a helper worker (or here when there is none);
//     onBest({ layout, sheets, tries, tooBig, ... }) for every better layout;
//   tasks: { name: (payload) => result }, the jobs its helper workers run.
// It must be self-contained in the worker bundle: no files a host would have to copy (inline WASM, if any).
// worker.js checks every layout it gives before it leaves nest-pack.
import { outerNfp } from "./shapes.js";
export { pack } from "./packer.js";

export const tasks = { nfp: ({ A, B }) => outerNfp(A, B) };
