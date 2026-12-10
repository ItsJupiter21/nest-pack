// Plate SVGs (one path each: the outline and its holes, as M/L/Z polylines) → a "nest-layout 3" export of line-only
// loops, for benchmarking engines on real plates. The plates stay outside this repo; only this script is tracked.
//
//   node bench/svg-to-export.mjs <svg folder> <out.json> [--units in|mm] [--tol 0.05] [--sheet 1000x600] [--margin 10]
//        [--distance 10] [--grain width|height|none] [--up any|fixed] [--fit]
//
// --fit leaves out the plates the sheet can't take inside its margins at 0, 90, 180 or 270 degrees.
// Loops are simplified by Douglas-Peucker at --tol mm (default 0.05): the export is then the part as the bench knows it.
import { readFileSync, writeFileSync, readdirSync, statSync } from "node:fs";
import { join, relative } from "node:path";
import { parseExport } from "../src/index.js";

const args = process.argv.slice(2);
const opt = (name, fallback) => {
  const i = args.indexOf(`--${name}`);
  return i < 0 ? fallback : args[i + 1];
};
const [src, out] = args.filter((a, i) => !a.startsWith("--") && !(i > 0 && args[i - 1].startsWith("--") && args[i - 1] !== "--fit"));
if (!src || !out) {
  console.error("usage: node bench/svg-to-export.mjs <svg folder> <out.json> [options]");
  process.exit(1);
}
const scale = opt("units", "in") === "in" ? 25.4 : 1;
const tol = Number(opt("tol", "0.05"));
const [sheetW, sheetH] = opt("sheet", "1000x600").split("x").map(Number);
const margin = Number(opt("margin", "10"));
const distance = Number(opt("distance", "10"));
const grain = opt("grain", "width");
const up = opt("up", "any");
const fit = args.includes("--fit");

const files = [];
const walk = (d) => {
  for (const n of readdirSync(d).sort()) {
    const p = join(d, n);
    if (statSync(p).isDirectory()) walk(p);
    else if (n.toLowerCase().endsWith(".svg")) files.push(p);
  }
};
walk(src);

/** The loops of an SVG's first path, in mm (SVG y down). */
function loopsOf(text) {
  const d = (text.match(/<path[^>]*\sd="([^"]+)"/) || [])[1];
  if (!d) return [];
  if (/[^MLZmlz\d\s.,eE+-]/.test(d)) throw new Error("only M, L and Z paths are read");
  const loops = [];
  let cur = null;
  for (const m of d.matchAll(/([MLZ])\s*([-+\d.eE]+)?[\s,]*([-+\d.eE]+)?/g)) {
    if (m[1] === "Z") {
      if (cur && cur.length > 2) loops.push(cur);
      cur = null;
      continue;
    }
    if (m[1] === "M" || !cur) cur = [];
    cur.push({ x: Number(m[2]) * scale, y: Number(m[3]) * scale });
  }
  if (cur && cur.length > 2) loops.push(cur);
  return loops;
}

/** Douglas-Peucker on a closed loop: every point stays within `t` of the result. */
function simplify(points, t) {
  const loop = points.concat([points[0]]);
  const keep = new Set([0, loop.length - 1]);
  let far = 1;
  for (let i = 1; i < points.length; i++) {
    if (Math.hypot(loop[i].x - loop[0].x, loop[i].y - loop[0].y) > Math.hypot(loop[far].x - loop[0].x, loop[far].y - loop[0].y)) far = i;
  }
  keep.add(far);
  const stack = [[0, far], [far, loop.length - 1]];
  while (stack.length) {
    const [from, to] = stack.pop();
    const a = loop[from], b = loop[to];
    let best = -1, at = -1;
    for (let i = from + 1; i < to; i++) {
      const p = loop[i], dx = b.x - a.x, dy = b.y - a.y, len = dx * dx + dy * dy;
      const u = len ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len)) : 0;
      const dist = Math.hypot(p.x - a.x - u * dx, p.y - a.y - u * dy);
      if (dist > best) { best = dist; at = i; }
    }
    if (best > t) {
      keep.add(at);
      stack.push([from, at], [at, to]);
    }
  }
  keep.delete(loop.length - 1);
  return [...keep].sort((p, q) => p - q).map((i) => loop[i]);
}

const area = (l) => l.reduce((s, p, i) => { const q = l[(i + 1) % l.length]; return s + p.x * q.y - q.x * p.y; }, 0) / 2;
const r3 = (v) => Math.round(v * 1000) / 1000;
const fits = (w, h) => {
  const W = sheetW - 2 * margin, H = sheetH - 2 * margin;
  return (w <= W && h <= H) || (h <= W && w <= H);
};

const parts = [];
const left = [];
const ids = new Set();
for (const file of files) {
  const raw = loopsOf(readFileSync(file, "utf8"));
  if (!raw.length) continue;
  const loops = raw.map((l) => simplify(l, tol)).filter((l) => l.length > 2 && Math.abs(area(l)) > 1e-6);
  const all = loops.flat();
  const x0 = Math.min(...all.map((p) => p.x)), x1 = Math.max(...all.map((p) => p.x));
  const y0 = Math.min(...all.map((p) => p.y)), y1 = Math.max(...all.map((p) => p.y));
  const w = r3(x1 - x0), h = r3(y1 - y0);
  let id = relative(src, file).replace(/\.svg$/i, "").replace(/[\\/]+/g, " / ");
  for (let n = 2; ids.has(id); n++) id = `${id} (${n})`;
  if (fit && !fits(w, h)) {
    left.push(id);
    continue;
  }
  ids.add(id);
  // y up, the frame's origin at the lower left; the outline is the loop with the largest area
  const frame = loops.map((l) => l.map((p) => ({ x: r3(p.x - x0), y: r3(y1 - p.y) })));
  const outer = frame.reduce((a, l) => (Math.abs(area(l)) > Math.abs(area(a)) ? l : a));
  const flat = (l) => l.flatMap((p) => [p.x, p.y, 0]);
  const net = Math.abs(area(outer)) - frame.filter((l) => l !== outer).reduce((s, l) => s + Math.abs(area(l)), 0);
  parts.push({
    id,
    copies: 1,
    w,
    h,
    up,
    check: `${Math.round(w * 1000)},${Math.round(h * 1000)},${Math.round(net * 100)}`,
    outline: flat(outer),
    holes: frame.filter((l) => l !== outer).map(flat),
  });
}

const data = { format: "nest-layout 3", units: "mm", settings: { sheet: { width: sheetW, height: sheetH, margin }, distance, grain }, parts };
const parsed = parseExport(JSON.stringify(data));
if (parsed.error) {
  console.error("nest-pack refuses it:", parsed.error);
  process.exit(1);
}
writeFileSync(out, JSON.stringify(data));
console.log(`${parts.length} parts written to ${out}` + (left.length ? `; ${left.length} too big for the sheet left out` : ""));
