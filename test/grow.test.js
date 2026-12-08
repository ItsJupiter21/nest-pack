// Every grown outline keeps at least `by` mm from the true part, and not much more.
import test from "node:test";
import assert from "node:assert/strict";
import { gap } from "../src/check.js";
import { COARSE, partLoops } from "../src/format.js";
import { grow } from "../src/shapes.js";
import { cornerPart, exportOf, fixture, fromV2, pacPart, parsed, rationalDisc, wavePart } from "./helpers.js";

const far = [{ x: -1e4, y: -1e4, b: 0 }, { x: 1e4, y: -1e4, b: 0 }, { x: 1e4, y: 1e4, b: 0 }, { x: -1e4, y: 1e4, b: 0 }];
const parts = [
  ...parsed(fromV2(fixture("sample-export.json"))).parts,
  ...parsed(fromV2(fixture("sample-sean-export.json"))).parts,
  ...parsed(exportOf([wavePart(), rationalDisc(), cornerPart(), pacPart()])).parts,
];
for (const part of parts) {
  test(`${part.id}: grown by at least the distance`, () => {
    const by = 5.01;
    const grown = grow(partLoops(part, "coarse").outline, by);
    const ring = grown.map((p) => ({ x: p.x, y: p.y, b: 0 }));
    // Measured from the dense outline, which holds the part and is within 1 um of it.
    const g = gap({ outline: partLoops(part, "dense").outline, holes: [] }, { outline: far, holes: [ring] });
    assert.ok(g >= by - 1e-5 && g <= by + 0.05 + COARSE, `${grown.length} points, ${g.toFixed(5)} mm from the part`);
  });
}
