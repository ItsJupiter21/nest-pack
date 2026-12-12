// Checks a layout against a Sheet layout export before it is written back: margins, distance between parts, grain
// angles, turning over, copies, each part's check and the settings. Splines are measured on polygons that hold the part
// (at most format.js's DENSE outside it), arcs exactly. Millimetres, y up, angles counterclockwise.
//
// A loop here is a list of points {x, y, b}: each starts a piece to the next one (the last back to the first). b is the
// bulge: 0 straight, else an arc, b = tan(sweep / 4), positive counterclockwise.

import { angleAllowed, mirrorLoop, partLoops } from "./format.js";
import { zoneArea, zonesOn } from "./zones.js";
import { ClipperLib } from "./vendor/clipper.js";

const TOL = 1e-6;
const TAU = 2 * Math.PI;
/** Sheet layout's "Layout" parameter holds at most this many characters. */
export const MAX_LAYOUT_TEXT = 100000;

const isNum = (v) => typeof v === "number" && Number.isFinite(v);
const norm = (a) => ((a % 360) + 360) % 360;

/**
 * A loop as placed: mirrored about x = w / 2 first when flip, then turned counterclockwise by angle about (0, 0), then
 * moved by (x, y).
 */
export function place(loop, angle, x, y, flip = false, w = 0) {
  const src = flip ? mirrorLoop(loop, w) : loop;
  const q = norm(angle), r = (angle * Math.PI) / 180;
  // Whole quarter turns exactly, so a part at 90 degrees does not come out 1e-14 off.
  const c = q === 0 ? 1 : q === 90 ? 0 : q === 180 ? -1 : q === 270 ? 0 : Math.cos(r);
  const s = q === 0 ? 0 : q === 90 ? 1 : q === 180 ? 0 : q === 270 ? -1 : Math.sin(r);
  return src.map((p) => ({ x: p.x * c - p.y * s + x, y: p.x * s + p.y * c + y, b: p.b }));
}

// ---------------------------------------------------------------- pieces

/** The pieces of a loop: {p, q} for a straight one, plus {c, r, a0, sweep} for an arc. */
export function pieces(loop) {
  return loop.map((p, i) => {
    const q = loop[(i + 1) % loop.length];
    const piece = { p, q };
    if (p.b) {
      const sweep = 4 * Math.atan(p.b);
      const dx = q.x - p.x, dy = q.y - p.y, chord = Math.hypot(dx, dy);
      const k = Math.cos(sweep / 2) / Math.sin(sweep / 2) / 2;          // along the chord's left normal, per chord
      piece.c = { x: (p.x + q.x) / 2 - dy * k, y: (p.y + q.y) / 2 + dx * k };
      piece.r = chord / (2 * Math.abs(Math.sin(sweep / 2)));
      piece.a0 = Math.atan2(p.y - piece.c.y, p.x - piece.c.x);
      piece.sweep = sweep;
    }
    return piece;
  });
}

/** Is the direction `a` (radians, from the centre) on the arc? */
export function onArc(arc, a) {
  const t = arc.sweep > 0 ? a - arc.a0 : arc.a0 - a;
  return ((t % TAU) + TAU) % TAU <= Math.abs(arc.sweep) + 1e-12;
}
const at = (arc, a) => ({ x: arc.c.x + arc.r * Math.cos(a), y: arc.c.y + arc.r * Math.sin(a) });

function pieceBox(piece) {
  const b = { x0: Math.min(piece.p.x, piece.q.x), y0: Math.min(piece.p.y, piece.q.y),
    x1: Math.max(piece.p.x, piece.q.x), y1: Math.max(piece.p.y, piece.q.y) };
  if (piece.c) {
    for (const a of [0, Math.PI / 2, Math.PI, -Math.PI / 2]) {
      if (!onArc(piece, a)) continue;
      const p = at(piece, a);
      b.x0 = Math.min(b.x0, p.x); b.y0 = Math.min(b.y0, p.y); b.x1 = Math.max(b.x1, p.x); b.y1 = Math.max(b.y1, p.y);
    }
  }
  return b;
}
function joinBoxes(list) {
  const b = { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity };
  for (const o of list) {
    b.x0 = Math.min(b.x0, o.x0); b.y0 = Math.min(b.y0, o.y0); b.x1 = Math.max(b.x1, o.x1); b.y1 = Math.max(b.y1, o.y1);
  }
  return b;
}
export function box(loop) {
  return joinBoxes(pieces(loop).map(pieceBox));
}

