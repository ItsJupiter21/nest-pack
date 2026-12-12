// The export of Onshape's Sheet layout feature (format "nest-layout 3"): reading and checking its text, and turning its
// exact edges into polygons. Millimetres, y up, angles counterclockwise.
//
// A loop is flat (x, y, edge) triples. Each entry starts a piece that runs to the next entry, or back to its own point
// for a loop of one piece. edge is 0 for a straight piece, a number for an arc (its bulge, tan(sweep / 4), positive
// counterclockwise), or a B-spline { degree, knots (0..1), points [x, y, ...], weights?, periodic? }.

export const FORMAT = "nest-layout 3";
/** FORMAT plus no-go zones (settings.keepOut) and a limit on the sheets (settings.maxSheets). Both are read. */
export const FORMAT_ZONES = "nest-layout 4";
export const MAX_COPIES = 1000;
/** mm: how far a spline's ends may be from the points it runs between. */
export const SPLINE_END_TOL = 0.005;
/** mm: the polygon the packer uses lies at most this far outside the part. */
export const COARSE = 0.1;
/** mm: splines in the polygon the checker uses lie at most this far outside the part. Arcs stay exact there. */
export const DENSE = 0.001;

const isNum = (v) => typeof v === "number" && Number.isFinite(v);
const norm = (a) => ((a % 360) + 360) % 360;

// ---------------------------------------------------------------- pieces

// A B-spline evaluated as in Onshape: homogeneous de Boor over [knots[p], knots[n]], n control points.
function makeSpline(e) {
  const p = e.degree, U = e.knots, n = e.points.length / 2;
  const w = e.weights || null;
  // Homogeneous control points.
  const P = [];
  for (let i = 0; i < n; i++) {
    const wi = w ? w[i] : 1;
    P.push([e.points[2 * i] * wi, e.points[2 * i + 1] * wi, wi]);
  }
  // The derivative's control points: a B-spline of degree p - 1 on U[1 .. n + p - 1].
  const D = [];
  for (let i = 0; i < n - 1; i++) {
    const du = U[i + p + 1] - U[i + 1];
    const f = du > 0 ? p / du : 0;
    D.push([(P[i + 1][0] - P[i][0]) * f, (P[i + 1][1] - P[i][1]) * f, (P[i + 1][2] - P[i][2]) * f]);
  }
  const V = U.slice(1);
  const deBoor = (ctrl, deg, knots, span, u) => {
    const d = [];
    for (let j = 0; j <= deg; j++) d.push(ctrl[span - deg + j].slice());
    for (let r = 1; r <= deg; r++) {
      for (let j = deg; j >= r; j--) {
        const i = span - deg + j;
        const den = knots[i + deg - r + 1] - knots[i];
        const a = den > 0 ? (u - knots[i]) / den : 0;
        for (let c = 0; c < 3; c++) d[j][c] = (1 - a) * d[j - 1][c] + a * d[j][c];
      }
    }
    return d[deg];
  };
  const a = U[p], b = U[n];
  // The spans: [U[k], U[k + 1]] of positive length, p <= k < n.
  const spans = [];
  for (let k = p; k < n; k++) if (U[k + 1] > U[k]) spans.push({ k, u0: U[k], u1: U[k + 1] });
  const point = (u, k) => {
    const h = deBoor(P, p, U, k, u);
    return { x: h[0] / h[2], y: h[1] / h[2] };
  };
  const tangent = (u, k) => {
    const h = deBoor(P, p, U, k, u);
    // The derivative's span is k - 1 in its own knots (U without its first knot).
    const dh = p > 0 ? deBoor(D, p - 1, V, k - 1, u) : [0, 0, 0];
    const x = h[0] / h[2], y = h[1] / h[2];
    return { x: (dh[0] - dh[2] * x) / h[2], y: (dh[1] - dh[2] * y) / h[2] };
  };
  return { kind: "spline", a, b, spans, point, tangent };
}

