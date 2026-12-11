// Parts in other parts' holes (trial, branch part-in-hole). Two ways:
//  - openHoles: a hole big enough for a part gets a channel to the outside in the outline the packer sees, so the
//    packer can put parts in it like in any notch (the part itself is cut whole: the channel is only in its outline).
//  - fill: holes are filled first (engine-sparrow's fill: fillRequest, planOf), and a part with parts in its holes is
//    packed as one (applyFill).
import { ClipperLib } from "./vendor/clipper.js";
import { partLoops, allowedAngles, angleAllowed } from "./format.js";
import { place } from "./check.js";
import { holding } from "./shapes.js";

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

// ---------------------------------------------------------------- filling holes first (the engine's fill)

/**
 * An export with each filled copy (`plan`: planOf's) as a part of its own, its contents' copies taken away: { data,
 * expand }, expand(layout) → the layout for the original export, the contents placed with their hosts.
 */
export function applyFill(data, plan) {
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  const left = new Map(data.parts.map((p) => [p.id, p.copies]));
  // contents can hold contents of their own (a part in a part in a hole): walked depth first
  const walk = (contents, f) => { for (const c of contents) { f(c); walk(c.contents || [], f); } };
  for (const f of plan) {
    left.set(f.host, left.get(f.host) - 1);
    walk(f.contents, (c) => left.set(c.id, left.get(c.id) - 1));
  }
  const parts = data.parts.filter((p) => left.get(p.id) > 0).map((p) => ({ ...p, copies: left.get(p.id) }));
  // (a filled part turns as freely as its host would: the 45° passes too, as a big plate that only fits the sheet on
  // the slant needs. Only a grain limits it: its own, or a content's, to the angles that keep every one on its grain)
  const grained = [];
  plan.forEach((f, i) => {
    const host = byId.get(f.host);
    let flip = host.up === "any", grain = !!host.angles;
    walk(f.contents, (c) => { const p = byId.get(c.id); if (p.up !== "any") flip = false; if (p.angles) grain = true; });
    const { angles: _own, ...rest } = host;
    parts.push({ ...rest, id: `${host.id}#filled${i}`, copies: 1, up: flip ? "any" : "fixed" });
    if (grain) grained.push(parts.length - 1);
  });
  const expand = (layout) => {
    const copies = new Map();
    const next = (id) => { const c = copies.get(id) || 0; copies.set(id, c + 1); return c; };
    const placements = [];
    // each content where it lies on the sheet: its host's place there after its own in the host's frame
    const put = (hostPl, host, contents) => {
      for (const c of contents) {
        const part = byId.get(c.id);
        const pl = { ...compose(hostPl, host, { ...c, w: part.w }), id: part.id, copy: next(part.id), check: part.check };
        placements.push(pl);
        put(pl, part, c.contents || []);
      }
    };
    for (const pl of layout.placements) {
      const m = /^(.*)#filled(\d+)$/.exec(pl.id);
      if (!m) { placements.push({ ...pl, copy: next(pl.id) }); continue; }
      const host = byId.get(m[1]);
      const at = { ...pl, id: host.id, copy: next(host.id), check: host.check };
      placements.push(at);
      put(at, host, plan[Number(m[2])].contents);
    }
    return { ...layout, placements };
  };
  for (const k of grained) {
    const filled = parts[k];
    const keeps = (angle) => expand({ placements: [{ id: filled.id, copy: 0, sheet: 0, x: 0, y: 0, angle }] })
      .placements.every((pl) => angleAllowed(byId.get(pl.id), pl.angle));
    filled.angles = allowedAngles(byId.get(filled.id.replace(/#filled\d+$/, ""))).filter(keeps);
    // (a grained content turned over would read its grain the other way: kept the way it lies)
    filled.up = "fixed";
  }
  let moved = 0;
  for (const f of plan) walk(f.contents, () => moved++);
  return { data: { ...data, parts }, expand, moved };
}

/** The engine's fill request (engine-sparrow's FillRequest) for an export. */
export function fillRequest(data, { seed = 1, samples, poles, smallFirst = false } = {}) {
  const D = data.settings.distance;
  const side = smallestSide(data);
  const quarter = (p) => allowedAngles(p).every((a) => a % 90 === 0);
  const loops = data.parts.map((p) => partLoops(p, "coarse"));
  const holes = data.parts.map((p, i) => (quarter(p) ? roomyHoles(loops[i].holes, D, side) : []));
  // the biggest room in any hole (its box after the distance, sides sorted): a part whose box can't fit it is not
  // read in for the fill (reading parts in is most of the fill's time, and the big ones are the slow ones)
  const rooms = holes.flat().flatMap((h) => shrink(h, D)).map((h) => { const b = boxOf(h); return [Math.min(b.w, b.h), Math.max(b.w, b.h)]; });
  const fits = (p, i) => {
    const b = boxOf(loops[i].outline), s = [Math.min(b.w, b.h), Math.max(b.w, b.h)];
    return rooms.some((r) => s[0] <= r[0] && s[1] <= r[1]);
  };
  // (a part with angles of its own, such as every 15°, that a quarter turn of its host keeps on them: the host still
  // turns freely)
  const turnsWith = (p) => { const as = allowedAngles(p); return as.every((a) => as.some((b) => Math.abs(((a + 90) % 360) - b) < 1e-6)); };
  return {
    distance: D,
    seed,
    ...(samples ? { samples } : {}),
    ...(poles ? { poles } : {}),
    ...(smallFirst ? { small_first: true } : {}),
    parts: data.parts.map((p, i) => ({
      outline: holding(loops[i].outline, 0.1).map((q) => [q.x, q.y]),
      holes: holes[i].map((h) => h.map((q) => [q.x, q.y])),
      w: p.w,
      copies: p.copies,
      angles: allowedAngles(p),
      flip: p.up === "any",
      content: (quarter(p) || turnsWith(p)) && fits(p, i),
    })),
  };
}

/** The engine's answer to fillRequest as a plan (fillPlan's form). */
export function planOf(data, filled) {
  const of = (contents = []) => contents.map((c) => ({
    id: data.parts[c.part].id, angle: c.angle, flip: c.flip, x: c.x, y: c.y,
    ...(c.contents?.length ? { contents: of(c.contents) } : {}),
  }));
  return filled.map((f) => ({ host: data.parts[f.host].id, contents: of(f.contents) }));
}

/**
 * A frame of the fill working (engine-sparrow's FillFrame) as a watched pass's frame: the host copy on the first sheet,
 * at its margin, with what is in its holes so far. stage "fill" (`part` went in) or "full" (no room left for it).
 */
export function fillFrame(data, f) {
  const plan = planOf(data, [{ host: f.host, contents: f.contents }]);
  const m = data.settings.sheet?.margin ?? 0;
  const layout = applyFill(data, plan).expand({ settings: data.settings, placements: [{ id: `${plan[0].host}#filled0`, copy: 0, sheet: 0, x: m, y: m, angle: 0 }] });
  return {
    pass: -1, sheet: 0, stage: f.stage === "in" ? "fill" : "full", part: f.part == null ? null : data.parts[f.part].id,
    layout, host: plan[0].host, copy: f.copy, inside: layout.placements.length - 1,
  };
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
