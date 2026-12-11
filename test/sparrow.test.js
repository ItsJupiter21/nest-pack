// The sparrow engine (WebAssembly, run here without workers): every layout passes the check, flips and turns come back
// right, grain and "up" are kept, a part too big for the sheet is reported, and a seed repeats its layouts.
import test from "node:test";
import assert from "node:assert/strict";
import * as sparrow from "../src/sparrow.js";
import { checkLayout } from "../src/check.js";
import { cornerPart, exportOf, fixture, fromV2, lPart, pacPart, parsed, rationalDisc, wavePart } from "./helpers.js";

async function run(data, maxTries = 2, seed = 1) {
  const bests = [];
  const result = await sparrow.pack(data, { maxTries, seed, onBest: (b) => bests.push(b) });
  assert.ok(result.best, "a layout");
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  const layout = result.best.layout;
  assert.deepEqual(layout.settings, data.settings, "settings echoed");
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  for (const p of layout.placements) assert.equal(p.check, byId.get(p.id).check, "check echoed");
  return { layout, result, bests };
}

test("the engine loads here", () => assert.equal(sparrow.ready(), true));

test("sparrow: v2 sample, every part placed, none turned over", async () => {
  const data = parsed(fromV2(fixture("sample-export.json")));
  const { layout } = await run(data);
  assert.deepEqual(checkLayout(data, layout).missing, []);
  assert.ok(layout.placements.every((p) => p.flip === undefined));
});

test("sparrow: splines, arcs, holes and parts turned over pass the check", async () => {
  const data = parsed(exportOf([wavePart(), rationalDisc(), cornerPart(), pacPart(), lPart({ copies: 12 })]));
  const { layout } = await run(data, 3);
  assert.deepEqual(checkLayout(data, layout).missing, []);
  for (const p of layout.placements) if (p.flip) assert.ok(["Wave", "Disc", "L"].includes(p.id), `${p.id} turned over`);
});

test("sparrow: every turn and flip of an uneven part maps back exactly", async () => {
  // one part, many copies on a tight sheet, so it is placed at every angle and both sides up
  const data = parsed(exportOf([lPart({ copies: 30 })], { sheet: { width: 400, height: 300, margin: 5 }, distance: 3, grain: "width" }));
  const seen = new Set();
  for (const seed of [1, 2, 3]) {
    const { layout } = await run(data, 1, seed);
    for (const p of layout.placements) seen.add(`${p.angle}${p.flip ? "f" : ""}`);
  }
  assert.ok(seen.size >= 4, `poses seen: ${[...seen]}`);
});

test("sparrow: grain, only the listed angles", async () => {
  const data = parsed(exportOf([lPart({ angles: [90, 270], up: "fixed" }), cornerPart({ angles: [0, 180] })]));
  const { layout } = await run(data);
  for (const p of layout.placements) assert.ok((p.id === "L" ? [90, 270] : [0, 180]).includes(p.angle), `${p.id} at ${p.angle}`);
  assert.ok(layout.placements.every((p) => p.flip === undefined));
});

test("sparrow: a part bigger than the sheet is reported, not placed", async () => {
  const data = parsed(exportOf([lPart(), cornerPart({ outline: [0, 0, 0, 2000, 0, 0, 2000, 80, 0, 0, 80, 0], w: 2000, h: 80 })]));
  const { result } = await run(data, 1);
  assert.deepEqual(result.tooBig, ["Humps"]);
});

test("sparrow: the same seed gives the same layouts", async () => {
  const data = parsed(exportOf([wavePart(), pacPart(), lPart({ copies: 8 })]));
  const a = await run(data, 3, 7), b = await run(data, 3, 7);
  assert.deepEqual(a.bests.map((x) => [x.tries, x.layout]), b.bests.map((x) => [x.tries, x.layout]));
});

test("sparrow: a part too long for the sheet square on, or at 45°, is turned to the angle it fits at, from the first pass", async () => {
  // 1050 × 40 in 980 × 580: square on too long, at 45° too tall; at about 30° it fits
  const data = parsed(exportOf([cornerPart({ outline: [0, 0, 0, 1050, 0, 0, 1050, 40, 0, 0, 40, 0], w: 1050, h: 40, copies: 2 })]));
  const result = await sparrow.pack(data, { maxTries: 1 });
  assert.equal(result.best.layout.placements.length, 2);
  assert.deepEqual(result.tooBig, []);
  const check = checkLayout(data, result.best.layout);
  assert.deepEqual(check.problems, []);
  for (const pl of result.best.layout.placements) assert.ok(pl.angle % 90 !== 0, `turned on the slant (${pl.angle}°)`);
});

test("sparrow: when no part fits, it says so (none), as SVGnest's packer does", async () => {
  const data = parsed(exportOf([cornerPart({ outline: [0, 0, 0, 2000, 0, 0, 2000, 80, 0, 0, 80, 0], w: 2000, h: 80 })]));
  // (it says so once a pass has tried the 45° steps too: the third)
  const result = await sparrow.pack(data, { maxTries: 3 });
  assert.equal(result.none, true);
  assert.equal(result.best, null);
  assert.deepEqual(result.tooBig, ["Humps"]);
});

test("sparrow: watching it work sends frames and finds the same layouts", async () => {
  // a tight sheet, so copies are pushed in and some given up on
  const data = parsed(exportOf([lPart({ copies: 30 })], { sheet: { width: 400, height: 300, margin: 5 }, distance: 3, grain: "width" }));
  const frames = [];
  const watched = await sparrow.pack(data, { maxTries: 2, seed: 7, onFrame: (f) => frames.push(f) });
  const plain = await sparrow.pack(data, { maxTries: 2, seed: 7 });
  assert.deepEqual(watched.best.layout, plain.best.layout, "frames only look: the same layout");
  assert.ok(frames.length > 3, `frames (${frames.length})`);
  const stages = new Set(frames.map((f) => f.stage));
  for (const s of stages) assert.ok(["place", "push", "gave up", "press"].includes(s), s);
  assert.ok(stages.has("place") && stages.has("push"), [...stages].join(", "));
  for (const f of frames) {
    assert.ok(f.pass === 0 || f.pass === 1);
    assert.ok(f.layout.placements.every((p) => p.sheet <= f.sheet && p.id === "L"));
    if (f.stage === "push" || f.stage === "gave up") assert.equal(f.part, "L");
  }
});