function pointSeg(p, a, b) {
  const dx = b.x - a.x, dy = b.y - a.y;
  const len = dx * dx + dy * dy;
  let t = len ? ((p.x - a.x) * dx + (p.y - a.y) * dy) / len : 0;
  t = Math.max(0, Math.min(1, t));
  return Math.hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy));
}
function pointArc(p, arc) {
  const dx = p.x - arc.c.x, dy = p.y - arc.c.y, d = Math.hypot(dx, dy);
  let best = Math.min(Math.hypot(p.x - arc.p.x, p.y - arc.p.y), Math.hypot(p.x - arc.q.x, p.y - arc.q.y));
  if (d > 0 && onArc(arc, Math.atan2(dy, dx))) best = Math.min(best, Math.abs(d - arc.r));
  return best;
}
const pointPiece = (p, piece) => (piece.c ? pointArc(p, piece) : pointSeg(p, piece.p, piece.q));

const cross = (o, a, b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
function segsCross(a, b, c, d) {
  const d1 = cross(c, d, a), d2 = cross(c, d, b), d3 = cross(a, b, c), d4 = cross(a, b, d);
  return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
}
// Does a straight piece meet an arc? Where the line meets the circle, inside both.
function segArcMeet(seg, arc) {
  const dx = seg.q.x - seg.p.x, dy = seg.q.y - seg.p.y;
  const fx = seg.p.x - arc.c.x, fy = seg.p.y - arc.c.y;
  const A = dx * dx + dy * dy, B = 2 * (fx * dx + fy * dy), C = fx * fx + fy * fy - arc.r * arc.r;
  const disc = B * B - 4 * A * C;
  if (!A || disc < 0) return false;
  for (const t of [(-B - Math.sqrt(disc)) / (2 * A), (-B + Math.sqrt(disc)) / (2 * A)]) {
    if (t >= 0 && t <= 1 && onArc(arc, Math.atan2(fy + t * dy, fx + t * dx))) return true;
  }
  return false;
}
function arcsMeet(a, b) {
  const dx = b.c.x - a.c.x, dy = b.c.y - a.c.y, d = Math.hypot(dx, dy);
  if (d > a.r + b.r || d < Math.abs(a.r - b.r) || d === 0) return false;
  const along = (d * d + a.r * a.r - b.r * b.r) / (2 * d), h = Math.sqrt(Math.max(0, a.r * a.r - along * along));
  const mx = a.c.x + (along * dx) / d, my = a.c.y + (along * dy) / d;
  for (const s of [1, -1]) {
    const x = mx - (s * h * dy) / d, y = my + (s * h * dx) / d;
    if (onArc(a, Math.atan2(y - a.c.y, x - a.c.x)) && onArc(b, Math.atan2(y - b.c.y, x - b.c.x))) return true;
  }
  return false;
}

// The smallest distance between two pieces, exactly: 0 where they meet, else the ends against the other piece and
// the points where the connecting line goes through an arc's centre.
function pieceGap(A, B) {
  if (!A.c && !B.c) {
    if (segsCross(A.p, A.q, B.p, B.q)) return 0;
  } else if (A.c && B.c) {
    if (arcsMeet(A, B)) return 0;
  } else if (segArcMeet(A.c ? B : A, A.c ? A : B)) return 0;
  let best = Math.min(pointPiece(A.p, B), pointPiece(A.q, B), pointPiece(B.p, A), pointPiece(B.q, A));
  if (A.c && B.c) {
    const dx = B.c.x - A.c.x, dy = B.c.y - A.c.y;
    if (dx || dy) {
      const w = Math.atan2(dy, dx);
      for (const ua of [w, w + Math.PI]) {
        if (!onArc(A, ua)) continue;
        for (const ub of [w, w + Math.PI]) {
          if (!onArc(B, ub)) continue;
          const pa = at(A, ua), pb = at(B, ub);
          best = Math.min(best, Math.hypot(pa.x - pb.x, pa.y - pb.y));
        }
      }
    } else if (onArc(B, A.a0) || onArc(B, A.a0 + A.sweep) || onArc(A, B.a0)) {
      best = Math.min(best, Math.abs(A.r - B.r));         // the same centre, and the arcs overlap
    }
  } else if (A.c || B.c) {
    const arc = A.c ? A : B, seg = A.c ? B : A;
    const dx = seg.q.x - seg.p.x, dy = seg.q.y - seg.p.y, len = dx * dx + dy * dy;
    const t = len ? ((arc.c.x - seg.p.x) * dx + (arc.c.y - seg.p.y) * dy) / len : -1;
    if (t > 0 && t < 1) {
      const fx = seg.p.x + t * dx, fy = seg.p.y + t * dy, d = Math.hypot(fx - arc.c.x, fy - arc.c.y);
      if (d > 0) {
        const w = Math.atan2(fy - arc.c.y, fx - arc.c.x);
        if (onArc(arc, w)) best = Math.min(best, Math.abs(d - arc.r));
        if (onArc(arc, w + Math.PI)) best = Math.min(best, d + arc.r);
      }
    }
  }
  return best;
}

// Is the point inside the loop? Arcs are walked in short steps; a point that close to the edge is too close anyway.
function inside(pt, loop) {
  const ring = [];
  for (const piece of pieces(loop)) {
    ring.push(piece.p);
    if (piece.c) {
      const steps = Math.max(16, Math.ceil((64 * Math.abs(piece.sweep)) / Math.PI));
      for (let k = 1; k < steps; k++) ring.push(at(piece, piece.a0 + (piece.sweep * k) / steps));
    }
  }
  let yes = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const a = ring[i], b = ring[j];
    if ((a.y > pt.y) !== (b.y > pt.y) && pt.x < ((b.x - a.x) * (pt.y - a.y)) / (b.y - a.y) + a.x) yes = !yes;
  }
  return yes;
}

