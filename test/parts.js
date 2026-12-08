// The synthetic parts of helpers.js, for the browser page (no Node imports).
import { FORMAT } from "../src/format.js";

export const exportOf = (parts, settings = { sheet: { width: 1000, height: 600, margin: 10 }, distance: 7, grain: "width" }) =>
  ({ format: FORMAT, units: "mm", settings, parts });

// ---- synthetic parts

const S = Math.SQRT1_2;
/** A cubic wave along the bottom-left (0,0)->(120,40), closed by two lines, with a periodic cubic hole given counterclockwise. */
export function wavePart(extra = {}) {
  const wave = { degree: 3, knots: [0, 0, 0, 0, 0.5, 1, 1, 1, 1], points: [0, 0, 30, 40, 60, -10, 90, 30, 120, 40] };
  const ring = [];
  for (let i = 0; i < 6; i++) ring.push([25 + 8 * Math.cos((i * Math.PI) / 3), 50 + 8 * Math.sin((i * Math.PI) / 3)]);
  const ctrl = [...ring, ring[0], ring[1], ring[2]];
  const knots = Array.from({ length: 13 }, (_, i) => i / 12);
  const start = [0, 1].map((c) => (ctrl[0][c] + 4 * ctrl[1][c] + ctrl[2][c]) / 6);
  const hole = [start[0], start[1], { degree: 3, knots, points: ctrl.flat(), periodic: true }];
  return { id: "Wave", copies: 2, w: 120, h: 90, t: 6, up: "any", check: "1,2,3", outline: [0, 0, wave, 120, 40, 0, 0, 90, 0], holes: [hole], ...extra };
}
/** A circle of radius 20 about (20, 20) from four rational quadratic quarters. */
export function rationalDisc(extra = {}) {
  const q = (a, b, c) => ({ degree: 2, knots: [0, 0, 0, 1, 1, 1], points: [...a, ...b, ...c], weights: [1, S, 1] });
  const outline = [40, 20, q([40, 20], [40, 40], [20, 40]), 20, 40, q([20, 40], [0, 40], [0, 20]),
    0, 20, q([0, 20], [0, 0], [20, 0]), 20, 0, q([20, 0], [40, 0], [40, 20])];
  return { id: "Disc", copies: 3, w: 40, h: 40, t: 6, up: "any", check: "4,5,6", outline, ...extra };
}
/** Two convex quadratic humps below y = 0 meeting at a corner (a double knot), closed by lines. */
export function cornerPart(extra = {}) {
  const humps = { degree: 2, knots: [0, 0, 0, 0.5, 0.5, 1, 1, 1], points: [0, 0, 50, -30, 100, 0, 150, -30, 200, 0] };
  return { id: "Humps", copies: 1, w: 200, h: 95, t: 6, up: "fixed", check: "7,8,9", outline: [0, 0, humps, 200, 0, 0, 200, 80, 0, 0, 80, 0], ...extra };
}
/** A disc of radius 20 with a quarter cut out: one arc of 270 degrees (bulge > 1). */
export function pacPart(extra = {}) {
  return { id: "Pac", copies: 1, w: 40, h: 40, t: 6, up: "fixed", check: "10,11,12", outline: [20, 20, 0, 40, 20, Math.tan((3 * Math.PI) / 8), 20, 0, 0], ...extra };
}
/** An L, not the same turned over. */
export function lPart(extra = {}) {
  return { id: "L", copies: 4, w: 100, h: 60, t: 6, up: "any", check: "13,14,15", outline: [0, 0, 0, 100, 0, 0, 100, 20, 0, 20, 20, 0, 20, 60, 0, 0, 60, 0], ...extra };
}