// An arc from p to q with bulge b, as a curve over [0, 1].
function makeArc(p, q, bulge) {
  const sweep = 4 * Math.atan(bulge);
  const dx = q.x - p.x, dy = q.y - p.y, chord = Math.hypot(dx, dy);
  const k = Math.cos(sweep / 2) / Math.sin(sweep / 2) / 2;
  const c = { x: (p.x + q.x) / 2 - dy * k, y: (p.y + q.y) / 2 + dx * k };
  const r = chord / (2 * Math.abs(Math.sin(sweep / 2)));
  const a0 = Math.atan2(p.y - c.y, p.x - c.x);
  return {
    kind: "arc", bulge, a: 0, b: 1, spans: [{ k: 0, u0: 0, u1: 1 }],
    point: (u) => ({ x: c.x + r * Math.cos(a0 + u * sweep), y: c.y + r * Math.sin(a0 + u * sweep) }),
    tangent: (u) => ({ x: -r * sweep * Math.sin(a0 + u * sweep), y: r * sweep * Math.cos(a0 + u * sweep) }),
  };
}

function splineOk(e) {
  if (!e || typeof e !== "object" || Array.isArray(e)) return false;
  const p = e.degree;
  if (!Number.isInteger(p) || p < 1 || p > 25) return false;
  if (!Array.isArray(e.points) || e.points.length % 2 || !e.points.every(isNum)) return false;
  const n = e.points.length / 2;
  if (n < p + 1) return false;
  if (!Array.isArray(e.knots) || e.knots.length !== n + p + 1 || !e.knots.every(isNum)) return false;
  for (let i = 1; i < e.knots.length; i++) if (e.knots[i] < e.knots[i - 1]) return false;
  if (!(e.knots[n] > e.knots[p])) return false;
  if (e.weights !== undefined && !(Array.isArray(e.weights) && e.weights.length === n && e.weights.every((w) => isNum(w) && w > 0))) return false;
  if (e.periodic !== undefined && typeof e.periodic !== "boolean") return false;
  return true;
}

// A loop's entries [{x, y, edge}], or a message saying what is wrong.
function readEntries(list) {
  if (!Array.isArray(list) || list.length % 3 || !list.length) return "it is not a list of x, y, edge triples";
  const out = [];
  for (let i = 0; i < list.length; i += 3) {
    const [x, y, edge] = [list[i], list[i + 1], list[i + 2]];
    if (!isNum(x) || !isNum(y)) return "a point is not a number";
    if (!isNum(edge) && !splineOk(edge)) return "an edge is neither a number nor a B-spline";
    out.push({ x, y, edge });
  }
  if (out.length === 1 && isNum(out[0].edge)) return "a loop of one piece has to be a spline";
  if (out.length === 2 && out.every((e) => e.edge === 0)) return "two straight pieces do not close a loop";
  return out;
}

// The curves of a loop's pieces: { p, q, curve } with curve undefined for a straight piece. Throws a message when a
// spline does not run from its point to the next.
function piecesOf(entries) {
  return entries.map((e, i) => {
    const p = { x: e.x, y: e.y };
    const next = entries[(i + 1) % entries.length];
    const q = { x: next.x, y: next.y };
    if (e.edge === 0) return { p, q };
    const curve = isNum(e.edge) ? makeArc(p, q, e.edge) : makeSpline(e.edge);
    if (curve.kind === "spline") {
      const s = curve.point(curve.a, curve.spans[0].k), t = curve.point(curve.b, curve.spans[curve.spans.length - 1].k);
      if (Math.hypot(s.x - p.x, s.y - p.y) > SPLINE_END_TOL || Math.hypot(t.x - q.x, t.y - q.y) > SPLINE_END_TOL) {
        throw "a spline does not run from its point to the next";
      }
    }
    return { p, q, curve };
  });
}

