// No-go zones ("nest-layout 4": settings.keepOut): places on a sheet where no part may lie, such as an area already
// used, a clamp, or everything outside a sheet that isn't a rectangle. A zone has the same loops as a part, in sheet
// coordinates; inside its holes parts may lie. Parts stay settings.distance away from every zone.
import { ClipperLib } from "./vendor/clipper.js";
import { partLoops } from "./format.js";

const S = 100000; // Clipper's integers: 1e-5 mm
const { ClipType, PolyType, PolyFillType, JoinType, EndType } = ClipperLib;
const toC = (pts) => pts.map((p) => ({ X: Math.round(p.x * S), Y: Math.round(p.y * S) }));
const rect = (x0, y0, x1, y1) => toC([{ x: x0, y: y0 }, { x: x1, y: y0 }, { x: x1, y: y1 }, { x: x0, y: y1 }]);
const NON_ZERO = PolyFillType.pftNonZero;

/** The zones on a sheet (0-based): a zone names one sheet or a list of them; those that name none are on every one. */
export function zonesOn(data, sheet) {
  return (data.settings.keepOut || []).filter((z) => z.sheet === undefined || [z.sheet].flat().includes(sheet));
}

/** Every sheet from here on has the same zones (the ones on every sheet). */
export function sameFrom(data) {
  return Math.max(0, ...(data.settings.keepOut || []).flatMap((z) => (z.sheet === undefined ? [] : [z.sheet].flat().map((s) => s + 1))));
}

function clip(type, subject, clips) {
  const c = new ClipperLib.Clipper(), out = new ClipperLib.Paths();
  c.AddPaths(subject, PolyType.ptSubject, true);
  if (clips) c.AddPaths(clips, PolyType.ptClip, true);
  c.Execute(type, out, NON_ZERO, NON_ZERO);
  return out;
}

/** The zones on a sheet as one set of Clipper paths (holes the other way round), grown by `by` mm, inside `box`. */
function region(data, sheet, by, box) {
  // (each zone on its own first: another zone may cover the place of one's hole)
  let all = [];
  for (const z of zonesOn(data, sheet)) {
    const loops = partLoops(z, "coarse");
    const own = clip(ClipType.ctUnion, [loops.outline, ...loops.holes].map(toC));
    const grown = new ClipperLib.Paths();
    if (by > 0) {
      const o = new ClipperLib.ClipperOffset(2, 0.25 * S);
      o.AddPaths(own, JoinType.jtMiter, EndType.etClosedPolygon);
      o.Execute(grown, by * S);
    }
    all = all.concat(by > 0 ? grown : own);
  }
  return all.length ? clip(ClipType.ctIntersection, clip(ClipType.ctUnion, all), [rect(...box)]) : [];
}

const areaOf = (paths) => Math.abs(paths.reduce((a, p) => a + ClipperLib.Clipper.Area(p), 0)) / (S * S);

/** mm²: how much of a sheet's inside (its margins off, up to x = right) its zones take. */
const areas = new WeakMap();
export function zoneArea(data, sheet, right) {
  if (!data.settings.keepOut?.length) return 0;
  const { width, height, margin } = data.settings.sheet;
  const end = Math.min(width - margin, right ?? Infinity);
  if (end <= margin) return 0;
  // (the same for every sheet with the same zones)
  const key = `${Math.min(sheet, sameFrom(data))} ${end}`;
  if (!areas.has(data.settings)) areas.set(data.settings, new Map());
  const known = areas.get(data.settings);
  if (known.size > 500) known.clear();
  if (!known.has(key)) known.set(key, areaOf(region(data, sheet, 0, [margin, margin, end, height - margin])));
  return known.get(key);
}

/** The zones on a sheet cut off at its edges, for drawing: loops of {x, y} (straight pieces), holes among them. */
const drawn = new WeakMap();
export function zoneLoops(data, sheet) {
  if (!data.settings.keepOut?.length) return [];
  const { width, height } = data.settings.sheet;
  const at = Math.min(sheet, sameFrom(data));
  if (!drawn.has(data.settings)) drawn.set(data.settings, new Map());
  const known = drawn.get(data.settings);
  if (!known.has(at)) known.set(at, region(data, at, 0, [0, 0, width, height]).map((path) => path.map((p) => ({ x: p.X / S, y: p.Y / S }))));
  return known.get(at);
}

