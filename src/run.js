// The worker shell around the engine. Every layout the engine gives is checked here, whatever the engine, so a layout
// that fails checkLayout never leaves nest-pack.
import { checkLayout } from "./check.js";

/** Runs one packing: post({ type: "best" | "progress" | "done", ... }) for the host. */
export async function runMain({ engine, data, quietMs, seed, run, helpers, post, frames, watching, partsInHoles }) {
  let rejected = 0;
  const result = await engine.pack(data, {
    quietMs,
    seed,
    run,
    ...(partsInHoles ? { fillHoles: true } : {}),
    helpers,
    onBest: (best) => {
      const problems = checkLayout(data, best.layout).problems;
      if (problems.length) {
        rejected++;
        console.warn("nest-pack: the engine gave a layout that fails the check", problems);
        return;
      }
      post({ type: "best", ...best });
    },
    onProgress: (progress) => post({ type: "progress", ...progress, rejected: (progress.rejected || 0) + rejected }),
    // (watching it work: the engine's frames, from one pass at a time while watching() says so; not checked: parts
    // overlap in them while they are moved apart)
    ...(frames ? { onFrame: (frame) => post({ type: "frame", frame }), watching } : {}),
  });
  post({ type: "done", tries: result.tries, tooBig: result.tooBig, none: result.none });
}