// Signed area of a loop's true shape (positive counterclockwise), from 64 points along every curve.
function trueArea(pieces) {
  let a = 0, last = null;
  const add = (pt) => { if (last) a += (last.x * pt.y - pt.x * last.y) / 2; last = pt; };
  for (const piece of pieces) {
    add(piece.p);
    if (piece.curve) {
      for (const s of piece.curve.spans) for (let j = 1; j <= 16; j++) {
        const u = s.u0 + ((s.u1 - s.u0) * j) / 16;
        if (u < piece.curve.b) add(piece.curve.point(u, s.k));
      }
    }
  }
  add(pieces[0].p);
  return a;
}

// The same loop run the other way.
function reverseEntries(entries) {
  const n = entries.length, out = [];
  for (let i = n - 1; i >= 0; i--) {
    const next = entries[(i + 1) % n];
    out.push({ x: next.x, y: next.y, edge: reverseEdge(entries[i].edge) });
  }
  return out;
}
function reverseEdge(edge) {
  if (isNum(edge)) return edge === 0 ? 0 : -edge;
  const U = edge.knots, a = U[0], b = U[U.length - 1];
  const points = [];
  for (let i = edge.points.length - 2; i >= 0; i -= 2) points.push(edge.points[i], edge.points[i + 1]);
  const r = { ...edge, knots: U.map((k) => a + b - k).reverse(), points };
  if (edge.weights) r.weights = edge.weights.slice().reverse();
  return r;
}

// ---------------------------------------------------------------- polygons

const cross = (a, b) => a.x * b.y - a.y * b.x;
const unit = (v) => { const l = Math.hypot(v.x, v.y); return l > 0 ? { x: v.x / l, y: v.y / l } : null; };
const sub = (a, b) => ({ x: a.x - b.x, y: a.y - b.y });
function lineDist(pt, a, b) {
  const d = sub(b, a), l = Math.hypot(d.x, d.y);
  return l > 0 ? Math.abs(cross(d, sub(pt, a))) / l : Math.hypot(pt.x - a.x, pt.y - a.y);
}

// A curve's direction at u in span k; at a cusp, the direction to a point just after (or before) it.
function direction(curve, u, k, s) {
  const t = unit(curve.tangent(u, k));
  if (t) return t;
  const h = (s.u1 - s.u0) * 1e-6;
  const a = curve.point(Math.max(s.u0, u - h), k), b = curve.point(Math.min(s.u1, u + h), k);
  return unit(sub(b, a)) || { x: 1, y: 0 };
}

