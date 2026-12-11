// Parts in other parts' holes (trial, branch part-in-hole). Two ways:
//  - openHoles: a hole big enough for a part gets a channel to the outside in the outline the packer sees, so the
//    packer can put parts in it like in any notch (the part itself is cut whole: the channel is only in its outline).
//  - fillHoles: holes are filled first, greedily, and a part with parts in its holes is packed as one.
import { ClipperLib } from "./vendor/clipper.js";
import { partLoops, allowedAngles } from "./format.js";
import { place } from "./check.js";
import { holding, simplify } from "./shapes.js";

/** mm: the filling works on outlines simplified this much (still holding the part, holes still inside the hole). */
const FILL_TOL = 0.5;

const S = 100000; // Clipper's integers: 1e-5 mm
const toC = (pts) => pts.map((p) => ({ X: Math.round(p.x * S), Y: Math.round(p.y * S) }));
const fromC = (path) => path.map((p) => ({ x: p.X / S, y: p.Y / S }));
const areaOf = (q) => {
  let a = 0;
  for (let i = 0; i < q.length; i++) { const p = q[i], n = q[(i + 1) % q.length]; a += p.x * n.y - n.x * p.y; }
  return a / 2;
};
const boxOf = (q) => {
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const p of q) { x0 = Math.min(x0, p.x); y0 = Math.min(y0, p.y); x1 = Math.max(x1, p.x); y1 = Math.max(y1, p.y); }
  return { x0, y0, x1, y1, w: x1 - x0, h: y1 - y0 };
};

/** Clipper offset of closed loops by `by` mm (negative shrinks), mitred. */
function offset(loops, by) {
  const o = new ClipperLib.ClipperOffset(2, 0.25 * S);
  for (const l of loops) o.AddPath(toC(l), ClipperLib.JoinType.jtMiter, ClipperLib.EndType.etClosedPolygon);
  const out = new ClipperLib.Paths();
  o.Execute(out, by * S);
  return out.map(fromC);
}

/** A hole loop shrunk by `by` mm (its pieces, if it falls apart). */
export function shrink(hole, by) {
  return offset([hole], -by).filter((l) => Math.abs(areaOf(l)) > 0);
}

/** The narrowest side of each part's box over its allowed angles, the smallest of them all: what a hole must hold. */
export function smallestSide(data) {
  let min = Infinity;
  for (const p of data.parts) {
    const o = partLoops(p, "coarse").outline;
    for (const a of allowedAngles(p)) { const b = boxOf(place(o, a, 0, 0)); min = Math.min(min, b.w, b.h); }
  }
  return min;
}

/** The holes of a part that a part of at least `side` mm could go in, `distance` from the hole's edge. */
export function roomyHoles(holes, distance, side) {
  return holes.filter((h) => offset([h], -distance).some((s) => { const b = boxOf(s); return Math.min(b.w, b.h) >= side; }));
}

/** Closest points of loop A's vertices to loop B's sides and B's vertices to A's sides: [a, b]. */
function closest(A, B) {
  let best = null, d = Infinity;
  const near = (p, Q, flip) => {
    for (let i = 0; i < Q.length; i++) {
      const a = Q[i], b = Q[(i + 1) % Q.length], dx = b.x - a.x, dy = b.y - a.y, len = dx * dx + dy * dy;
      const t = len ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len)) : 0;
      const q = { x: a.x + t * dx, y: a.y + t * dy }, e = Math.hypot(p.x - q.x, p.y - q.y);
      if (e < d) { d = e; best = flip ? [q, p] : [p, q]; }
    }
  };
  for (const p of A) near(p, B, false);
  for (const p of B) near(p, A, true);
  return best;
}

/**
 * The outline with the given holes opened to the outside: each hole and a channel `width` wide from it to the nearest
 * point of the outline are cut out of it. A simple polygon (counterclockwise), or null when that doesn't come out.
 */
export function openHoles(outline, holes, width) {
  if (!holes.length) return outline;
  // the biggest first; a hole whose channel would cut the part in two (or leave a hole) stays closed
  let best = outline, open = [];
  for (const h of holes.slice().sort((a, b) => Math.abs(areaOf(b)) - Math.abs(areaOf(a)))) {
    const tried = cut(outline, [...open, h], width);
    if (tried) { best = tried; open = [...open, h]; }
  }
  return open.length ? best : null;
}

