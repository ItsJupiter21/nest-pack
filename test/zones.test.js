// No-go zones and the limit on the sheets (nest-layout 4): reading them, the checker against them, and the engine packing
// round them. Made-up shapes only.
import test from "node:test";
import assert from "node:assert/strict";
import * as sparrow from "../src/sparrow.js";
import { parseExport, checkLayout, lastSheetUse, svg, FORMAT, FORMAT_ZONES } from "../src/index.js";
import { engineZones, zoneArea } from "../src/zones.js";
import { lPart, pacPart, rationalDisc, wavePart } from "./helpers.js";

const rect = (x0, y0, x1, y1) => [x0, y0, 0, x1, y0, 0, x1, y1, 0, x0, y1, 0];
const sheet = { width: 400, height: 300, margin: 10 };
const job = (parts, settings) => ({ format: FORMAT_ZONES, units: "mm", settings: { sheet, distance: 5, grain: "width", ...settings }, parts });
const read = (d) => { const { data, error } = parseExport(JSON.stringify(d)); assert.equal(error, undefined); return data; };
const errorOf = (d) => parseExport(JSON.stringify(d)).error;
const box = (w, h, extra = {}) => ({ id: "Box", copies: 1, w, h, up: "fixed", check: "1,2,3", outline: rect(0, 0, w, h), ...extra });
const at = (x, y, extra = {}) => ({ id: "Box", copy: 0, sheet: 0, x, y, angle: 0, check: "1,2,3", ...extra });

test("reading: nest-layout 3 as before, 4 with or without zones, zones in a 3 refused", () => {
  const parts = [box(50, 50)];
  assert.equal(errorOf({ ...job(parts), format: FORMAT }), undefined);
  assert.equal(errorOf(job(parts)), undefined);
  assert.equal(errorOf(job(parts, { keepOut: [], maxSheets: 2 })), undefined);
  assert.match(errorOf({ ...job(parts, { keepOut: [{ outline: rect(0, 0, 9, 9) }] }), format: FORMAT }), /need "nest-layout 4"/);
  assert.match(errorOf({ ...job(parts), format: "nest-layout 5" }), /reads "nest-layout 3" and "nest-layout 4"/);
});

test("reading: broken zones and limits are named", () => {
  const parts = [box(50, 50)];
  assert.match(errorOf(job(parts, { keepOut: {} })), /not a list/);
  assert.match(errorOf(job(parts, { keepOut: [{ outline: rect(0, 0, 9, 9) }, { outline: [0, 0] }] })), /No-go zone 2/);
  assert.match(errorOf(job(parts, { keepOut: [{ sheet: -1, outline: rect(0, 0, 9, 9) }] })), /zone 1: the sheet/);
  assert.match(errorOf(job(parts, { keepOut: [null] })), /zone 1/);
  for (const maxSheets of [0, 1.5, "2"]) assert.match(errorOf(job(parts, { maxSheets })), /number of sheets/);
});

test("the checker: on a zone, too close, at the distance, in its hole, on another sheet", () => {
  const data = read(job([box(50, 50, { copies: 2 })], { keepOut: [
    { sheet: 0, outline: rect(0, 0, 200, 300), holes: [rect(50, 50, 150, 150)] },
  ] }));
  const problems = (p) => checkLayout(data, [p]).problems;
  assert.match(problems(at(180, 200))[0], /overlaps no-go zone 1/);
  assert.match(problems(at(20, 200))[0], /overlaps no-go zone 1/, "wholly inside it");
  assert.match(problems(at(203, 200))[0], /is 3\.000 mm from no-go zone 1, closer than 5 mm/);
  assert.deepEqual(problems(at(205, 200)), []);
  assert.deepEqual(problems(at(75, 75)), [], "in the zone's hole");
  assert.match(problems(at(52, 75))[0], /2\.000 mm/);
  assert.deepEqual(problems(at(20, 200, { sheet: 1 })), [], "the zone is on sheet 0 only");
  const round = read(job([box(50, 50)], { keepOut: [{ outline: [100, 150, 1, 200, 150, 1] }] }));
  assert.match(checkLayout(round, [at(203, 125)]).problems[0], /3\.000 mm/, "an arc's zone");
});