/**
 * The smallest distance between two placed parts ({outline, holes}) by comparing every piece with every piece, 0 if they
 * overlap. Slow; gap() gives the same answer. Kept for tests.
 */
export function gapEveryPiece(A, B) {
  let best = Infinity;
  const pa = [A.outline, ...A.holes].flatMap(pieces), pb = [B.outline, ...B.holes].flatMap(pieces);
  for (const a of pa) for (const b of pb) best = Math.min(best, pieceGap(a, b));
  const within = (P, Q) => inside(P.outline[0], Q.outline) && !Q.holes.some((h) => inside(P.outline[0], h));
  if (within(A, B) || within(B, A)) return 0;
  return best;
}

// A loop's pieces with their boxes. Worked out once per placed part (kept on it as `prep`).
function prepLoop(loop) {
  const list = pieces(loop);
  for (const piece of list) piece.box = pieceBox(piece);
  return { loop, pieces: list, box: joinBoxes(list.map((piece) => piece.box)) };
}
function prep(item) {
  if (!item.prep) Object.defineProperty(item, "prep", { value: { outline: prepLoop(item.outline), holes: item.holes.map(prepLoop) } });
  return item.prep;
}
const boxGap = (a, b) => Math.hypot(Math.max(0, a.x0 - b.x1, b.x0 - a.x1), Math.max(0, a.y0 - b.y1, b.y0 - a.y1));
const boxesMeet = (a, b) => a.x0 <= b.x1 && b.x0 <= a.x1 && a.y0 <= b.y1 && b.y0 <= a.y1;
const boxHas = (b, p) => p.x >= b.x0 && p.x <= b.x1 && p.y >= b.y0 && p.y <= b.y1;

