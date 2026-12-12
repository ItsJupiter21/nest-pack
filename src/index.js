// nest-pack: packs the parts of Onshape's Sheet layout export (format "nest-layout 4", or the older 3) onto sheets, in web workers,
// and checks layouts before they go back. How to use it: API.md.

export { FORMAT, FORMAT_ZONES, MAX_COPIES, COARSE, DENSE, parseExport, partLoops, sampleLoops, mirrorLoop, loopPolygon, splineAt, allowedAngles, angleAllowed } from "./format.js";
export { checkLayout, lastSheetUse, place, gap, gapEveryPiece, area, box, MAX_LAYOUT_TEXT } from "./check.js";
export { QUIET, LEVELS, EARLIER_SHEETS } from "./packer.js";
export { svg } from "./draw.js";
export { frameSvg } from "./frame.js";

/**
 * Packs on this thread (Node, or a worker of the host's own), with the same engine as startNesting: until quietMs passes without
 * a better layout, maxTries tries are done, or shouldStop() says so. Every layout onBest gets has passed checkLayout. Rejects when
 * a job with no-go zones or a sheet limit can't run because WebAssembly can't. partsInHoles as startNesting's.
 */
export async function pack(data, { partsInHoles, ...options } = {}) {
  // (loaded when asked for: the engine is 2 MB, and a page that packs in workers never needs it here)
  const engine = await import("./engine.js");
  return engine.pack(data, { ...options, ...(partsInHoles && canWatch() ? { fillHoles: true } : {}) });
}

/** The host API's version: what API.md promises. Bumped only when that changes. */
export const API_VERSION = 1;

/**
 * Whether watching it work (startNesting's onFrame) can run here: only the sparrow engine sends frames, and it needs
 * WebAssembly (off in some browsers' settings, or refused by a content security policy without wasm-unsafe-eval).
 */
export function canWatch() {
  try {
    return typeof WebAssembly === "object" && !!new WebAssembly.Module(new Uint8Array([0, 97, 115, 109, 1, 0, 0, 0]));
  } catch {
    return false;
  }
}

/**
 * Packs a parsed export in web workers. Options:
 *   onBest({ layout, sheets, tries, tooBig }) for every better layout (each has passed checkLayout);
 *   onProgress({ tries, rejected }); quietMs: stop after this long without a better layout; seed: see API.md;
 *   onFrame({ pass, sheet, stage, part, layout }): watch it work: every step of one pass at a time, faster than the
 *     eye (play them back), parts overlapping while they are moved apart (not checked: never for Onshape). One helper
 *     works out the watched pass while the others pack as they would, so it costs little (with no helper, every pass
 *     is watched, one at a time). Left out where canWatch() is false (then it packs as without it);
 *   watching: whether frames come from the start (default true when onFrame is given); watch(on) changes it;
 *   workers: how many workers in all (default: the cores but one, left for everything else, and at least 2; hosts that share the page should use fewer), helpers: the
 *     older way to say it (workers - 1);
 *   partsInHoles: put small parts in big parts' holes before packing (sparrow engine; SVGnest's packer ignores it):
 *     the holes are filled first and a part with parts in its holes is packed as one. Default false.
 *   createWorker: () => Worker, for hosts whose bundler builds workers itself: a Worker of nest-pack's one worker file
 *     ("nest-pack/worker"). Default: that file, next to this one.
 * Gives { stop(), watch(on), done }: done resolves with the last best ({ layout, sheets, tooBig, tries, stopped, none }) when the
 * packing stops by itself or stop() is called, and rejects when a worker breaks the run.
 */
export function startNesting(data, { onBest, onProgress, onFrame, watching = true, quietMs, seed, workers, helpers, createWorker, partsInHoles } = {}) {
  const cores = (typeof navigator !== "undefined" && navigator.hardwareConcurrency) || 4;
  if (onFrame && !canWatch()) onFrame = undefined;
  const total = workers ?? (helpers !== undefined ? helpers + 1 : Math.max(2, cores - 1));
  const count = Math.max(0, Math.floor(total) - 1);
  const make = createWorker || (() => new Worker(new URL("./worker.js", import.meta.url), { type: "module" }));
  const helperWorkers = [];
  const ports = [];
  let main;
  try {
    main = make();
    for (let i = 0; i < count; i++) helperWorkers.push(make());
  } catch (error) {
    // (a page opened as a file, or a worker file on another site: new Worker throws at once)
    for (const worker of [main, ...helperWorkers]) worker?.terminate();
    return { done: Promise.reject(error), watch() {}, stop() {} };
  }
  helperWorkers.forEach((helper, i) => {
    const channel = new MessageChannel();
    helper.postMessage({ role: "helper", port: channel.port1 }, [channel.port1]);
    helper.onerror = () => {
      helper.terminate();
      main.postMessage({ type: "lost", helper: i });
    };
    ports.push(channel.port2);
  });
  let best = null, tries = 0, tooBig = [];
  let finish, fail;
  const done = new Promise((resolve, reject) => { finish = resolve; fail = reject; });
  const end = () => { main.terminate(); helperWorkers.forEach((h) => h.terminate()); };
  main.onmessage = (event) => {
    const m = event.data;
    if (m.type === "best") {
      best = m; tries = m.tries; tooBig = m.tooBig;
      if (onBest) onBest(m);
    } else if (m.type === "frame") {
      if (onFrame) onFrame(m.frame);
    } else if (m.type === "progress") {
      tries = m.tries;
      if (onProgress) onProgress(m);
    } else if (m.type === "done") {
      end();
      finish({ layout: best ? best.layout : null, sheets: best ? best.sheets : 0, tooBig: m.tooBig, tries: m.tries, stopped: false, none: m.none });
    }
  };
  main.onerror = (event) => {
    end();
    fail(new Error(event.message || "The packing worker failed"));
  };
  main.postMessage({ role: "main", data, quietMs, seed, ports, frames: !!onFrame, watch: !!onFrame && !!watching, partsInHoles: !!partsInHoles }, ports);
  return {
    done,
    /** Frames (onFrame) on or off from the next pass sent; nothing without onFrame. */
    watch(on) {
      if (onFrame) main.postMessage({ type: "watch", on: !!on });
    },
    stop() {
      end();
      finish({ layout: best ? best.layout : null, sheets: best ? best.sheets : 0, tooBig, tries, stopped: true, none: false });
    },
  };
}
