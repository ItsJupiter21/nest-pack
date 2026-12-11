// Outlines for packing: grown by half the distance, and their no-fit polygons. Uses SVGnest's Clipper and GeometryUtil.

import { ClipperLib } from "./vendor/clipper.js";
import { GeometryUtil } from "./vendor/geometryutil.js";

export const SCALE = 100000;          // Clipper works in integers: 1e-5 mm. Below 1e9 in all, so it uses its fast maths
const SIMPLE = 0.02;                  // mm: outlines with many points are simplified this much

const toClipper = (points) => points.map((p) => ({ X: Math.round(p.x * SCALE), Y: Math.round(p.y * SCALE) }));
const fromClipper = (path) => path.map((p) => ({ x: p.X / SCALE, y: p.Y / SCALE }));

// Douglas-Peucker on a closed loop: every point of the outline stays within `tol` of the simplified loop.
export function simplify(points, tol) {
  const loop = points.concat([points[0]]);
  const keep = new Set([0, loop.length - 1]);
  const split = (from, to) => {
    const a = loop[from], b = loop[to];
    let best = -1, at = -1;
    for (let i = from + 1; i < to; i++) {
      const p = loop[i], dx = b.x - a.x, dy = b.y - a.y, len = dx * dx + dy * dy;
      const t = len ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len)) : 0;
      const d = Math.hypot(p.x - a.x - t * dx, p.y - a.y - t * dy);
      if (d > best) { best = d; at = i; }
    }
    if (best > tol) { keep.add(at); split(from, at); split(at, to); }
  };
  // Split at the point farthest from the first one, so the loop never folds onto one line.
  let far = 1;
  for (let i = 1; i < points.length; i++) {
    if (Math.hypot(loop[i].x - loop[0].x, loop[i].y - loop[0].y) > Math.hypot(loop[far].x - loop[0].x, loop[far].y - loop[0].y)) far = i;
  }
  keep.add(far);
  split(0, far);
  split(far, loop.length - 1);
  keep.delete(loop.length - 1);
  return [...keep].sort((a, b) => a - b).map((i) => loop[i]);
}

/**
 * A polygon that holds the part ({x, y} points, as from partLoops(part, "coarse")) grown by `by` mm: the room the part
 * needs. Many points are simplified first and then grown by SIMPLE more. Mitred corners: they lie outside the circle
 * around a corner, so the growth is never short (Clipper's round corners come out up to 0.012 mm short).
 */
export function grow(points, by) {
  let more = 0;
  if (points.length > 60) {
    const fewer = simplify(points, SIMPLE);
    if (fewer.length < points.length) { points = fewer; more = SIMPLE; }
  }
  const offset = new ClipperLib.ClipperOffset(2, 0.25 * SCALE);
  offset.AddPath(toClipper(points), ClipperLib.JoinType.jtMiter, ClipperLib.EndType.etClosedPolygon);
  const out = new ClipperLib.Paths();
  offset.Execute(out, (by + more) * SCALE);
  let best = null;
  for (const path of out) {
    if (!best || Math.abs(ClipperLib.Clipper.Area(path)) > Math.abs(ClipperLib.Clipper.Area(best))) best = path;
  }
  const poly = fromClipper(best || []);
  if (GeometryUtil.polygonArea(poly) > 0) poly.reverse();          // SVGnest wants them all one way round
  return poly;
}

/**
 * Fewer points, still holding the whole outline: simplified within `tol` mm and grown by as much (mitred corners), so
 * the polygon is at most 2 × tol outside the part anywhere. Counterclockwise.
 */
export function holding(points, tol) {
  const fewer = simplify(points, tol);
  if (fewer.length >= points.length) return points;
  const offset = new ClipperLib.ClipperOffset(2, 0.25 * SCALE);
  offset.AddPath(toClipper(fewer), ClipperLib.JoinType.jtMiter, ClipperLib.EndType.etClosedPolygon);
  const out = new ClipperLib.Paths();
  offset.Execute(out, tol * SCALE);
  let best = null;
  for (const path of out) {
    if (!best || Math.abs(ClipperLib.Clipper.Area(path)) > Math.abs(ClipperLib.Clipper.Area(best))) best = path;
  }
  if (!best) return points;
  const poly = fromClipper(best);
  if (GeometryUtil.polygonArea(poly) < 0) poly.reverse();
  return poly;
}

/** Where B's first point may go so that B stays outside A (from SVGnest's svgnest.js). Only the outer loop is kept. */
export function outerNfp(A, B) {
  const Ac = toClipper(A);
  const Bc = toClipper(B).map((p) => ({ X: -p.X, Y: -p.Y }));
  const solution = ClipperLib.Clipper.MinkowskiSum(Ac, Bc, true);
  let nfp = null, largest = null;
  for (const path of solution) {
    const n = fromClipper(path);
    const area = GeometryUtil.polygonArea(n);
    if (largest === null || largest > area) { nfp = n; largest = area; }
  }
  if (!nfp || Math.abs(GeometryUtil.polygonArea(nfp)) < Math.abs(GeometryUtil.polygonArea(A))) return null;
  for (const p of nfp) { p.x += B[0].x; p.y += B[0].y; }
  if (GeometryUtil.polygonArea(nfp) > 0) nfp.reverse();
  return [nfp];
}