function cut(outline, holes, width) {
  const cuts = [];
  for (const h of holes) {
    const [a, b] = closest(h, outline);
    const len = Math.hypot(b.x - a.x, b.y - a.y) || 1;
    const ux = (b.x - a.x) / len, uy = (b.y - a.y) / len, nx = -uy * width / 2, ny = ux * width / 2;
    const s = { x: a.x - ux, y: a.y - uy }, e = { x: b.x + ux, y: b.y + uy }; // 1 mm past both ends
    cuts.push([{ x: s.x + nx, y: s.y + ny }, { x: e.x + nx, y: e.y + ny }, { x: e.x - nx, y: e.y - ny }, { x: s.x - nx, y: s.y - ny }]);
    cuts.push(h);
  }
  const c = new ClipperLib.Clipper();
  c.AddPath(toC(outline), ClipperLib.PolyType.ptSubject, true);
  // (all one way round, so where a channel runs into its hole the two add up instead of cancelling)
  c.AddPaths(cuts.map((q) => (areaOf(q) < 0 ? q.slice().reverse() : q)).map(toC), ClipperLib.PolyType.ptClip, true);
  const out = new ClipperLib.Paths();
  c.Execute(ClipperLib.ClipType.ctDifference, out, ClipperLib.PolyFillType.pftNonZero, ClipperLib.PolyFillType.pftNonZero);
  // the part's own material: the biggest piece; anything else (a sliver cut off by a channel) is left out only if tiny
  const loops = out.map(fromC).sort((p, q) => Math.abs(areaOf(q)) - Math.abs(areaOf(p)));
  if (!loops.length || loops.some((l) => areaOf(l) < 0)) return null;           // a hole left: not opened
  if (loops.slice(1).some((l) => Math.abs(areaOf(l)) > 1)) return null;          // cut in two
  const poly = loops[0];
  return areaOf(poly) < 0 ? poly.reverse() : poly;
}

// ---------------------------------------------------------------- filling holes first

const neg = (pts) => pts.map((p) => ({ x: -p.x, y: -p.y }));

/** Clipper boolean on paths. */
function bool(type, subject, clip) {
  const c = new ClipperLib.Clipper();
  c.AddPaths(subject, ClipperLib.PolyType.ptSubject, true);
  if (clip.length) c.AddPaths(clip, ClipperLib.PolyType.ptClip, true);
  const out = new ClipperLib.Paths();
  c.Execute(type, out, ClipperLib.PolyFillType.pftNonZero, ClipperLib.PolyFillType.pftNonZero);
  return out;
}

/** Translations t (Clipper paths) with t + B inside the loop H (both {x, y}, B about its own origin). */
function insideFit(H, B) {
  const sweep = ClipperLib.Clipper.MinkowskiSum(toC(neg(B)), toC(H), true);   // t + B touches H's edge
  // what's left of H (moved by -B[0]) once the sweep is taken away: t + B[0] in H and t + B not across its edge
  const Hb = toC(H.map((p) => ({ x: p.x - B[0].x, y: p.y - B[0].y })));
  return bool(ClipperLib.ClipType.ctDifference, [Hb], sweep);
}

/** Translations t with t + B overlapping P. */
function overlapping(P, B) {
  const sweep = ClipperLib.Clipper.MinkowskiSum(toC(neg(B)), toC(P), true);
  const inP = toC(P.map((p) => ({ x: p.x - B[0].x, y: p.y - B[0].y })));     // B inside P
  const holdsP = toC(neg(B).map((q) => ({ x: q.x + P[0].x, y: q.y + P[0].y }))); // P inside B
  // one region first: the sweep's own holes (B inside P, P inside B) would cancel those two out if just put side by side
  return bool(ClipperLib.ClipType.ctUnion, sweep, [inP, holdsP].map((q) => (ClipperLib.Clipper.Orientation(q) ? q : q.reverse())));
}

/** Clipper paths shrunk by 2 µm: the slivers Clipper's rounding leaves along shared edges go. */
function solid(paths) {
  if (!paths.length) return paths;
  const o = new ClipperLib.ClipperOffset(2, 0.25 * S);
  o.AddPaths(paths, ClipperLib.JoinType.jtMiter, ClipperLib.EndType.etClosedPolygon);
  const out = new ClipperLib.Paths();
  o.Execute(out, -0.002 * S);
  return out;
}

