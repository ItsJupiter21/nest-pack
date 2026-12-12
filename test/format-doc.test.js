// FORMAT.md is meant to be enough to write a layout tool or a feature: its code, its tables and its example are run here
// against nest-pack's own.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { parseExport, checkLayout, place, splineAt, sampleLoops } from "../src/index.js";
import { exportOf, parsed, pacPart, rationalDisc, wavePart } from "./helpers.js";

const doc = readFileSync(new URL("../FORMAT.md", import.meta.url), "utf8");
const blocks = (kind) => [...doc.matchAll(new RegExp("```" + kind + "\\n([\\s\\S]*?)```", "g"))].map((m) => m[1]);
const { arcPoint, splinePoint, placePoint } = new Function(`${blocks("js").join("\n")}; return { arcPoint, splinePoint, placePoint };`)();
const near = (a, b, tol = 1e-6) => assert.ok(Math.hypot(a.x - b.x, a.y - b.y) < tol, `${JSON.stringify(a)} ${JSON.stringify(b)}`);

test("FORMAT.md: the example is read, and its layout passes; broken, it doesn't", () => {
  const [exported, layout] = blocks("json").map((t) => JSON.parse(t));
  const { data, error } = parseExport(JSON.stringify(exported));
  assert.equal(error, undefined);
  const ok = checkLayout(data, layout);
  assert.deepEqual([ok.problems, ok.missing, ok.placed.length], [[], [], 3]);
  const broken = (i, change) => checkLayout(data, { ...layout, placements: layout.placements.map((p, k) => (k === i ? { ...p, ...change } : p)) }).problems.length;
  for (const [i, change] of [[0, { x: 64 }], [0, { y: 9 }], [1, { x: 269 }], [2, { y: 214 }], [0, { angle: 90 }], [0, { check: "" }], [0, { copy: 3 }], [0, { copy: 1 }]]) {
    assert.ok(broken(i, change) > 0, JSON.stringify(change));
  }
});

test("FORMAT.md: the table of placed points, by its code and by nest-pack's", () => {
  const rows = [...doc.matchAll(/^\| \((\d+), (\d+)\) \| x (\d+), y (\d+)(?:, angle (\d+))?(, flip)? \| \((\d+), (\d+)\) \|$/gm)];
  assert.equal(rows.length, 5);
  for (const [, px, py, x, y, angle = 0, flip, ex, ey] of rows) {
    const p = { x: +px, y: +py }, at = { x: +x, y: +y, angle: +angle, flip: !!flip };
    near(placePoint(p, 200, at), { x: +ex, y: +ey });
    near(place([{ ...p, b: 0 }, { x: 1, y: 1, b: 0 }, { x: 2, y: 5, b: 0 }], at.angle, at.x, at.y, at.flip, 200)[0], { x: +ex, y: +ey });
  }
});

test("FORMAT.md: the points of arcs and splines", () => {
  const data = parsed(exportOf([pacPart(), wavePart(), rationalDisc()]));
  const [pac, wave, disc] = data.parts;
  const p = { x: pac.outline[3], y: pac.outline[4] }, q = { x: pac.outline[6], y: pac.outline[7] }, b = pac.outline[5];
  near(arcPoint(p, q, b, 0), p); near(arcPoint(p, q, b, 1), q, 1e-5);
  for (let i = 0; i <= 20; i++) assert.ok(Math.abs(Math.hypot(arcPoint(p, q, b, i / 20).x - 20, arcPoint(p, q, b, i / 20).y - 20) - 20) < 1e-5);
  const radius = (Math.hypot(q.x - p.x, q.y - p.y) * (1 + b * b)) / (4 * Math.abs(b));
  assert.ok(Math.abs(radius - 20) < 1e-5);
  for (const s of [wave.outline[2], wave.holes[0][2], disc.outline[2]]) {
    // (the made-up periodic one's knots don't run from 0 to 1 as an export's do: by its own knots here)
    const a = s.knots[s.degree], z = s.knots[s.points.length / 2];
    for (let i = 0; i <= 50; i++) near(splinePoint(s, a + ((z - a) * i) / 50), splineAt(s, i / 50), 1e-9);
  }
  assert.ok(sampleLoops(wave).outline.length > 10);
});
