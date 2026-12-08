// The checker's exact gaps against brute force (many points along every piece).
import test from "node:test";
import assert from "node:assert/strict";
import { box, gap, pieces, place, area } from "../src/check.js";
import { partLoops } from "../src/format.js";
import { fixture, fromV2, parsed } from "./helpers.js";

function dense(loop, n) {
  const pts = [];
  for (const piece of pieces(loop)) {
    for (let k = 0; k < n; k++) {
      const t = k / n;
      if (piece.c) {
        const a = piece.a0 + piece.sweep * t;
        pts.push({ x: piece.c.x + piece.r * Math.cos(a), y: piece.c.y + piece.r * Math.sin(a) });
      } else pts.push({ x: piece.p.x + t * (piece.q.x - piece.p.x), y: piece.p.y + t * (piece.q.y - piece.p.y) });
    }
  }
  return pts;
}

for (const file of ["sample-export.json", "sample-sean-export.json"]) {
  test(`${file}: arcs, boxes, areas and gaps`, () => {
    const data = parsed(fromV2(fixture(file)));
    let worst = 0;
    for (const part of data.parts) for (const piece of pieces(partLoops(part).outline)) {
      if (!piece.c) continue;
      const end = piece.a0 + piece.sweep;
      worst = Math.max(worst, Math.abs(Math.hypot(piece.p.x - piece.c.x, piece.p.y - piece.c.y) - piece.r),
        Math.hypot(piece.c.x + piece.r * Math.cos(end) - piece.q.x, piece.c.y + piece.r * Math.sin(end) - piece.q.y));
    }
    assert.ok(worst < 1e-9, `arcs end where they should (${worst})`);
    for (const part of data.parts) {
      const loop = place(partLoops(part).outline, 37, 100, 50), b = box(loop), pts = dense(loop, 4000);
      const x0 = Math.min(...pts.map((p) => p.x)), x1 = Math.max(...pts.map((p) => p.x));
      const y0 = Math.min(...pts.map((p) => p.y)), y1 = Math.max(...pts.map((p) => p.y));
      assert.ok(b.x0 <= x0 + 1e-9 && b.x1 >= x1 - 1e-9 && x0 - b.x0 < 1e-3 && b.x1 - x1 < 1e-3 && b.y0 <= y0 + 1e-9 && y0 - b.y0 < 1e-3 &&
        b.y1 >= y1 - 1e-9 && b.y1 - y1 < 1e-3, `${part.id}: box`);
      const a = area(partLoops(part).outline);
      assert.ok(a > 0 && a <= part.w * part.h + 1e-6, `${part.id}: area ${a}`);
    }
    let worstGap = 0, rnd = 1;
    const random = () => ((rnd = (rnd * 16807) % 2147483647) / 2147483647);
    for (let i = 0; i < 60; i++) {
      const pa = data.parts[Math.floor(random() * data.parts.length)], pb = data.parts[Math.floor(random() * data.parts.length)];
      const ra = random() * 360, rb = random() * 360, x = random() * 700 - 200, y = random() * 500 - 200;
      const la = partLoops(pa), lb = partLoops(pb);
      const A = { outline: place(la.outline, ra, 0, 0), holes: la.holes.map((h) => place(h, ra, 0, 0)) };
      const B = { outline: place(lb.outline, rb, x, y), holes: lb.holes.map((h) => place(h, rb, x, y)) };
      const g = gap(A, B);
      const da = [A.outline, ...A.holes].flatMap((l) => dense(l, 600)), db = [B.outline, ...B.holes].flatMap((l) => dense(l, 600));
      let brute = Infinity;
      for (const p of da) for (const q of db) brute = Math.min(brute, Math.hypot(p.x - q.x, p.y - q.y));
      if (g === 0) {
        const bx = (pts) => [Math.min(...pts.map((p) => p.x)), Math.max(...pts.map((p) => p.x)), Math.min(...pts.map((p) => p.y)), Math.max(...pts.map((p) => p.y))];
        const [a0, a1, a2, a3] = bx(da), [b0, b1, b2, b3] = bx(db);
        const nested = (a0 <= b0 && a1 >= b1 && a2 <= b2 && a3 >= b3) || (b0 <= a0 && b1 >= a1 && b2 <= a2 && b3 >= a3);
        assert.ok(brute < 2 || nested, `overlap reported, but the points are ${brute} apart`);
        continue;
      }
      worstGap = Math.max(worstGap, g - brute);
      assert.ok(g <= brute + 1e-9 && brute - g <= 0.05, `exact ${g} vs points ${brute}`);
    }
    assert.ok(worstGap <= 1e-9);
  });
}