/** The lowest, then leftmost, point of the paths' area (a vertex), or null. */
function lowestLeft(paths) {
  // (and a place that is a sliver under 0.01 mm² is no place: what Clipper's rounding leaves where the regions meet)
  paths = solid(paths.filter((f) => Math.abs(ClipperLib.Clipper.Area(f)) > 0.01 * S * S)).filter((f) => Math.abs(ClipperLib.Clipper.Area(f)) > 0.001 * S * S);
  let best = null;
  for (const path of paths) for (const p of path) if (!best || p.Y < best.Y || (p.Y === best.Y && p.X < best.X)) best = p;
  return best && { x: best.X / S, y: best.Y / S };
}

/**
 * Which parts go in which big parts' holes, greedily (the biggest host first, its biggest hole first, the biggest part
 * that fits first, at the lowest then leftmost place): [{ host: id, contents: [{ id, angle, flip, x, y }] }], one
 * entry per filled copy, the contents placed in the host's own frame.
 */
export function fillPlan(data, { grow = (data.settings.distance + 0.01) / 2 } = {}) {
  const side = smallestSide(data);
  const D = data.settings.distance;
  const info = data.parts.map((p) => {
    const L = partLoops(p, "coarse");
    const grown = offset([holding(L.outline, FILL_TOL)], grow).sort((a, b) => Math.abs(areaOf(b)) - Math.abs(areaOf(a)))[0];
    return { p, L, grown, area: Math.abs(areaOf(L.outline)), grownArea: Math.abs(areaOf(grown)), left: p.copies };
  });
  // contents: parts whose angles are quarter turns (their own or the default), so any quarter turn of the host keeps them right
  const quarter = (p) => allowedAngles(p).every((a) => a % 90 === 0);
  const hostsOrder = info.filter((x) => quarter(x.p) && roomyHoles(x.L.holes, D, side).length)
    .sort((a, b) => b.area - a.area);
  const filled = [];                       // { host: info, flip, contents: [{ info, angle, flip, x, y }] }
  const isHost = new Set();
  for (const host of hostsOrder) {
    const holes = roomyHoles(host.L.holes, D, side).map((h) => offset([simplify(h, FILL_TOL)], -grow - FILL_TOL)).flat()
      .filter((h) => areaOf(h) !== 0).map((h) => (areaOf(h) < 0 ? h.slice().reverse() : h))
      .sort((a, b) => areaOf(b) - areaOf(a));
    for (let copy = 0; copy < host.left; ) {
      const contents = [];
      // grown outlines placed in this copy's holes: all of them, as hole loops can overlap (a hole and a pocket's
      // loop round it, say)
      const placed = [];
      for (const H of holes) {
        const hb = boxOf(H);
        let room = areaOf(H);
        // every way a part could go in, biggest part first; one that doesn't fit now won't later (only more is in it)
        const ways = [];
        for (const c of info) {
          if (c === host || isHost.has(c) || c.left <= 0 || !quarter(c.p) || c.grownArea > room) continue;
          for (const flip of c.p.up === "any" ? [false, true] : [false]) {
            for (const angle of allowedAngles(c.p)) {
              const B = place(c.grown, angle, 0, 0, flip, c.p.w);
              const bb = boxOf(B);
              if (bb.w <= hb.w && bb.h <= hb.h) ways.push({ c, flip, angle, B });
            }
          }
        }
        ways.sort((a, b) => b.c.area - a.c.area);
        const fits = new Map();
        for (let i = 0; i < ways.length; i++) {
          const w = ways[i];
          if (w.dead || w.c.left <= 0 || w.c.grownArea > room) continue;
          let free = fits.get(w) ?? solid(insideFit(H, w.B));
          fits.set(w, free);
          if (!free.length) { w.dead = true; continue; }
          if (placed.length) free = bool(ClipperLib.ClipType.ctDifference, free, placed.flatMap((P) => overlapping(P, w.B)));
          const t = lowestLeft(free.filter((f) => ClipperLib.Clipper.Area(f) > 0));
          if (!t) { w.dead = true; continue; }
          const np = w.B.map((p) => ({ x: p.x + t.x, y: p.y + t.y }));
          placed.push(np);
          contents.push({ info: w.c, angle: w.angle, flip: w.flip, x: t.x, y: t.y });
          w.c.left--;
          room -= w.c.grownArea;
          i = -1;                            // the biggest first again: another copy may go in too
        }
      }
      if (!contents.length) break;          // the next copies' holes would stay empty too
      filled.push({ host, contents });
      isHost.add(host);
      host.left--;
    }
  }
  return filled.map((f) => ({ host: f.host.p.id, contents: f.contents.map(({ info, ...c }) => ({ id: info.p.id, ...c })) }));
}

