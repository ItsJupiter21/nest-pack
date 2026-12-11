// Parts in other parts' holes: the engine's fill puts small parts in a frame's hole, and the layout comes back right
// whichever way the frame is turned or turned over; packing with fillHoles or openHoles passes the check, every copy
// placed, some of them in the hole.
import test from "node:test";
import assert from "node:assert/strict";
import * as sparrow from "../src/sparrow.js";
import { applyFill } from "../src/holes.js";
import { checkLayout } from "../src/check.js";
import { exportOf, lPart, parsed, rationalDisc } from "./helpers.js";
import { allowedAngles } from "../src/format.js";
import { cases } from "./holes-cases.js";
import { tasks as engineTasks, watch as engineWatch } from "../src/engine.js";

/** A 300 mm square frame with a 200 mm square hole: room for a few small parts. */
const frame = (extra = {}) => ({
  id: "Frame", copies: 1, w: 300, h: 300, t: 6, up: "any", check: "21,22,23",
  outline: [0, 0, 0, 300, 0, 0, 300, 300, 0, 0, 300, 0],
  holes: [[50, 50, 0, 50, 250, 0, 250, 250, 0, 250, 50, 0]],
  ...extra,
});
const job = () => parsed(exportOf([frame(), lPart({ copies: 2 }), rationalDisc({ copies: 3 })]));
/** A 150 mm square ring with a 110 mm square hole: goes in the frame's hole, and a disc goes in its own. */
const ring = () => ({
  id: "Ring", copies: 1, w: 150, h: 150, t: 6, up: "any", check: "24,25,26",
  outline: [0, 0, 0, 150, 0, 0, 150, 150, 0, 0, 150, 0],
  holes: [[20, 20, 0, 20, 130, 0, 130, 130, 0, 130, 20, 0]],
});

/** How many placed parts lie in another's hole (a point of theirs inside one of its holes). */
function inHoles(data, layout) {
  const { placed } = checkLayout(data, layout);
  const inside = (pt, q) => {
    let w = false;
    for (let i = 0, j = q.length - 1; i < q.length; j = i++) {
      const a = q[i], c = q[j];
      if ((a.y > pt.y) !== (c.y > pt.y) && pt.x < ((c.x - a.x) * (pt.y - a.y)) / (c.y - a.y) + a.x) w = !w;
    }
    return w;
  };
  return placed.filter((p) => placed.some((o) => o !== p && o.sheet === p.sheet && o.holes.some((h) => inside(p.outline[0], h)))).length;
}

test("fill: small parts go in the frame's hole, and stay right however the frame lies", () => {
  const data = job();
  const plan = sparrow.holesPlan(data);
  assert.equal(plan.length, 1);
  assert.equal(plan[0].host, "Frame");
  assert.ok(plan[0].contents.length >= 2, `${plan[0].contents.length} parts in the hole`);
  const filled = applyFill(data, plan);
  const big = { ...data, settings: { ...data.settings, sheet: { width: 5000, height: 5000, margin: 0 } } };
  for (const angle of [0, 90, 180, 270]) {
    for (const flip of [false, true]) {
      const placements = filled.data.parts.flatMap((p, i) =>
        Array.from({ length: p.copies }, (_, c) => ({ id: p.id, copy: c, sheet: 0, x: 600 * i + 400 * c + 400, y: 2500, angle, check: p.check, ...(flip && p.up === "any" ? { flip: true } : {}) })));
      const layout = filled.expand({ settings: big.settings, placements });
      const check = checkLayout(big, layout);
      assert.deepEqual(check.problems, [], `frame at ${angle}°${flip ? ", turned over" : ""}`);
      assert.deepEqual(check.missing, []);
      assert.equal(inHoles(big, layout), plan[0].contents.length);
    }
  }
});

