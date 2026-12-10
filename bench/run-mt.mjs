// node bench/run-mt.mjs <job.json> <svgnest|sparrow> [--workers N] [--seconds 60] [--at 5,10,30,60] [--seed 1]
// Packs as a host would: one main thread and N - 1 helper threads (worker_threads, default: the cores - 1 in all), the
// engine's tasks sent round them. Prints one JSON line: when each better layout came, and the best at each mark.
import { readFileSync } from "node:fs";
import { cpus } from "node:os";
import { Worker } from "node:worker_threads";
import { parseExport, checkLayout, lastSheetUse } from "../src/index.js";
import { pack as svgnest } from "../src/packer.js";
import * as sparrow from "../src/sparrow.js";

const [file, engine, ...rest] = process.argv.slice(2);
const opt = (name, d) => { const i = rest.indexOf(`--${name}`); return i < 0 ? d : rest[i + 1]; };
const workers = Number(opt("workers", Math.max(2, cpus().length - 1)));
const seconds = Number(opt("seconds", 60));
const marks = opt("at", "5,10,30,60").split(",").map(Number);
const seed = Number(opt("seed", 1));
const { data, error } = parseExport(readFileSync(file, "utf8"));
if (error) throw new Error(error);

const helpers = [];
let job = 0;
const waiting = new Map();
for (let i = 0; i < workers - 1; i++) {
  const w = new Worker(new URL("./task-thread.mjs", import.meta.url));
  w.on("message", ({ id, result }) => { waiting.get(id)(result); waiting.delete(id); });
  helpers.push(w);
}
const run = (task, payload) => new Promise((done) => {
  const id = job++;
  waiting.set(id, done);
  helpers[id % helpers.length].postMessage({ id, task, payload });
});

const t0 = performance.now();
const elapsed = () => (performance.now() - t0) / 1000;
const bests = [];
const onBest = (b) => {
  const check = checkLayout(data, b.layout);
  const use = lastSheetUse(data, check.placed);
  bests.push({ s: +elapsed().toFixed(2), sheets: b.sheets, ok: !check.problems.length, missing: check.missing.reduce((n, m) => n + m.count, 0), used: use && +use.used.toFixed(3), covered: use && +use.covered.toFixed(3), efficiency: use && +use.efficiency.toFixed(3) });
};
const options = { seed, quietMs: Infinity, shouldStop: () => elapsed() >= seconds, onBest, run: helpers.length ? run : undefined, helpers: helpers.length };
const hard = setTimeout(() => finish("hard stop"), (seconds + 120) * 1000);
let result;
try {
  result = await (engine === "sparrow" ? sparrow.pack(data, options) : svgnest(data, options));
} finally {
  finish();
}
function finish(note) {
  clearTimeout(hard);
  const at = marks.map((s) => ({ s, ...(bests.filter((b) => b.s <= s).at(-1) || { sheets: null }) }));
  const copies = data.parts.reduce((n, p) => n + p.copies, 0);
  console.log(JSON.stringify({ job: file.split("/").pop().replace(".json", ""), engine, workers, seed, parts: data.parts.length, copies, firstS: bests[0]?.s ?? null, at, bests: bests.length, tries: result?.tries, endS: +elapsed().toFixed(1), ...(note ? { note } : {}) }));
  for (const h of helpers) h.terminate();
  process.exit(0);
}