test("the checker: more sheets than there are", () => {
  const data = read(job([box(50, 50)], { maxSheets: 1 }));
  assert.match(checkLayout(data, [at(10, 10, { sheet: 1 })]).problems[0], /more than 1 sheet\./);
});

test("areas: overlapping zones count once, inside the margins only; the sheet's use leaves them out", () => {
  const data = read(job([box(50, 50)], { keepOut: [{ outline: rect(-50, -50, 110, 400) }, { sheet: 0, outline: rect(60, 10, 160, 110) }] }));
  assert.ok(Math.abs(zoneArea(data, 0) - (100 * 280 + 50 * 100)) < 0.01);
  assert.ok(Math.abs(zoneArea(data, 3) - 100 * 280) < 0.01);
  assert.ok(Math.abs(zoneArea(data, 0, 60) - 50 * 280) < 0.01);
  const { placed } = checkLayout(data, [at(165, 10)]);
  assert.ok(Math.abs(lastSheetUse(data, placed).covered - 2500 / (380 * 280 - 33000)) < 1e-6);
});

test("the engine's zones: simple pieces that don't overlap, whatever the holes", () => {
  const data = read(job([box(20, 20)], { keepOut: [
    { outline: rect(-10, -10, 410, 310), holes: [rect(40, 40, 120, 200), rect(150, 60, 380, 120), rect(200, 180, 260, 260)] },
  ] }));
  for (const tile of [1e4, 60]) {
    const [{ sheet: s, pieces, area }] = engineZones(data, 0, 2.5, tile);
    assert.equal(s, null);
    const free = 80 * 160 + 230 * 60 + 60 * 80;
    const sum = pieces.reduce((a, q) => a + Math.abs(q.reduce((t, p, i) => { const n = q[(i + 1) % q.length]; return t + p[0] * n[1] - n[0] * p[1]; }, 0)) / 2, 0);
    assert.ok(Math.abs(sum - (385 * 285 - free)) < 60, `${sum}`);
    assert.ok(Math.abs(area - (380 * 280 - free)) < 1, `${area}`);
  }
});

async function pack(data, maxTries = 4, seed = 1) {
  const bests = [];
  const result = await sparrow.pack(data, { maxTries, seed, onBest: (b) => bests.push(b) });
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  return { ...result, bests, check: result.best && checkLayout(data, result.best.layout) };
}

test("packing round zones: curved parts, a zone on every sheet and one on the first; none lost", async () => {
  const data = read(job([wavePart({ copies: 3 }), rationalDisc({ copies: 8 }), pacPart({ copies: 6 }), lPart({ copies: 10 })], { keepOut: [
    { outline: [200, 150, 1, 280, 150, 1] }, { sheet: 0, outline: rect(0, 0, 120, 120) },
  ] }));
  const { check, best, bests } = await pack(data, 6);
  assert.deepEqual(check.missing, []);
  assert.equal(best.layout.settings.keepOut, undefined, "the layout goes back without the zones");
  assert.ok(bests.length > 0);
});

test("pushing works with zones: more copies than clear spots alone take", async () => {
  // a ring-shaped sheet, tightly filled
  const data = read(job([lPart({ copies: 40 })], { maxSheets: 1, keepOut: [{ outline: rect(-5, -5, 405, 305), holes: [[60, 20, 0, 390, 20, 0, 390, 280, 0, 20, 280, 0, 20, 120, 0]] }, { outline: rect(170, 110, 240, 180) }] }));
  const only = sparrow.solve({ ...sparrow.request(data, { seed: 1 }), effort: 0, compress: 0 });
  const pushed = sparrow.solve({ ...sparrow.request(data, { seed: 1 }), effort: 4, iters: 50, compress: 0 });
  for (const a of [only, pushed]) assert.deepEqual(checkLayout(data, sparrow.toLayout(data, a)).problems, []);
  assert.ok(pushed.placements.length > only.placements.length, `${pushed.placements.length} > ${only.placements.length}`);
});