test("fill: a part in a part in a hole (the ring in the frame, a disc in the ring), right however the frame lies", () => {
  const data = parsed(exportOf([frame(), ring(), rationalDisc({ copies: 2 })]));
  const plan = sparrow.holesPlan(data);
  assert.equal(plan.length, 1);
  const inRing = plan[0].contents.find((c) => c.id === "Ring");
  assert.ok(inRing, "the ring is in the frame's hole");
  assert.ok(inRing.contents?.some((c) => c.id === "Disc"), "a disc is in the ring's hole");
  const filled = applyFill(data, plan);
  const big = { ...data, settings: { ...data.settings, sheet: { width: 5000, height: 5000, margin: 0 } } };
  for (const angle of [0, 90, 180, 270]) {
    for (const flip of [false, true]) {
      const placements = filled.data.parts.flatMap((p, i) =>
        Array.from({ length: p.copies }, (_, c) => ({ id: p.id, copy: c, sheet: 0, x: 600 * i + 400 * c + 400, y: 2500, angle, check: p.check, ...(flip && p.up === "any" ? { flip: true } : {}) })));
      const layout = filled.expand({ settings: big.settings, placements });
      const check = checkLayout(big, layout);
      assert.deepEqual(check.problems, [], `frame at ${angle}°${flip ? ", turned over" : ""}`);
      assert.deepEqual(check.missing, []);
      assert.equal(inHoles(big, layout), filled.moved);
    }
  }
});

// The synthetic jobs: smallest holes first gets what a good fill gets; either order's plan passes the check.
for (const c of cases()) {
  test(`fill on the "${c.name}" job: ${c.ideal.inHoles} parts in holes, ${c.ideal.depth} deep, right however the hosts lie`, () => {
    const data = parsed(c.data);
    for (const smallFirst of [true, false]) {
      const plan = sparrow.holesPlan(data, { smallFirst });
      const filled = applyFill(data, plan);
      let depth = 0;
      const walk = (cs, d) => { for (const x of cs) { depth = Math.max(depth, d); assert.ok(!c.ideal.never?.includes(x.id), `${x.id} in a hole`); walk(x.contents || [], d + 1); } };
      for (const f of plan) walk(f.contents, 1);
      if (smallFirst) {
        assert.equal(filled.moved, c.ideal.inHoles);
        assert.equal(depth, c.ideal.depth);
      }
      const big = { ...data, settings: { ...data.settings, sheet: { width: 20000, height: 20000, margin: 0 } } };
      for (const turn of [0, 1, 2, 3]) {
        for (const flip of [false, true]) {
          let n = 0;
          const placements = filled.data.parts.flatMap((p) => Array.from({ length: p.copies }, (_, k) => {
            const angles = allowedAngles(p);
            return { id: p.id, copy: k, sheet: 0, x: 2000 * (n % 9) + 1000, y: 2000 * Math.floor(n++ / 9) + 1000, angle: angles[turn % angles.length], check: p.check, ...(flip && p.up === "any" ? { flip: true } : {}) };
          }));
          const check = checkLayout(big, filled.expand({ settings: big.settings, placements }));
          assert.deepEqual(check.problems, [], `${smallFirst ? "small" : "big"} first, turn ${turn}${flip ? ", turned over" : ""}`);
          assert.deepEqual(check.missing, []);
        }
      }
    }
  });
}

test("fill: a filled part turns as freely as its host (a plate that only fits on the slant still goes on); a grain limits it", async () => {
  // a 700 mm diamond: 700 × 700 square on, too tall for the 580 mm inside the sheet; 495 × 495 at 45°. A disc in its hole.
  const diamond = { id: "Diamond", copies: 1, w: 700, h: 700, t: 6, up: "any", check: "1,2,3",
    outline: [350, 0, 0, 700, 350, 0, 350, 700, 0, 0, 350, 0], holes: [[470, 350, 1, 230, 350, 1]] };
  const disc = { id: "Disc", copies: 1, w: 80, h: 80, t: 6, up: "any", check: "4,5,6", outline: [80, 40, 1, 0, 40, 1] };
  const data = parsed(exportOf([diamond, disc]));
  const plan = sparrow.holesPlan(data);
  assert.equal(plan.length, 1, "the disc goes in the diamond's hole");
  const filled = applyFill(data, plan);
  assert.equal(filled.data.parts.find((p) => p.id.startsWith("Diamond#")).angles, undefined, "no angles of its own: the 45° passes turn it too");
  const result = await sparrow.pack(data, { maxTries: 8, seed: 1, fillHoles: true });
  assert.deepEqual(result.tooBig, []);
  assert.equal(result.best.layout.placements.length, 2);
  assert.deepEqual(checkLayout(data, result.best.layout).problems, []);
  // with a grain along the width, the filled part keeps the angles that keep both on it
  const grained = parsed(exportOf([{ ...diamond, angles: [0, 180] }, { ...disc, angles: [0, 180] }]));
  const g = applyFill(grained, sparrow.holesPlan(grained));
  const host = g.data.parts.find((p) => p.id.startsWith("Diamond#"));
  assert.deepEqual(host.angles, [0, 180]);
  assert.equal(host.up, "fixed");
});

