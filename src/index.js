// nest-pack: packs the parts of Onshape's Sheet layout export (format "nest-layout 3") onto sheets, in web workers,
// and checks layouts before they go back. See README.md.

export { FORMAT, MAX_COPIES, COARSE, DENSE, parseExport, partLoops, sampleLoops, mirrorLoop, loopPolygon, splineAt, allowedAngles, angleAllowed } from "./format.js";
export { checkLayout, lastSheetUse, place, gap, gapEveryPiece, area, box, MAX_LAYOUT_TEXT } from "./check.js";
export { pack, QUIET, LEVELS, EARLIER_SHEETS } from "./packer.js";
export { svg } from "./draw.js";

/**
 * Packs a parsed export in web workers: one runs the genetic algorithm, `helpers` more work out no-fit polygons
 * (default: the cores but one). Callbacks: onBest({ layout, sheets, tries, tooBig }), onProgress({ tries,
 * rejected }). Gives { stop(), done }: done resolves with the last best ({ layout, sheets, tooBig, tries, stopped,
 * none }) when the packing stops by itself or stop() is called, and rejects when the worker breaks.
 */
export function startNesting(data, { onBest, onProgress, quietMs, helpers, seed } = {}) {
  const cores = (typeof navigator !== "undefined" && navigator.hardwareConcurrency) || 4;
  const count = helpers ?? Math.max(1, cores - 1);
  const main = new Worker(new URL("./pack-worker.js", import.meta.url), { type: "module" });
  const helperWorkers = [];
  const ports = [];
  for (let i = 0; i < count; i++) {
    const helper = new Worker(new URL("./nfp-worker.js", import.meta.url), { type: "module" });
    const channel = new MessageChannel();
    helper.postMessage({ port: channel.port1 }, [channel.port1]);
    helper.onerror = () => {
      helper.terminate();
      main.postMessage({ type: "lost", helper: i });
    };
    ports.push(channel.port2);
    helperWorkers.push(helper);
  }
  let best = null, tries = 0, tooBig = [];
  let finish, fail;
  const done = new Promise((resolve, reject) => { finish = resolve; fail = reject; });
  const end = () => { main.terminate(); helperWorkers.forEach((h) => h.terminate()); };
  main.onmessage = (event) => {
    const m = event.data;
    if (m.type === "best") {
      best = m; tries = m.tries; tooBig = m.tooBig;
      if (onBest) onBest(m);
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
  main.postMessage({ data, quietMs, seed, ports }, ports);
  return {
    done,
    stop() {
      end();
      finish({ layout: best ? best.layout : null, sheets: best ? best.sheets : 0, tooBig, tries, stopped: true, none: false });
    },
  };
}