// The smallest distance between two loops, or `best` when they are not closer than that. Pieces whose boxes are at
// least `best` apart are skipped: they cannot be closer.
function loopsGap(A, B, best) {
  if (boxGap(A.box, B.box) >= best) return best;
  // (most of a big loop, such as a no-go zone's, is nowhere near the other)
  const near = best < Infinity ? B.pieces.filter((b) => boxGap(A.box, b.box) < best) : B.pieces;
  for (const a of A.pieces) {
    if (boxGap(a.box, B.box) >= best) continue;
    for (const b of near) {
      if (boxGap(a.box, b.box) >= best) continue;
      best = Math.min(best, pieceGap(a, b));
      if (best === 0) return 0;
    }
  }
  return best;
}

/**
 * The smallest distance between two placed parts ({outline, holes}), 0 if they overlap. One may lie in a hole of the
 * other. A hole only matters for a part that lies in it or crosses its edge, so their boxes meet: for a part outside
 * the other's outline, the outline is always nearer than any of its holes, and two holes are never nearer than the
 * outlines around them. So most holes (all the small ones) are skipped, with the same answer as gapEveryPiece().
 * `limit`: distances from here on don't matter (the answer is then at most this), which is faster.
 */
export function gap(A, B, limit = Infinity) {
  const pa = prep(A), pb = prep(B);
  let best = loopsGap(pa.outline, pb.outline, limit);
  if (best === 0) return 0;
  for (const h of pa.holes) if (boxesMeet(h.box, pb.outline.box)) best = loopsGap(h, pb.outline, best);
  for (const h of pb.holes) if (boxesMeet(h.box, pa.outline.box)) best = loopsGap(pa.outline, h, best);
  if (best === 0) return 0;
  const inLoop = (pt, L) => boxHas(L.box, pt) && inside(pt, L.loop);
  const within = (P, Q) => inLoop(P.outline.loop[0], Q.outline) && !Q.holes.some((h) => inLoop(P.outline.loop[0], h));
  if (within(pa, pb) || within(pb, pa)) return 0;
  return best;
}

/** mm: parts that may touch (a distance of 0) count as overlapping from twice this deep: splines are measured on polygons
 * up to DENSE outside them, on both sides. */
const TOUCH = 0.0015;

/**
 * Do two placed parts ({outline, holes}) overlap, rather than only touch? gap() is 0 for both, so with a distance of 0
 * this tells them apart: where they share ground, less TOUCH all round, something has to be left.
 */