// Points after the curve's start that make a path holding the part, the part being on the left (outline
// counterclockwise, holes clockwise). Where the curve turns left (bulges out of the part) the path goes through
// corners of lines touching the curve; where it turns right, through points on it, so the chords lie outside the part.
// No point of the path is more than `tol` from the curve. The curve's end is left out: the next piece starts there.
function flattenCurve(curve, tol, out) {
  const turnMax = 0.5;                                 // radians per step at most
  const step = (s, u0, u1, P0, T0, P1, T1, depth) => {
    const um = (u0 + u1) / 2;
    const Pm = curve.point(um, s.k), Tm = direction(curve, um, s.k, s);
    const turn = Math.atan2(cross(T0, T1), T0.x * T1.x + T0.y * T1.y);
    let ok = Math.abs(turn) <= turnMax && cross(T0, Tm) * cross(Tm, T1) >= -1e-12;
    let corner = null;
    if (ok) {
      const c = cross(T0, T1);
      if (Math.abs(c) > 1e-12) {
        const t = cross(sub(P1, P0), T1) / c;            // P0 + t T0 is on the line through P1 along T1
        corner = { x: P0.x + t * T0.x, y: P0.y + t * T0.y };
        const back = cross(sub(P1, P0), T0) / c;         // P1 + back T1 is the same corner: behind P1
        if (t < -1e-12 || back > 1e-12) ok = false;
        else if (lineDist(corner, P0, P1) > tol) ok = false;
      } else if (lineDist(Pm, P0, P1) > tol) ok = false;
    }
    if (ok) {
      // The part must stay left of the path: check points along the curve.
      const path = turn > 0 && corner ? [P0, corner, P1] : [P0, P1];
      for (const f of [0.25, 0.5, 0.75]) {
        const Q = f === 0.5 ? Pm : curve.point(u0 + (u1 - u0) * f, s.k);
        for (let i = 0; i + 1 < path.length && ok; i++) {
          const d = sub(path[i + 1], path[i]), l = Math.hypot(d.x, d.y);
          if (l > 1e-12 && cross(d, sub(Q, path[i])) / l < -1e-9) ok = false;
        }
      }
    }
    if (!ok && depth < 40 && u1 - u0 > 1e-12 * (curve.b - curve.a)) {
      step(s, u0, um, P0, T0, Pm, Tm, depth + 1);
      step(s, um, u1, Pm, Tm, P1, T1, depth + 1);
      return;
    }
    if (turn > 0 && corner) out.push(corner);
    out.push(P1);
  };
  for (const s of curve.spans) {
    const parts = 4;
    let u0 = s.u0, P0 = curve.point(u0, s.k), T0 = direction(curve, u0, s.k, s);
    for (let j = 1; j <= parts; j++) {
      const u1 = s.u0 + ((s.u1 - s.u0) * j) / parts;
      const P1 = curve.point(u1, s.k), T1 = direction(curve, u1, s.k, s);
      step(s, u0, u1, P0, T0, P1, T1, 0);
      [u0, P0, T0] = [u1, P1, T1];
    }
  }
  out.pop();                                           // the curve's end: the next piece's start
}

// A loop as {x, y, b} points: b is the bulge of the piece starting there (0 straight). Arcs stay arcs when keepArcs.
function flattenPieces(pieces, tol, keepArcs) {
  const out = [];
  for (const piece of pieces) {
    if (!piece.curve || (keepArcs && piece.curve.kind === "arc")) {
      out.push({ x: piece.p.x, y: piece.p.y, b: piece.curve ? piece.curve.bulge : 0 });
      continue;
    }
    const pts = [];
    flattenCurve(piece.curve, tol, pts);
    out.push({ x: piece.p.x, y: piece.p.y, b: 0 });
    for (const pt of pts) out.push({ x: pt.x, y: pt.y, b: 0 });
  }
  return out;
}

// ---------------------------------------------------------------- parts

const cache = new WeakMap();

// A part's loops as pieces, the outline counterclockwise and holes clockwise whatever the export says. Throws a message.
function partPieces(part) {
  let hit = cache.get(part);
  if (hit && hit.pieces) return hit.pieces;
  const read = (list, outer) => {
    let entries = readEntries(list);
    if (typeof entries === "string") throw entries;
    let pieces = piecesOf(entries);
    if ((trueArea(pieces) > 0) !== outer) pieces = piecesOf(reverseEntries(entries));
    return pieces;
  };
  const pieces = { outline: read(part.outline, true), holes: (part.holes || []).map((h) => read(h, false)) };
  hit = hit || {};
  hit.pieces = pieces;
  cache.set(part, hit);
  return pieces;
}

/**
 * A part's polygons: { outline, holes }, loops of {x, y, b} points (b: the bulge of the piece starting there). "coarse"
 * (for packing) is all straight; "dense" (for checking) keeps arcs exact; a number is "coarse" with that tolerance (mm). Both hold the whole part: curves bulging out
 * of it get points outside, curves bulging in get points on them. The outline runs counterclockwise, holes clockwise.
 */
export function partLoops(part, kind = "dense") {
  const pieces = partPieces(part);
  const hit = cache.get(part);
  if (!hit[kind]) {
    // A number is a packing tolerance in mm: all straight, at most that far outside the part.
    const tol = typeof kind === "number" ? kind : kind === "coarse" ? COARSE : DENSE, keep = kind === "dense";
    hit[kind] = { outline: flattenPieces(pieces.outline, tol, keep), holes: pieces.holes.map((h) => flattenPieces(h, tol, keep)) };
  }
  return hit[kind];
}

