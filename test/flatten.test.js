// The v3 reader: exact curves, orientation, and polygons that hold the whole part and stay within their tolerance.
import test from "node:test";
import assert from "node:assert/strict";
import { COARSE, DENSE, parseExport, partLoops, sampleLoops } from "../src/format.js";
import { area } from "../src/check.js";
import { cornerPart, distToRing, exportOf, fixture, fromV2, inRing, lPart, pacPart, parsed, rationalDisc, ringArea, ringOf, wavePart } from "./helpers.js";

// Every point of the true part lies inside (or on) the polygons, and no polygon point is more than tol from the part.
function enclosure(part) {
  const truth = sampleLoops(part, 400);
  const trueRings = [truth.outline, ...truth.holes];
  for (const [kind, tol] of [["coarse", COARSE], ["dense", DENSE]]) {
    const loops = partLoops(part, kind);
    const outer = ringOf(loops.outline), holes = loops.holes.map((h) => ringOf(h));
    assert.ok(ringArea(outer) > 0, `${part.id} ${kind}: outline counterclockwise`);
    for (const h of holes) assert.ok(ringArea(h) < 0, `${part.id} ${kind}: hole clockwise`);
    let worstOut = 0;
    for (const pt of truth.outline.concat(...truth.holes)) {
      if (!inRing(pt, outer)) worstOut = Math.max(worstOut, distToRing(pt, outer));
      for (const h of holes) if (inRing(pt, h)) worstOut = Math.max(worstOut, distToRing(pt, h));
    }
    // Dense arcs are drawn here as rings of chords, a few um inside the true arc.
    assert.ok(worstOut < (kind === "dense" ? 1e-5 : 1e-9), `${part.id} ${kind}: the part pokes out by ${worstOut}`);
    let worstFar = 0;
    for (const loop of [loops.outline, ...loops.holes]) {
      for (let i = 0; i < loop.length; i++) {
        const p = loop[i], q = loop[(i + 1) % loop.length];
        for (const pt of [p, { x: (p.x + q.x) / 2, y: (p.y + q.y) / 2 }]) {
          if (p.b) continue;
          worstFar = Math.max(worstFar, Math.min(...trueRings.map((r) => distToRing(pt, r))));
        }
      }
    }
    assert.ok(worstFar <= tol * 1.05 + 1e-5, `${part.id} ${kind}: a polygon point is ${worstFar} mm from the part (tol ${tol})`);
  }
}

test("v2 fixtures read as v3, and their polygons hold the parts", () => {
  for (const file of ["sample-export.json", "sample-sean-export.json"]) for (const part of parsed(fromV2(fixture(file))).parts) enclosure(part);
});

test("a spline outline with a periodic hole given the wrong way round", () => {
  const data = parsed(exportOf([wavePart()]));
  enclosure(data.parts[0]);
  // The coarse polygon has few points; the dense one has more.
  const coarse = partLoops(data.parts[0], "coarse"), dense = partLoops(data.parts[0], "dense");
  assert.ok(coarse.outline.length < dense.outline.length);
});

test("rational splines: a circle from four quarters", () => {
  const part = parsed(exportOf([rationalDisc()])).parts[0];
  for (const p of sampleLoops(part, 200).outline) assert.ok(Math.abs(Math.hypot(p.x - 20, p.y - 20) - 20) < 1e-9);
  enclosure(part);
  const a = area(partLoops(part, "dense").outline);
  assert.ok(a >= Math.PI * 400 && a < Math.PI * 400 + 0.2, `area ${a}`);
});

test("a spline with a corner at a double knot", () => {
  const part = parsed(exportOf([cornerPart()])).parts[0];
  enclosure(part);
  assert.ok(partLoops(part, "coarse").outline.some((p) => Math.abs(p.x - 100) < 1e-9 && Math.abs(p.y) < 1e-9), "the corner is a point");
});

test("an arc past a half circle", () => {
  const part = parsed(exportOf([pacPart()])).parts[0];
  enclosure(part);
  assert.ok(Math.abs(area(partLoops(part, "dense").outline) - 0.75 * Math.PI * 400) < 1e-9);
});

test("an outline given clockwise is turned round", () => {
  const l = lPart();
  const flat = [];
  for (let i = l.outline.length - 3; i >= 0; i -= 3) flat.push(l.outline[i], l.outline[i + 1], 0);
  const part = parsed(exportOf([{ ...l, outline: flat }])).parts[0];
  assert.ok(ringArea(ringOf(partLoops(part, "dense").outline)) > 0);
});

test("bad exports say what is wrong", () => {
  const bad = (part, re) => {
    const { error } = parseExport(JSON.stringify(exportOf([part])));
    assert.match(error || "", re);
  };
  const w = wavePart();
  bad({ ...w, outline: [5, 5, w.outline[2], 120, 40, 0, 0, 90, 0] }, /spline does not run/);
  bad({ ...w, holes: [[10, 10, 0.5]] }, /one piece has to be a spline/);
  bad({ ...w, up: "maybe" }, /"up"/);
  bad({ ...w, check: undefined }, /no check/);
  bad({ ...w, outline: [0, 0, { degree: 3, knots: [0, 1], points: [0, 0, 1, 1] }, 120, 40, 0, 0, 90, 0] }, /neither a number nor a B-spline/);
  assert.match(parseExport('{"format":"nest-layout 1"}').error, /nest-layout 3/);
  assert.match(parseExport('{"format":"nest-layout 2"}').error, /export again/);
  assert.ok(parseExport("hello").error);
});

test("the API for other tools: splineAt and loopPolygon", async () => {
  const { splineAt, loopPolygon } = await import("../src/index.js");
  const quarter = { degree: 2, knots: [0, 0, 0, 1, 1, 1], points: [10, 0, 10, 10, 0, 10], weights: [1, Math.SQRT1_2, 1] };
  for (const u of [0, 0.3, 0.5, 1]) {
    const p = splineAt(quarter, u);
    assert.ok(Math.abs(Math.hypot(p.x, p.y) - 10) < 1e-12);
  }
  assert.deepEqual(splineAt(quarter, 1), { x: 0, y: 10 });
  const hole = wavePart().holes[0];
  const asHole = loopPolygon(hole, { tol: 0.05, hole: true });
  assert.ok(ringArea(asHole) < 0 && asHole.every((p) => p.b === 0));
  assert.ok(ringArea(loopPolygon(hole, { tol: 0.05 })) > 0);
  assert.equal(loopPolygon(pacPart().outline, { keepArcs: true }).length, 3);
  assert.throws(() => loopPolygon([1, 2, 0.5]), /one piece/);
});
