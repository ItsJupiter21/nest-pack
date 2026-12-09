// The packer, run here without workers for a bounded number of tries: every layout it gives passes the check.
import test from "node:test";
import assert from "node:assert/strict";
import { pack } from "../src/packer.js";
import { checkLayout } from "../src/check.js";
import { cornerPart, exportOf, fixture, fromV2, lPart, pacPart, parsed, rationalDisc, wavePart } from "./helpers.js";

async function run(data, maxTries = 40) {
  const bests = [];
  const result = await pack(data, { maxTries, onBest: (b) => bests.push(b) });
  assert.ok(result.best, "a layout");
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  const layout = result.best.layout;
  assert.deepEqual(layout.settings, data.settings, "settings echoed");
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  for (const p of layout.placements) assert.equal(p.check, byId.get(p.id).check, "check echoed");
  return layout;
}

test("v2 sample: every part placed, none turned over", async () => {
  const data = parsed(fromV2(fixture("sample-export.json")));
  const layout = await run(data);
  assert.deepEqual(checkLayout(data, layout).missing, []);
  assert.ok(layout.placements.every((p) => p.flip === undefined));
});

test("splines, arcs past a half circle and parts that may turn over", async () => {
  const data = parsed(exportOf([wavePart(), rationalDisc(), cornerPart(), pacPart(), lPart({ copies: 6 })]));
  const layout = await run(data, 60);
  assert.deepEqual(checkLayout(data, layout).missing, []);
  for (const p of layout.placements) if (p.flip) assert.ok(["Wave", "Disc", "L"].includes(p.id), `${p.id} turned over`);
});

test("grain: only the listed angles", async () => {
  const data = parsed(exportOf([lPart({ angles: [90, 270], up: "fixed" }), cornerPart({ angles: [0, 180] })]));
  const layout = await run(data, 30);
  for (const p of layout.placements) assert.ok((p.id === "L" ? [90, 270] : [0, 180]).includes(p.angle), `${p.id} at ${p.angle}`);
  assert.ok(layout.placements.every((p) => p.flip === undefined));
});

test("a part bigger than the sheet is reported, not placed", async () => {
  const data = parsed(exportOf([lPart(), cornerPart({ outline: [0, 0, 0, 2000, 0, 0, 2000, 80, 0, 0, 80, 0], w: 2000, h: 80 })]));
  const result = await pack(data, { maxTries: 5 });
  assert.deepEqual(result.tooBig, ["Humps"]);
});

test("coarse search, finer placing: layouts come from the finer levels too, and all pass the check", async () => {
  const data = parsed(fromV2(fixture("sample-export.json")));
  const bests = [];
  const result = await pack(data, { maxTries: 20, levels: [2, 0.5, 0.1], onBest: (b) => bests.push(b) });
  assert.ok(result.best);
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  assert.ok(bests.some((b) => b.tolerance === 2), "a coarse layout");
  assert.ok(bests.some((b) => b.tolerance < 2), "a finer one");
  assert.deepEqual(checkLayout(data, result.best.layout).missing, []);
});

test("finer placing waits for the search to settle, and is done before stopping", async () => {
  const data = parsed(fromV2(fixture("sample-export.json")));
  const seen = [];
  let tries = 0;
  await pack(data, {
    maxTries: 20, settleMs: 1e9, levels: [2, 0.5],
    onProgress: (p) => { tries = p.tries; },
    onBest: (b) => seen.push({ tolerance: b.tolerance, tries }),
  });
  assert.ok(seen.every((b) => b.tolerance === 2 || b.tries >= 20), "nothing finer before the search stopped");
  assert.ok(seen.some((b) => b.tolerance === 0.5), "the best order placed finer at the end");
});

test("one level: tolerance alone", async () => {
  const data = parsed(exportOf([lPart({ copies: 3 })]));
  const bests = [];
  await pack(data, { maxTries: 5, tolerance: 0.5, onBest: (b) => bests.push(b) });
  assert.ok(bests.length && bests.every((b) => b.tolerance === 0.5));
});