/**
 * An export with each filled copy (`plan`: fillPlan's) as a part of its own, its contents' copies taken away: { data,
 * expand }, expand(layout) → the layout for the original export, the contents placed with their hosts.
 */
export function applyFill(data, plan) {
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  const left = new Map(data.parts.map((p) => [p.id, p.copies]));
  for (const f of plan) {
    left.set(f.host, left.get(f.host) - 1);
    for (const c of f.contents) left.set(c.id, left.get(c.id) - 1);
  }
  const parts = data.parts.filter((p) => left.get(p.id) > 0).map((p) => ({ ...p, copies: left.get(p.id) }));
  plan.forEach((f, i) => {
    const host = byId.get(f.host);
    const flip = host.up === "any" && f.contents.every((c) => byId.get(c.id).up === "any");
    parts.push({ ...host, id: `${host.id}#filled${i}`, copies: 1, up: flip ? "any" : "fixed", angles: allowedAngles(host) });
  });
  const expand = (layout) => {
    const copies = new Map();
    const next = (id) => { const c = copies.get(id) || 0; copies.set(id, c + 1); return c; };
    const placements = [];
    for (const pl of layout.placements) {
      const m = /^(.*)#filled(\d+)$/.exec(pl.id);
      if (!m) { placements.push({ ...pl, copy: next(pl.id) }); continue; }
      const host = byId.get(m[1]);
      placements.push({ ...pl, id: host.id, copy: next(host.id), check: host.check });
      for (const c of plan[Number(m[2])].contents) {
        const part = byId.get(c.id);
        placements.push({ ...compose(pl, host, { ...c, w: part.w }), id: part.id, copy: next(part.id), check: part.check });
      }
    }
    return { ...layout, placements };
  };
  return { data: { ...data, parts }, expand, moved: plan.reduce((n, f) => n + f.contents.length, 0) };
}

/** fillPlan, then applyFill. */
export function fillHoles(data, options) {
  const plan = fillPlan(data, options);
  return { plan, ...applyFill(data, plan) };
}

/** A content's placement on the sheet: the host's placement after the content's own (in the host's frame). */
function compose(hostPl, host, c) {
  // affine maps p → A p + b for each: place() is mirror (x → w − x), turn, move
  const aff = (angle, x, y, flip, w) => {
    const r = (angle * Math.PI) / 180, co = Math.cos(r), si = Math.sin(r);
    const R = [[co, -si], [si, co]];
    if (!flip) return { A: R, b: [x, y] };
    return { A: [[-co, -si], [-si, co]], b: [x + co * w, y + si * w] };
  };
  const H = aff(hostPl.angle, hostPl.x, hostPl.y, hostPl.flip === true, host.w);
  const C = aff(c.angle, c.x, c.y, c.flip, c.w);
  const A = [[H.A[0][0] * C.A[0][0] + H.A[0][1] * C.A[1][0], H.A[0][0] * C.A[0][1] + H.A[0][1] * C.A[1][1]],
             [H.A[1][0] * C.A[0][0] + H.A[1][1] * C.A[1][0], H.A[1][0] * C.A[0][1] + H.A[1][1] * C.A[1][1]]];
  const b = [H.A[0][0] * C.b[0] + H.A[0][1] * C.b[1] + H.b[0], H.A[1][0] * C.b[0] + H.A[1][1] * C.b[1] + H.b[1]];
  const flip = A[0][0] * A[1][1] - A[0][1] * A[1][0] < 0;
  const round = (v) => Math.round(v * 1000) / 1000;
  const snap = (a) => { const q = ((Math.round(a) % 360) + 360) % 360; return Math.abs(a - Math.round(a)) < 1e-6 ? q : ((a % 360) + 360) % 360; };
  if (!flip) {
    const angle = snap((Math.atan2(A[1][0], A[0][0]) * 180) / Math.PI);
    return { sheet: hostPl.sheet, x: round(b[0]), y: round(b[1]), angle };
  }
  const angle = snap((Math.atan2(-A[1][0], -A[0][0]) * 180) / Math.PI);
  const r = (angle * Math.PI) / 180, w = c.w;
  return { sheet: hostPl.sheet, x: round(b[0] - Math.cos(r) * w), y: round(b[1] - Math.sin(r) * w), angle, flip: true };
}
