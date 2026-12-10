// The checker: it passes Nest's own layout, catches broken ones, and reads v3's flip, check and settings.
import test from "node:test";
import assert from "node:assert/strict";
import { checkLayout, lastSheetUse, place, area, MAX_LAYOUT_TEXT } from "../src/check.js";
import { partLoops } from "../src/format.js";
import { exportOf, fixture, fromV2, lPart, parsed } from "./helpers.js";

const exported = parsed(fromV2(fixture("sample-export.json")));
// Nest's sample layout was made from an older export (arcs as chords) and rounds to 0.001 mm: on the true arcs a side
// plate reaches 0.7 um past the margin. So it is checked against a margin 0.001 mm smaller.
const data = { ...exported, settings: { ...exported.settings, sheet: { ...exported.settings.sheet, margin: exported.settings.sheet.margin - 0.001 } } };
const byId = new Map(data.parts.map((p) => [p.id, p]));
const layout = JSON.parse(fixture("sample-layout.json")).placements.map((p) => ({ ...p, check: byId.get(p.id).check }));

test("Nest's own layout passes, and broken ones are caught", () => {
  // Nest keeps the feature's 10 mm between parts (to its 0.001 mm rounding); the export's 10.02 adds 0.02 for rounding.
  assert.ok(checkLayout(data, layout).problems.length > 0, "at 10.02 mm it is too close");
  const good = checkLayout(data, layout, 9.995);
  assert.deepEqual(good.problems, []);
  assert.deepEqual(good.missing, []);
  const moved = (i, dx, dy, extra) => layout.map((p, j) => (j === i ? { ...p, x: p.x + dx, y: p.y + dy, ...extra } : p));
  const problems = (l) => checkLayout(data, l, 9.995).problems;
  assert.ok(problems(moved(1, 0, -1)).some((t) => /closer than 9.995 mm/.test(t)), "side plate 1 mm closer");
  assert.ok(problems(moved(0, -1, 0)).some((t) => /sheet edge/.test(t)), "past the margin");
  assert.ok(problems(moved(4, 100, 0)).some((t) => /overlaps|closer/.test(t)), "disc on a plate");
  assert.ok(problems(moved(0, 0, 0, { copy: 5 })).some((t) => /no copy 5/.test(t)), "bad copy");
  assert.ok(problems(moved(0, 0, 0, { id: "Nope" })).some((t) => /no part/.test(t)), "unknown id");
  assert.equal(checkLayout(data, layout.slice(1), 9.995).missing.length, 1, "left-out part counted as missing");
  const grain = JSON.parse(JSON.stringify(data));
  grain.parts[0].angles = [0];
  assert.ok(checkLayout(grain, layout, 9.995).problems.some((t) => /grain/.test(t)), "wrong grain angle");
});

test("check echo, settings, flip on a fixed part, and the text's length", () => {
  const problems = (l) => checkLayout(data, l, 9.995).problems;
  assert.ok(problems(layout.map((p, i) => (i ? p : { ...p, check: "1,2,3" }))).some((t) => /check/.test(t)), "wrong check");
  assert.ok(problems(layout.map((p, i) => (i ? p : { ...p, check: undefined }))).some((t) => /check/.test(t)), "no check");
  assert.ok(problems(layout.map((p, i) => (i ? p : { ...p, flip: true }))).some((t) => /turned over/.test(t)), "flip, fixed");
  assert.ok(problems(layout.map((p, i) => (i ? p : { ...p, flip: "yes" }))).some((t) => /flip/.test(t)), "flip not boolean");
  const other = { ...data.settings, distance: 3 };
  assert.ok(problems({ settings: other, placements: layout }).some((t) => /another sheet or distance/.test(t)), "other settings");
  assert.deepEqual(problems({ settings: data.settings, placements: layout }), []);
  const long = { settings: data.settings, placements: layout, padding: "x".repeat(MAX_LAYOUT_TEXT) };
  assert.ok(problems(long).some((t) => /longer/.test(t)), "too long");
});

test("a part turned over: mirrored about x = w / 2, then turned, then moved", () => {
  const d = parsed(exportOf([lPart()]));
  const part = d.parts[0];
  const placedLoop = place(partLoops(part).outline, 90, 200, 50, true, part.w);
  const expected = [];
  for (let i = 0; i < part.outline.length; i += 3) {
    const x = part.w - part.outline[i], y = part.outline[i + 1];
    expected.push(`${(-y + 200).toFixed(6)},${(x + 50).toFixed(6)}`);
  }
  assert.deepEqual(placedLoop.map((p) => `${p.x.toFixed(6)},${p.y.toFixed(6)}`).sort(), expected.sort());
  assert.ok(area(placedLoop) > 0, "still counterclockwise");
  const result = checkLayout(d, { settings: d.settings, placements: [{ id: "L", copy: 0, x: 200, y: 50, angle: 90, flip: true, check: part.check }] });
  assert.deepEqual(result.problems, []);
  assert.equal(result.missing[0].count, 3);
});

test("Sheet layout's teardrop sample: a hole with an arc past a half circle, one copy turned over", () => {
  const d = parsed(JSON.parse(fixture("external-sample-teardrop-export.json")));
  const l = JSON.parse(fixture("external-sample-teardrop-layout.json"));
  const result = checkLayout(d, l);
  assert.deepEqual(result.problems, []);
  assert.deepEqual(result.missing, []);
  assert.ok(area(result.placed[1].holes[0]) < 0, "the turned-over hole still runs clockwise");
});

test("last sheet use: the width the parts take on the last sheet, and the mm left at its right", () => {
  const d = parsed(exportOf([lPart({ copies: 3 })]));        // 1000 x 600 sheet, 10 mm margin; L is 100 wide
  const at = (sheet, x) => ({ id: "L", sheet, x, y: 10, check: "13,14,15" });
  const { placed, problems } = checkLayout(d, [at(0, 10), at(1, 10), at(1, 400)]);
  assert.deepEqual(problems, []);
  const use = lastSheetUse(d, placed);
  assert.equal(use.sheet, 1);
  assert.ok(Math.abs(use.used - 490 / 980) < 1e-9, `${use.used}`);
  assert.ok(Math.abs(use.free - 490) < 1e-9, `${use.free}`);
  assert.ok(Math.abs(use.covered - 2 * 2800 / (980 * 580)) < 1e-9, `${use.covered}`);   // L: 100x20 + 20x40
  // the whole layout: three L outlines over sheet 0 inside its margins plus sheet 1 up to its rightmost part (x 500)
  assert.ok(Math.abs(use.efficiency - 3 * 2800 / (980 * 580 + 490 * 580)) < 1e-9, `${use.efficiency}`);
  assert.equal(lastSheetUse(d, []), null);
});