test("a sheet with no room is passed over; a later one is used", async () => {
  const data = read(job([box(200, 200, { copies: 2 })], { keepOut: [{ sheet: 0, outline: rect(0, 0, 300, 300) }] }));
  const { best, check, none } = await pack(data);
  assert.equal(none, false);
  assert.deepEqual(check.missing, []);
  assert.deepEqual(best.layout.placements.map((p) => p.sheet).sort(), [1, 2]);
});

test("no room on any sheet: says so, and ends", async () => {
  const data = read(job([box(200, 200)], { keepOut: [{ outline: rect(0, 0, 300, 300) }] }));
  const { best, none } = await pack(data, 8);
  assert.equal(best, null);
  assert.equal(none, true);
});

test("a zone on a list of sheets", async () => {
  const data = read(job([box(150, 250, { copies: 5 })], { keepOut: [{ sheet: [0, 2], outline: rect(0, 0, 200, 300) }] }));
  assert.deepEqual([0, 1, 2, 3].map((s) => zoneArea(data, s) > 0), [true, false, true, false]);
  assert.match(checkLayout(data, [at(20, 20, { sheet: 2 })]).problems[0], /overlaps no-go zone 1/);
  assert.deepEqual(checkLayout(data, [at(20, 20, { sheet: 1 })]).problems, []);
  const { best, check } = await pack(data);
  assert.deepEqual(check.missing, []);
  const on = [0, 0, 0, 0]; for (const p of best.layout.placements) on[p.sheet]++;
  assert.deepEqual(on, [1, 2, 1, 1]);
  for (const sheet of [[], [0, -1], ["1"], [[1]]]) assert.match(errorOf(job([box(50, 50)], { keepOut: [{ sheet, outline: rect(0, 0, 9, 9) }] })), /zone 1: the sheet/);
});

test("a limit on the sheets: as many as go in, the rest left out, not called too big", async () => {
  const data = read(job([box(100, 100, { copies: 30 })], { maxSheets: 2 }));
  const { best, check, tooBig } = await pack(data);
  assert.equal(best.sheets, 2);
  assert.deepEqual(check.missing, [{ id: "Box", count: 18 }]);
  assert.deepEqual(tooBig, []);
});

test("the last sheet is still pressed left, its zones staying put", async () => {
  const data = read(job([lPart({ copies: 8 })], { keepOut: [{ outline: rect(100, 100, 150, 200) }, { outline: rect(330, 0, 400, 300) }] }));
  const loose = sparrow.solve({ ...sparrow.request(data, { seed: 3 }), effort: 0, compress: 0 });
  const pressed = sparrow.solve({ ...sparrow.request(data, { seed: 3 }), effort: 0, compress: 8 });
  const right = (a) => { const c = checkLayout(data, sparrow.toLayout(data, a)); assert.deepEqual(c.problems, []); assert.deepEqual(c.missing, []); return lastSheetUse(data, c.placed).used; };
  assert.ok(right(pressed) < right(loose), `${right(pressed)} < ${right(loose)}`);
});

test("drawing: the zones of the sheet drawn", () => {
  const data = read(job([box(50, 50)], { keepOut: [{ sheet: 1, outline: rect(-20, 0, 50, 50) }] }));
  assert.doesNotMatch(svg(data, [], 1), /class="zone"/);
  assert.match(svg(data, [], 1, 1), /class="zone"[^>]*d="M/);
  assert.equal(svg(data, [], 2).match(/class="zone"/g).length, 1);
});