test("fillHoles with helpers: a helper fills the holes first, alone, then the filled job packs; every layout checked", async () => {
  const data = job();
  const order = [];
  // helpers that answer later, as workers do; the fill a little later than a pass
  const run = (task, payload) => { order.push(`${task} out`); return new Promise((done) => setTimeout(() => { order.push(task); done(engineTasks[task](payload)); }, task === "fill" ? 30 : 5)); };
  const bests = [];
  const result = await sparrow.pack(data, { maxTries: 6, seed: 1, fillHoles: true, run, helpers: 3, onBest: (b) => bests.push(b) });
  assert.equal(order[0], "fill out");
  assert.equal(order[1], "fill", "nothing else runs while the fill works");
  assert.ok(bests.length && result.best);
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  assert.deepEqual(checkLayout(data, result.best.layout).missing, []);
  assert.ok(order.indexOf("solve") > order.indexOf("fill"), "passes after the fill (the filled job)");
});

test("watching with helpers: the fill first, then one pass at a time (never the first), frames in the parts' own ids, the layouts as without", async () => {
  const data = job();
  let out = 0, most = 0, firstWatched = null;
  const run = (task, payload, onFrame) => new Promise((done) => setTimeout(() => {
    if (payload.watch) { out++; most = Math.max(most, out); if (task === "solve" && firstWatched === null) firstWatched = payload.seed; engineWatch(onFrame); }
    try {
      done(engineTasks[task](payload));
    } finally {
      if (payload.watch) { out--; engineWatch(null); }
    }
  }, task === "fill" ? 30 : 5));
  const frames = [], bests = [];
  const options = { maxTries: 6, seed: 1, fillHoles: true, run, helpers: 3 };
  const watched = await sparrow.pack(data, { ...options, onFrame: (f) => frames.push(f), watching: () => true, onBest: (b) => bests.push(b) });
  const plain = await sparrow.pack(data, options);
  assert.ok(frames.length > 3, `frames (${frames.length})`);
  assert.equal(most, 1, "one watched pass at a time");
  assert.notEqual(firstWatched, (1 >>> 0), "the first pass isn't watched");
  // the fill's frames come first: the host on the first sheet, one more part in its hole each time, all clear
  const fill = frames.filter((f) => f.stage === "fill" || f.stage === "full");
  assert.ok(fill.length >= 2, `fill frames (${fill.length})`);
  assert.deepEqual(frames.slice(0, fill.length), fill, "the fill's frames before any pass's");
  const went = fill.filter((f) => f.stage === "fill");
  went.forEach((f, i) => assert.ok(i === 0 || f.inside >= went[i - 1].inside || f.copy !== went[i - 1].copy, "one more part in each time"));
  for (const f of fill) assert.deepEqual(checkLayout(data, f.layout).problems, [], "a fill frame is a clear layout");
  for (const f of frames) {
    assert.ok(!f.layout.placements.some((p) => p.id.includes("#filled")) && !(f.part || "").includes("#filled"), "frames in the parts' own ids");
  }
  for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
  assert.deepEqual(watched.best.layout, plain.best.layout, "frames only look: the same best layout");
  // watching() false: no frames
  const none = [];
  await sparrow.pack(data, { ...options, onFrame: (f) => none.push(f), watching: () => false });
  assert.equal(none.length, 0);
});

for (const how of ["fillHoles", "openHoles"]) {
  test(`sparrow with ${how}: every layout passes the check, every copy placed, some in the hole`, async () => {
    const data = job();
    const bests = [];
    const result = await sparrow.pack(data, { maxTries: 2, seed: 1, [how]: true, onBest: (b) => bests.push(b) });
    assert.ok(result.best, "a layout");
    for (const b of bests) assert.deepEqual(checkLayout(data, b.layout).problems, []);
    assert.deepEqual(checkLayout(data, result.best.layout).missing, []);
    assert.ok(inHoles(data, result.best.layout) >= 1, "a part in the frame's hole");
  });
}