/** Every exact curve of a part sampled at `count` points per span, for tests and drawings: { outline, holes }. */
export function sampleLoops(part, count = 64) {
  const pieces = partPieces(part);
  const sample = (loop) => {
    const pts = [];
    for (const piece of loop) {
      pts.push(piece.p);
      if (!piece.curve) continue;
      piece.curve.spans.forEach((s, i) => {
        for (let j = i ? 0 : 1; j < count; j++) pts.push(piece.curve.point(s.u0 + ((s.u1 - s.u0) * j) / count, s.k));
      });
    }
    return pts;
  };
  return { outline: sample(pieces.outline), holes: pieces.holes.map(sample) };
}

/**
 * The loop mirrored about x = w / 2 (a part turned over), still running the same way round: x -> w - x, arcs turned
 * the other way, and the order reversed.
 */
export function mirrorLoop(loop, w) {
  const n = loop.length, out = [];
  for (let i = n - 1; i >= 0; i--) {
    const next = loop[(i + 1) % n];
    out.push({ x: w - next.x, y: next.y, b: loop[i].b });
  }
  return out;
}

// ---------------------------------------------------------------- the text

/** The angles a part may lie at, 0 to 360. */
export function allowedAngles(part) {
  return part.angles ? [...new Set(part.angles.map(norm))] : [0, 90, 180, 270];
}
export function angleAllowed(part, angle) {
  if (!part.angles) return true;
  return part.angles.some((a) => {
    const diff = Math.abs(norm(a) - norm(angle));
    return Math.min(diff, 360 - diff) < 1e-6;
  });
}

/** What is wrong with an export's no-go zones and sheet limit, or null. */
function zoneProblem(d) {
  const { keepOut, maxSheets } = d.settings;
  if (d.format === FORMAT) {
    // (read as if they weren't there, parts would land on them)
    return keepOut === undefined && maxSheets === undefined ? null : `No-go zones and a sheet limit need "${FORMAT_ZONES}".`;
  }
  if (maxSheets !== undefined && !(Number.isInteger(maxSheets) && maxSheets > 0)) return "The number of sheets is not right.";
  if (keepOut === undefined) return null;
  if (!Array.isArray(keepOut)) return "The no-go zones are not a list.";
  for (const [i, z] of keepOut.entries()) {
    const name = `No-go zone ${i + 1}`;
    if (!z || typeof z !== "object") return `${name} is not right.`;
    const sheets = z.sheet === undefined ? [0] : [z.sheet].flat();
    if (!sheets.length || !sheets.every((s) => Number.isInteger(s) && s >= 0 && s < MAX_COPIES)) return `${name}: the sheet is not right.`;
    if (z.holes !== undefined && !Array.isArray(z.holes)) return `${name}: the holes are not a list.`;
    try {
      partPieces(z);
    } catch (message) {
      if (typeof message !== "string") throw message;
      return `${name}: ${message}.`;
    }
  }
  return null;
}

