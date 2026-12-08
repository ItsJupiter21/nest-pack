// gap() skips pieces by their boxes and holes no part can be in. It must give the same answer as comparing every piece.
import test from "node:test";
import assert from "node:assert/strict";
import { box, gap, gapEveryPiece, place } from "../src/check.js";
import { partLoops, parseExport } from "../src/format.js";
import { cornerPart, exportOf, fixture, lPart, pacPart, parsed, rationalDisc, wavePart } from "./helpers.js";

const parts = [
  // Nest's own v3 exports: side plates and Sean's plates have many holes, the teardrop a 280-degree arc in its hole
  ...parsed(JSON.parse(fixture("external-sample-export.json"))).parts,
  ...parsed(JSON.parse(fixture("external-sample-sean-export.json"))).parts,
  ...parsed(JSON.parse(fixture("external-sample-teardrop-export.json"))).parts,
  // Splines (a periodic hole too), and an arc over a half circle
  ...parsed(exportOf([wavePart(), rationalDisc(), cornerPart(), pacPart(), lPart()])).parts,
];
let rnd = 7;
const random = () => ((rnd = (rnd * 16807) % 2147483647) / 2147483647);
const put = (part, angle, x, y, flip) => {
  const loops = partLoops(part, "dense");
  return { outline: place(loops.outline, angle, x, y, flip, part.w), holes: loops.holes.map((h) => place(h, angle, x, y, flip, part.w)) };
};

test("gap() = every piece against every piece, near and inside holes, turned over or not", () => {
  const holed = parts.filter((p) => (p.holes || []).length);
  const small = parts.reduce((a, b) => (a.w * a.h < b.w * b.h ? a : b));
  const discs = parts.filter((p) => p.w === 40 && p.h === 40);
  let apart = 0, overlap = 0, inHole = 0;
  for (let i = 0; i < 1500; i++) {
    let A, B;
    if (i % 4 === 0) {
      // A disc (one is a rational spline) about the middle of a hole that can hold it: inside it, or across its edge.
      const hosts = parts.filter((p) => partLoops(p, "dense").holes.some((h) => { const b = box(h); return b.x1 - b.x0 > 50 && b.y1 - b.y0 > 50; }));
      const host = hosts[Math.floor(random() * hosts.length)];
      A = put(host, [0, 90, 180, 270][Math.floor(random() * 4)], 0, 0, random() < 0.5);
      const h = A.holes.map(box).find((b) => b.x1 - b.x0 > 50 && b.y1 - b.y0 > 50);
      const disc = discs[Math.floor(random() * discs.length)];
      B = put(disc, random() * 360, (h.x0 + h.x1) / 2 - disc.w / 2 + (random() - 0.5) * 30, (h.y0 + h.y1) / 2 - disc.h / 2 + (random() - 0.5) * 30, random() < 0.5);
    } else if (i % 3 === 0) {
      // B's start near a point of one of A's holes: in it, across its edge, or just outside.
      A = put(holed[Math.floor(random() * holed.length)], random() * 360, 0, 0, random() < 0.5);
      const h = A.holes[Math.floor(random() * A.holes.length)], q = h[Math.floor(random() * h.length)];
      B = put(small, random() * 360, q.x + (random() - 0.5) * 40, q.y + (random() - 0.5) * 40, random() < 0.5);
    } else {
      A = put(parts[Math.floor(random() * parts.length)], random() * 360, 0, 0, random() < 0.5);
      B = put(parts[Math.floor(random() * parts.length)], random() * 360, random() * 900 - 300, random() * 700 - 300, random() < 0.5);
    }
    const fast = gap(A, B), slow = gapEveryPiece(A, B);
    assert.ok(Math.abs(fast - slow) <= 1e-12, `case ${i}: gap ${fast}, every piece ${slow}`);
    if (fast === 0) overlap++; else apart++;
    // B clear inside one of A's holes: its start inside A's outline, and not touching A.
    if (fast > 0 && gapEveryPiece({ outline: A.outline, holes: [] }, { outline: [B.outline[0]], holes: [] }) === 0) inHole++;
  }
  assert.ok(apart > 300 && overlap > 100 && inHole > 40, `${apart} apart (${inHole} clear inside a hole), ${overlap} overlapping`);
  console.log(`   ${apart} apart (${inHole} clear inside a hole), ${overlap} overlapping`);
});

test("an export from the older Nest says to export again", () => {
  assert.match(parseExport('{"format":"nest-layout 2"}').error, /Update Nest in your document and export again/);
  assert.match(parseExport("hello").error, /Nest or Sheet layout/);
});