export function overlaps(A, B) {
  const S = 100000, { ClipType, PolyType, PolyFillType, JoinType, EndType } = ClipperLib;
  // (arcs as chords at most 0.0005 mm off them)
  const path = (loop) => pieces(loop).flatMap((piece) => {
    const n = piece.c ? Math.max(2, Math.ceil(Math.abs(piece.sweep) / (2 * Math.acos(Math.max(0, 1 - 0.0005 / piece.r))))) : 1;
    return Array.from({ length: n }, (_, k) => (k ? at(piece, piece.a0 + (piece.sweep * k) / n) : piece.p));
  }).map((p) => ({ X: Math.round(p.x * S), Y: Math.round(p.y * S) }));
  const c = new ClipperLib.Clipper(), shared = new ClipperLib.Paths(), left = new ClipperLib.Paths();
  c.AddPaths([A.outline, ...A.holes].map(path), PolyType.ptSubject, true);
  c.AddPaths([B.outline, ...B.holes].map(path), PolyType.ptClip, true);
  c.Execute(ClipType.ctIntersection, shared, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
  if (!shared.length) return false;
  const o = new ClipperLib.ClipperOffset(2, 0.25 * S);
  o.AddPaths(shared, JoinType.jtMiter, EndType.etClosedPolygon);
  o.Execute(left, -TOUCH * S);
  return left.length > 0;
}

/** The area of a loop, arcs included (positive when counterclockwise). */
export function area(loop) {
  let a = 0;
  for (const piece of pieces(loop)) {
    a += (piece.p.x * piece.q.y - piece.q.x * piece.p.y) / 2;
    if (piece.c) a += (piece.r * piece.r * (piece.sweep - Math.sin(piece.sweep))) / 2;
  }
  return a;
}

const near = (a, b) => isNum(a) && isNum(b) && Math.abs(a - b) <= 0.001;
function sameSettings(a, b) {
  const s = (a && a.sheet) || {}, t = (b && b.sheet) || {};
  return near(s.width, t.width) && near(s.height, t.height) && near(s.margin, t.margin) && near(a.distance, b.distance);
}

/**
 * How much of the last sheet the placed parts (from checkLayout) take: { sheet (0-based), covered (0..1: the parts'
 * outlines, holes included, over the area inside the margins), used (0..1 of the width inside the margins up to the
 * rightmost part), free (mm from the rightmost part to the margin: the packer keeps parts left, so the offcut is a
 * strip at the right), efficiency (0..1, the whole layout: every part's outline, holes included since nothing goes in
 * them, over the sheet area used: the earlier sheets inside their margins and the last one up to its rightmost part,
 * so the free strip counts as offcut, not waste) }. No-go zones are no part of any sheet's area. null when nothing is placed.
 */
export function lastSheetUse(data, placed) {
  if (!placed.length) return null;
  const W = data.settings.sheet.width, m = data.settings.sheet.margin;
  const sheet = Math.max(...placed.map((p) => p.sheet));
  const H = data.settings.sheet.height;
  const last = placed.filter((p) => p.sheet === sheet);
  const right = Math.max(...last.map((p) => p.box.x1));
  const inside = W - 2 * m, room = inside * (H - 2 * m) - zoneArea(data, sheet);
  const outlines = last.reduce((sum, p) => sum + Math.abs(area(p.outline)), 0);
  const all = placed.reduce((sum, p) => sum + Math.abs(area(p.outline)), 0);
  const height = H - 2 * m, lastWidth = Math.max(0, Math.min(inside, right - m));
  let sheetArea = sheet * inside * height + lastWidth * height - zoneArea(data, sheet, right);
  for (let s = 0; s < sheet; s++) sheetArea -= zoneArea(data, s);
  return {
    sheet,
    covered: room > 0 ? Math.min(1, outlines / room) : 1,
    used: inside > 0 ? Math.min(1, Math.max(0, (right - m) / inside)) : 1,
    free: Math.max(0, W - m - right),
    efficiency: sheetArea > 0 ? Math.min(1, all / sheetArea) : 1,
  };
}

/**
 * Checks a layout ({ settings?, placements } or a list of placements) against a parsed export, as Sheet layout reads
 * it. Gives the problems (empty: good), the placed parts (for drawing) and the parts left out. Gaps must be at least
 * `minGap`, by default the export's distance; at 0, parts may touch but not overlap.
 */
export function checkLayout(data, layout, minGap) {
  const problems = [];
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  const used = new Map();
  const placed = [];
  const W = data.settings.sheet.width, H = data.settings.sheet.height, m = data.settings.sheet.margin;
  const placements = Array.isArray(layout) ? layout : layout && layout.placements;
  if (!Array.isArray(placements)) return { problems: ["The layout has no list of placements."], placed, missing: [] };
  if (!Array.isArray(layout) && layout.settings !== undefined && !sameSettings(layout.settings, data.settings)) {
    problems.push("The layout was made for another sheet or distance.");
  }
  if (JSON.stringify(layout).length > MAX_LAYOUT_TEXT) {
    problems.push(`The layout is longer than Nest and Sheet layout take (${MAX_LAYOUT_TEXT} characters).`);
  }
  for (const pl of placements) {
    const part = pl && byId.get(pl.id);
    const label = pl && typeof pl.id === "string" ? `"${pl.id}"` : "A placement";
    if (!part) { problems.push(`${label}: no part has this id.`); continue; }
    if (![pl.x, pl.y].every(isNum) || (pl.angle !== undefined && !isNum(pl.angle))) {
      problems.push(`${label}: a position or angle is not a number.`); continue;
    }
    if (pl.flip !== undefined && typeof pl.flip !== "boolean") { problems.push(`${label}: "flip" is not true or false.`); continue; }
    const sheet = pl.sheet === undefined ? 0 : pl.sheet;
    if (!Number.isInteger(sheet) || sheet < 0) { problems.push(`${label}: the sheet is not right.`); continue; }
    const copies = used.get(part.id) || new Set();
    used.set(part.id, copies);
    let copy = pl.copy;
    if (copy === undefined) { copy = 0; while (copies.has(copy)) copy++; }
    if (!Number.isInteger(copy) || copy < 0 || copy >= part.copies) { problems.push(`${label}: there is no copy ${copy}.`); continue; }
    if (copies.has(copy)) { problems.push(`${label}: copy ${copy} is placed twice.`); continue; }
    copies.add(copy);
    if (pl.check !== part.check) problems.push(`${label} copy ${copy}: its check is not the part's.`);
    const flip = pl.flip === true;
    if (flip && part.up !== "any") problems.push(`${label} copy ${copy}: it has a side that has to face up, so it cannot be turned over.`);
    const angle = pl.angle === undefined ? 0 : pl.angle;
    if (!angleAllowed(part, angle)) problems.push(`${label}: it must keep its grain, and ${angle} degrees is not allowed.`);
    const loops = partLoops(part, "dense");
    const outline = place(loops.outline, angle, pl.x, pl.y, flip, part.w);
    const item = {
      id: part.id, copy, sheet, angle, flip, x: pl.x, y: pl.y, outline,
      holes: loops.holes.map((h) => place(h, angle, pl.x, pl.y, flip, part.w)),
    };
    item.box = prep(item).outline.box;
    const b = item.box;
    if (b.x0 < m - TOL || b.y0 < m - TOL || b.x1 > W - m + TOL || b.y1 > H - m + TOL) {
      problems.push(`${label} copy ${copy}: it is closer than ${m} mm to the sheet edge.`);
    }
    placed.push(item);
  }
  const d = minGap === undefined ? data.settings.distance : minGap;
  // closer than they may be: by the gap between them, or at a distance of 0 (where touching is fine) by overlapping
  const tooClose = (A, B, g) => (d > TOL ? g < d - TOL : g === 0 && overlaps(A, B));
  const zones = new Map((data.settings.keepOut || []).map((z) => {
    const { outline, holes } = partLoops(z, "dense");
    return [z, { outline, holes }];
  }));
  for (const item of placed) {
    for (const z of zonesOn(data, item.sheet)) {
      const g = gap(item, zones.get(z), d + 1);
      if (!tooClose(item, zones.get(z), g)) continue;
      const name = `no-go zone ${data.settings.keepOut.indexOf(z) + 1}`;
      problems.push(g === 0 ? `"${item.id}" copy ${item.copy} overlaps ${name}.`
        : `"${item.id}" copy ${item.copy} is ${g.toFixed(3)} mm from ${name}, closer than ${d} mm.`);
    }
  }
  const limit = data.settings.maxSheets;
  if (limit && placed.some((p) => p.sheet >= limit)) problems.push(`The layout uses more than ${limit} sheet${limit === 1 ? "" : "s"}.`);
  for (let i = 0; i < placed.length; i++) {
    for (let j = 0; j < i; j++) {
      const A = placed[i], B = placed[j];
      if (A.sheet !== B.sheet) continue;
      if (A.box.x0 > B.box.x1 + d || B.box.x0 > A.box.x1 + d || A.box.y0 > B.box.y1 + d || B.box.y0 > A.box.y1 + d) continue;
      const g = gap(A, B);
      if (tooClose(A, B, g)) {
        problems.push(g === 0
          ? `"${A.id}" copy ${A.copy} overlaps "${B.id}" copy ${B.copy}.`
          : `"${A.id}" copy ${A.copy} is ${g.toFixed(3)} mm from "${B.id}" copy ${B.copy}, closer than ${d} mm.`);
      }
    }
  }
  const missing = [];
  for (const p of data.parts) {
    const n = p.copies - (used.get(p.id) || new Set()).size;
    if (n > 0) missing.push({ id: p.id, count: n });
  }
  return { problems, placed, missing };
}
