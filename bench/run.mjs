// Runs one engine on one job for a fixed time and records its best layout at the given times.
//   node bench/run.mjs <job.json> <engine> [--seconds 60] [--at 10,30,60] [--seed 1]
// engine: svgnest (nest-pack's pack(), one thread) or sparrow (engine-sparrow's native runner, one thread; build it with
// cargo build --release in engine-sparrow). Prints one JSON line:
//   { job, engine, seed, parts, copies, at: [{ s, sheets, used, covered, ok, tries }], nfpDoneS, tooBig }
// "used" is how far across the last sheet the parts reach (0–1), "covered" how much of its inside their outlines cover.
import { readFileSync } from "node:fs";
import { basename } from "node:path";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { parseExport, checkLayout, lastSheetUse, partLoops, allowedAngles } from "../src/index.js";
import { pack } from "../src/packer.js";

const args = process.argv.slice(2);
const opt = (name, fallback) => { const i = args.indexOf(`--${name}`); return i < 0 ? fallback : args[i + 1]; };
const [jobFile, engine] = args.filter((a, i) => !a.startsWith("--") && !(i > 0 && args[i - 1].startsWith("--")));
const seconds = Number(opt("seconds", "60"));
const marks = opt("at", "10,30,60").split(",").map(Number).filter((s) => s <= seconds);
const seed = opt("seed", "1");

const { data, error } = parseExport(readFileSync(jobFile, "utf8"));
if (error) throw new Error(error);
const copies = data.parts.reduce((s, p) => s + p.copies, 0);
const t0 = performance.now();
const elapsed = () => (performance.now() - t0) / 1000;
const bests = [];                                   // { s, layout, sheets, tries }

function score(layout) {
  const { problems, placed, missing } = checkLayout(data, layout);
  const last = lastSheetUse(data, placed);
  return { ok: problems.length === 0 && missing.length === 0, problems: problems.length, missing: missing.length, used: last ? +last.used.toFixed(4) : null, covered: last ? +last.covered.toFixed(4) : null };
}

let result;
if (engine === "svgnest") {
  const deadline = t0 + seconds * 1000;
  result = await pack(data, {
    seed,
    quietMs: Infinity,
    shouldStop: () => performance.now() > deadline,
    onBest: ({ layout, sheets, tries }) => bests.push({ s: elapsed(), layout, sheets, tries }),
  });
} else if (engine === "sparrow") {
  // one run for all the time: the engine has no "best so far" yet, so its layout counts at every mark after it ends
  const bin = fileURLToPath(new URL("../engine-sparrow/target/release/nest-sparrow", import.meta.url));
  const request = {
    sheet: data.settings.sheet,
    distance: data.settings.distance,
    seconds,
    seed: Number(seed),
    workers: 1,
    parts: data.parts.map((p) => ({ outline: partLoops(p, 0.1).outline.map((q) => [q.x, q.y]), w: p.w, copies: p.copies, angles: allowedAngles(p), flip: p.up === "any" })),
  };
  const answer = JSON.parse(execFileSync(bin, [], { input: JSON.stringify(request), maxBuffer: 1 << 28 }).toString());
  const copy = new Map();
  const placements = answer.placements.map((q) => {
    const part = data.parts[q.part];
    const c = copy.get(part.id) ?? 0;
    copy.set(part.id, c + 1);
    return { id: part.id, copy: c, sheet: q.sheet, x: q.x, y: q.y, angle: q.angle, ...(q.flip ? { flip: true } : {}), check: part.check };
  });
  bests.push({ s: elapsed(), layout: { settings: data.settings, placements }, sheets: answer.sheets, tries: answer.rounds.length });
  result = { tooBig: [], rounds: answer.rounds, unplaced: answer.unplaced.length };
} else {
  throw new Error(`unknown engine ${engine}`);
}

const at = marks.map((s) => {
  const b = engine === "sparrow" ? bests.at(-1) : bests.filter((x) => x.s <= s).at(-1);
  return b ? { s, sheets: b.sheets, tries: b.tries, ...score(b.layout) } : { s, sheets: null };
});
const first = bests[0];
console.log(JSON.stringify({ job: basename(jobFile, ".json"), engine, seed, parts: data.parts.length, copies, firstS: first ? +first.s.toFixed(2) : null, at, tooBig: result?.tooBig?.length ?? 0, ...(result?.rounds ? { rounds: result.rounds, unplaced: result.unplaced } : {}), ...(bests.length ? { problems: checkLayout(data, bests.at(-1).layout).problems.slice(0, 3) } : {}), endS: +elapsed().toFixed(1) }));