/**
 * The zones for the engine, in sheet coordinates: [{ sheet (null: every sheet not listed), pieces, area }]. pieces: simple
 * polygons [[x, y], ...] covering the zones grown by `by` mm (as parts are), no piece overlapping another, inside
 * `reach` mm past the margins (where the engine's container ends); cut into tiles at most `tile` mm wide and high, as
 * the engine measures overlaps piece by piece. area: how much of the sheet inside its margins they cover.
 */
export function engineZones(data, by, reach, tile) {
  if (!data.settings.keepOut?.length) return [];
  const { width, height, margin } = data.settings.sheet;
  const m = margin - reach + GAP;
  const of = (sheet) => {
    const all = region(data, sheet, by, [m, m, width - m, height - m]);
    const inside = all.length ? clip(ClipType.ctIntersection, all, [rect(margin, margin, width - margin, height - margin)]) : [];
    return { pieces: simplePieces(all, tile), area: areaOf(inside) };
  };
  const from = sameFrom(data), out = [];
  for (let s = 0; s < from; s++) out.push({ sheet: s, ...of(s) });
  out.push({ sheet: null, ...of(from) });
  return out;
}

/** mm left between two pieces (and between a piece and the container's edge), so the engine doesn't see them touch. */
const GAP = 0.01;

/** Clipper paths (with holes) as simple polygons: cut in two until no piece has a hole or is bigger than `tile`. */
function simplePieces(paths, tile) {
  const out = [];
  const walk = (some, depth) => {
    for (const { outer, holes } of withHoles(some)) {
      if (Math.abs(ClipperLib.Clipper.Area(outer)) < 0.01 * S * S) continue; // a sliver: nothing fits beside it anyway
      const b = boxOf(outer), w = b.x1 - b.x0, h = b.y1 - b.y0;
      const big = Math.max(w, h) > tile * S;
      if ((!holes.length && !big) || depth > 24) {
        if (holes.length) throw new Error("nest-pack: a no-go zone has too many holes");
        out.push(outer.map((p) => [p.X / S, p.Y / S]));
        continue;
      }
      // across the longer side: through the middle, or through a hole (which opens it)
      const along = w >= h ? "X" : "Y";
      const hole = holes[0] && boxOf(holes[0]);
      const at = big ? (along === "X" ? (b.x0 + b.x1) / 2 : (b.y0 + b.y1) / 2) : along === "X" ? (hole.x0 + hole.x1) / 2 : (hole.y0 + hole.y1) / 2;
      const half = (GAP / 2) * S, all = [outer, ...holes];
      const side = (x0, y0, x1, y1) => clip(ClipType.ctIntersection, all, [[{ X: x0, Y: y0 }, { X: x1, Y: y0 }, { X: x1, Y: y1 }, { X: x0, Y: y1 }].map((p) => ({ X: Math.round(p.X), Y: Math.round(p.Y) }))]);
      if (along === "X") {
        walk(side(b.x0 - S, b.y0 - S, at - half, b.y1 + S), depth + 1);
        walk(side(at + half, b.y0 - S, b.x1 + S, b.y1 + S), depth + 1);
      } else {
        walk(side(b.x0 - S, b.y0 - S, b.x1 + S, at - half), depth + 1);
        walk(side(b.x0 - S, at + half, b.x1 + S, b.y1 + S), depth + 1);
      }
    }
  };
  walk(paths, 0);
  return out;
}

const boxOf = (path) => {
  const b = { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity };
  for (const p of path) { b.x0 = Math.min(b.x0, p.X); b.y0 = Math.min(b.y0, p.Y); b.x1 = Math.max(b.x1, p.X); b.y1 = Math.max(b.y1, p.Y); }
  return b;
};

/** Paths grouped: every outer loop with its holes. */
function withHoles(paths) {
  if (!paths.length) return [];
  const c = new ClipperLib.Clipper(), tree = new ClipperLib.PolyTree();
  c.AddPaths(paths, PolyType.ptSubject, true);
  c.Execute(ClipType.ctUnion, tree, NON_ZERO, NON_ZERO);
  const out = [];
  const visit = (node) => {
    for (const child of node.Childs()) {
      if (!child.IsHole()) out.push({ outer: child.Contour(), holes: child.Childs().map((h) => h.Contour()) });
      visit(child);
    }
  };
  visit(tree);
  return out;
}
