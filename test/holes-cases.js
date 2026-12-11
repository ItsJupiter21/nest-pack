// Synthetic jobs for parts in holes, each with what a good fill gets (`ideal`): simple shapes, so the answer is known,
// unlike robot plates. Used by test/holes.test.js and bench/holes-cases.mjs.
import { FORMAT } from "../src/format.js";

const settings = { sheet: { width: 1000, height: 600, margin: 10 }, distance: 10, grain: "width" };
const job = (parts, distance = settings.distance) => ({ format: FORMAT, units: "mm", settings: { ...settings, distance }, parts });
let checks = 100;
const check = () => `${checks++},${checks++},${checks++}`;

/** A circle loop about (cx, cy): two half-circle arcs (bulge 1). (The reader puts loops the right way round.) */
const circle = (cx, cy, r) => [cx + r, cy, 1, cx - r, cy, 1];
const rect = (x0, y0, x1, y1) => [x0, y0, 0, x1, y0, 0, x1, y1, 0, x0, y1, 0];
const rectHole = (x0, y0, x1, y1) => [x0, y0, 0, x0, y1, 0, x1, y1, 0, x1, y0, 0];

/**
 * Nested rings: circular rings 25 mm wide, each fitting in the next one's hole with the distance to spare, and discs
 * at the core. Ideal: every ring and disc but the biggest ring in a hole, one inside the other.
 */
export function rings() {
  const parts = [];
  let r = 280;
  let n = 0;
  while (r - 25 - 10 >= 50) {
    parts.push({ id: `Ring ${2 * r}`, copies: 1, w: 2 * r, h: 2 * r, t: 6, up: "any", check: check(),
      outline: circle(r, r, r), holes: [circle(r, r, r - 25)] });
    r = r - 25 - 10 - 1;           // the next ring: 1 mm of room besides the distance
    n++;
  }
  parts.push({ id: "Core disc", copies: 2, w: 40, h: 40, t: 6, up: "any", check: check(), outline: circle(20, 20, 20) });
  return { name: "rings", data: job(parts), ideal: { inHoles: n - 1 + 2, depth: n } };
}

/**
 * Lightened plates: 400 × 250 plates with 8 triangular cut-outs (legs 90), and 40 small right-angled gussets (legs 40)
 * that fit them. Ideal: every gusset in a cut-out (48 cut-outs).
 */
export function lightened() {
  const holes = [];
  for (let i = 0; i < 4; i++) {
    const x = 20 + i * 95;
    holes.push([x, 20, 0, x, 110, 0, x + 90, 20, 0]);           // ◣ (given clockwise: a hole)
    holes.push([x + 90, 230, 0, x + 90, 140, 0, x, 230, 0]);    // ◥
  }
  const plate = { id: "Lightened plate", copies: 6, w: 400, h: 250, t: 6, up: "any", check: check(), outline: rect(0, 0, 400, 250), holes };
  const gusset = { id: "Gusset", copies: 40, w: 40, h: 40, t: 6, up: "any", check: check(), outline: [0, 0, 0, 40, 0, 0, 0, 40, 0] };
  return { name: "lightened", data: job([plate, gusset]), ideal: { inHoles: 40, depth: 1 } };
}

/**
 * Tight fits: a 300 mm plate with a 120 mm square hole, and a square of 99.5 mm: 0.25 mm of room each side besides
 * the distance. Ideal: each square in a plate.
 */
export function tight() {
  const plate = { id: "Plate with a square hole", copies: 4, w: 300, h: 300, t: 6, up: "any", check: check(),
    outline: rect(0, 0, 300, 300), holes: [rectHole(90, 90, 210, 210)] };
  const square = { id: "Tight square", copies: 4, w: 99.5, h: 99.5, t: 6, up: "any", check: check(), outline: rect(0, 0, 99.5, 99.5) };
  return { name: "tight", data: job([plate, square]), ideal: { inHoles: 4, depth: 1 } };
}

/**
 * Mixed rules: a ring holder (up "fixed": never turned over) with a big round hole; Ls that may not be turned over, a
 * part with a grain at 45° (never in a hole: its angle would not stay right), and discs. Ideal: the Ls and discs in
 * the holes (4 + 4), the grain part never.
 */
export function mixed() {
  const holder = { id: "Holder", copies: 2, w: 300, h: 300, t: 6, up: "fixed", check: check(),
    outline: rect(0, 0, 300, 300), holes: [circle(150, 150, 120)] };
  const l = { id: "L", copies: 4, w: 80, h: 50, t: 6, up: "fixed", check: check(),
    outline: [0, 0, 0, 80, 0, 0, 80, 15, 0, 15, 15, 0, 15, 50, 0, 0, 50, 0] };
  const grain = { id: "Grain bar", copies: 2, w: 60, h: 20, t: 6, up: "any", check: check(), angles: [45, 225], outline: rect(0, 0, 60, 20) };
  const disc = { id: "Disc", copies: 4, w: 40, h: 40, t: 6, up: "any", check: check(), outline: circle(20, 20, 20) };
  return { name: "mixed", data: job([holder, l, grain, disc]), ideal: { inHoles: 8, depth: 1, never: ["Grain bar"] } };
}

/**
 * Laser cut, 0.5 mm apart: 200 mm plates with a 100 mm square hole, and 49 mm squares, 2 × 2 to a hole with 0.5 mm to
 * spare across. Ideal: 4 squares in each plate's hole.
 */
export function laserGrid() {
  const d = 0.5;
  const plate = { id: "Laser plate", copies: 3, w: 200, h: 200, t: 3, up: "any", check: check(),
    outline: rect(0, 0, 200, 200), holes: [rectHole(50, 50, 150, 150)] };
  const square = { id: "Laser square", copies: 12, w: 49, h: 49, t: 3, up: "any", check: check(), outline: rect(0, 0, 49, 49) };
  return { name: "laser-grid", data: job([plate, square], d), ideal: { inHoles: 12, depth: 1 } };
}

/**
 * Laser cut, 0.5 mm apart: rings 8 mm wide, each in the next one's hole with 0.5 mm to spare besides the spacing, down
 * to a core disc. Ideal: all but the biggest ring in a hole, nested all the way.
 */
export function laserRings() {
  const d = 0.5;
  const parts = [];
  let r = 150;
  let n = 0;
  while (r - 8 - d - 0.5 >= 20) {
    parts.push({ id: `Laser ring ${2 * r}`, copies: 1, w: 2 * r, h: 2 * r, t: 3, up: "any", check: check(),
      outline: circle(r, r, r), holes: [circle(r, r, r - 8)] });
    r = r - 8 - d - 0.5;
    n++;
  }
  parts.push({ id: "Laser core", copies: 1, w: 2 * r, h: 2 * r, t: 3, up: "any", check: check(), outline: circle(r, r, r) });
  return { name: "laser-rings", data: job(parts, d), ideal: { inHoles: n, depth: n } };
}

export const cases = () => [rings(), lightened(), tight(), mixed(), laserGrid(), laserRings()];
