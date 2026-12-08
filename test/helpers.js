// Shared by the tests: v2 fixtures as v3, synthetic v3 parts, and brute-force geometry.
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { FORMAT, parseExport } from "../src/format.js";

const here = path.dirname(fileURLToPath(import.meta.url));
export const fixture = (name) => fs.readFileSync(path.join(here, "fixtures", name), "utf8");

/** A "nest-layout 2" export as v3: the same loops (bulges only), every part "fixed", checks made up. */
export function fromV2(text) {
  const v2 = JSON.parse(text);
  return {
    format: FORMAT, units: "mm",
    settings: { sheet: v2.sheet, distance: v2.distance, grain: "width" },
    parts: v2.parts.map((p) => ({ ...p, up: "fixed", check: `check ${p.id}` })),
  };
}
export function parsed(obj) {
  const { data, error } = parseExport(JSON.stringify(obj));
  if (error) throw new Error(error);
  return data;
}

export { exportOf, wavePart, rationalDisc, cornerPart, pacPart, lPart } from "./parts.js";

// ---- brute force

/** A loop of {x, y, b} points as a ring of points, arcs in `steps` pieces per half turn. */
export function ringOf(loop, steps = 4000) {
  const out = [];
  loop.forEach((p, i) => {
    out.push({ x: p.x, y: p.y });
    if (!p.b) return;
    const q = loop[(i + 1) % loop.length];
    const sweep = 4 * Math.atan(p.b);
    const dx = q.x - p.x, dy = q.y - p.y, chord = Math.hypot(dx, dy);
    const k = Math.cos(sweep / 2) / Math.sin(sweep / 2) / 2;
    const c = { x: (p.x + q.x) / 2 - dy * k, y: (p.y + q.y) / 2 + dx * k };
    const r = chord / (2 * Math.abs(Math.sin(sweep / 2)));
    const a0 = Math.atan2(p.y - c.y, p.x - c.x);
    const n = Math.max(2, Math.ceil((steps * Math.abs(sweep)) / Math.PI));
    for (let j = 1; j < n; j++) out.push({ x: c.x + r * Math.cos(a0 + (sweep * j) / n), y: c.y + r * Math.sin(a0 + (sweep * j) / n) });
  });
  return out;
}
export function inRing(pt, ring) {
  let yes = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const a = ring[i], b = ring[j];
    if ((a.y > pt.y) !== (b.y > pt.y) && pt.x < ((b.x - a.x) * (pt.y - a.y)) / (b.y - a.y) + a.x) yes = !yes;
  }
  return yes;
}
export function distToRing(pt, ring) {
  let best = Infinity;
  for (let i = 0; i < ring.length; i++) {
    const a = ring[i], b = ring[(i + 1) % ring.length];
    const dx = b.x - a.x, dy = b.y - a.y, len = dx * dx + dy * dy;
    const t = len ? Math.max(0, Math.min(1, ((pt.x - a.x) * dx + (pt.y - a.y) * dy) / len)) : 0;
    best = Math.min(best, Math.hypot(pt.x - a.x - t * dx, pt.y - a.y - t * dy));
  }
  return best;
}
export function ringArea(ring) {
  let a = 0;
  for (let i = 0; i < ring.length; i++) { const p = ring[i], q = ring[(i + 1) % ring.length]; a += (p.x * q.y - q.x * p.y) / 2; }
  return a;
}