/** The text of an export (Nest's External tab or Sheet layout), or its parsed JSON. Gives { data } or { error }. */
export function parseExport(text) {
  let d = text;
  if (typeof text === "string") {
    try {
      d = JSON.parse(text);
    } catch {
      return { error: "This is not an export from Nest or Sheet layout. Copy all of the export and paste it again." };
    }
  }
  if (!d || typeof d !== "object" || Array.isArray(d)) return { error: "This is not an export from Nest or Sheet layout." };
  if (d.format === "nest-layout 2") {
    return { error: `This export is from an older Nest ("nest-layout 2"). Update Nest in your document and export again.` };
  }
  if (d.format !== FORMAT && d.format !== FORMAT_ZONES) {
    return { error: `This reads "${FORMAT}" and "${FORMAT_ZONES}", and this export is ` +
      (d.format === undefined ? "not from Nest or Sheet layout." : `"${String(d.format)}". Update the tool or the feature.`) };
  }
  if (d.units !== "mm") return { error: "The units must be mm." };
  const st = d.settings, s = st && st.sheet;
  if (!s || !isNum(s.width) || !isNum(s.height) || !isNum(s.margin) || s.width <= 0 || s.height <= 0 || s.margin < 0 ||
      s.width <= 2 * s.margin || s.height <= 2 * s.margin) {
    return { error: "The sheet size or margin is not right." };
  }
  if (!isNum(st.distance) || st.distance < 0) return { error: "The distance between parts is not right." };
  const zones = zoneProblem(d);
  if (zones) return { error: zones };
  if (!Array.isArray(d.parts) || !d.parts.length) return { error: "There are no parts in this export." };
  const seen = new Set();
  let total = 0;
  for (const p of d.parts) {
    const name = p && typeof p.id === "string" ? p.id : "";
    if (!name) return { error: "A part has no id." };
    if (seen.has(name)) return { error: `Two parts are called "${name}".` };
    seen.add(name);
    if (!Number.isInteger(p.copies) || p.copies < 0) return { error: `"${name}": the number of copies is not right.` };
    if (!isNum(p.w) || !isNum(p.h) || p.w < 0 || p.h < 0) return { error: `"${name}": the size is not right.` };
    if (p.up !== "fixed" && p.up !== "any") return { error: `"${name}": "up" is neither "fixed" nor "any".` };
    if (typeof p.check !== "string") return { error: `"${name}": it has no check.` };
    if (p.angles !== undefined && !(Array.isArray(p.angles) && p.angles.length && p.angles.every(isNum))) {
      return { error: `"${name}": the angles are not right.` };
    }
    if (p.holes !== undefined && !Array.isArray(p.holes)) return { error: `"${name}": the holes are not a list.` };
    try {
      partPieces(p);
    } catch (message) {
      if (typeof message !== "string") throw message;
      return { error: `"${name}": ${message}.` };
    }
    total += p.copies;
  }
  if (!total) return { error: "There are no copies to place." };
  if (total > MAX_COPIES) return { error: `${total} parts is too many (at most ${MAX_COPIES}).` };
  return { data: d };
}

// ---------------------------------------------------------------- for other tools

/**
 * A B-spline from the export ({ degree, knots, points, weights?, periodic? }) at u, 0 to 1 (knots[degree] to
 * knots[knots.length - 1 - degree]): { x, y }.
 */
export function splineAt(spline, u) {
  if (!splineOk(spline)) throw new Error("Not a B-spline of the export");
  const curve = makeSpline(spline);
  const t = curve.a + (curve.b - curve.a) * Math.max(0, Math.min(1, u));
  const span = curve.spans.find((s) => t <= s.u1) || curve.spans[curve.spans.length - 1];
  return curve.point(t, span.k);
}

/**
 * One loop of the export (flat x, y, edge triples) as a polygon of {x, y, b} points that holds the part: `hole` says
 * whether the loop is a hole. tol: mm, how far the polygon may lie outside the part. keepArcs: arcs stay arcs (b is
 * their bulge), else every b is 0. The result runs counterclockwise for an outline and clockwise for a hole, whichever
 * way the loop ran. Throws an Error saying what is wrong with the loop.
 */
export function loopPolygon(list, { tol = DENSE, keepArcs = false, hole = false } = {}) {
  const entries = readEntries(list);
  if (typeof entries === "string") throw new Error(entries);
  let pieces;
  try {
    pieces = piecesOf(entries);
    if ((trueArea(pieces) > 0) === hole) pieces = piecesOf(reverseEntries(entries));
  } catch (message) {
    throw typeof message === "string" ? new Error(message) : message;
  }
  return flattenPieces(pieces, tol, keepArcs);
}
