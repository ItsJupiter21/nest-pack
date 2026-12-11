// Parts in holes on the synthetic jobs (test/holes-cases.js): both fill orders, against what a good fill gets.
//   node bench/holes-cases.mjs [--seeds 3]
import { parseExport, checkLayout, partLoops } from "../src/index.js";
import { allowedAngles } from "../src/format.js";
import { applyFill } from "../src/holes.js";
import { holesPlan } from "../src/sparrow.js";
import { cases } from "../test/holes-cases.js";

const i = process.argv.indexOf("--seeds");
const seeds = i < 0 ? 3 : Number(process.argv[i + 1]);
const area = (q) => { let a = 0; for (let k = 0; k < q.length; k++) { const p = q[k], n = q[(k + 1) % q.length]; a += p.x * n.y - n.x * p.y; } return Math.abs(a / 2); };

/** The plan's contents laid out with every host at each quarter turn, turned over or not: the problems found. */
function planProblems(data, plan) {
  const filled = applyFill(data, plan);
  const big = { ...data, settings: { ...data.settings, sheet: { width: 20000, height: 20000, margin: 0 } } };
  let problems = 0;
  for (const turn of [0, 1, 2, 3]) for (const flip of [false, true]) {
    let n = 0;
    // each part in a cell of its own, 1000 mm from the cell's edges whichever way it lies, at one of its own angles
    const placements = filled.data.parts.flatMap((p) => Array.from({ length: p.copies }, (_, c) => {
      const angles = allowedAngles(p);
      return { id: p.id, copy: c, sheet: 0, x: 2000 * (n % 9) + 1000, y: 2000 * Math.floor(n++ / 9) + 1000, angle: angles[turn % angles.length], check: p.check, ...(flip && p.up === "any" ? { flip: true } : {}) };
    }));
    const check = checkLayout(big, filled.expand({ settings: big.settings, placements }));
    problems += check.problems.length + check.missing.length;
  }
  return problems;
}

for (const c of cases()) {
  const { data, error } = parseExport(JSON.stringify(c.data));
  if (error) throw new Error(`${c.name}: ${error}`);
  const A = new Map(data.parts.map((p) => [p.id, area(partLoops(p, "coarse").outline)]));
  for (const smallFirst of [false, true]) {
    for (let seed = 1; seed <= seeds; seed++) {
      const t0 = performance.now();
      const plan = holesPlan(data, { seed, smallFirst });
      const ms = Math.round(performance.now() - t0);
      let moved = 0, depth = 0, mArea = 0;
      const never = [];
      const walk = (cs, d) => { for (const x of cs) { moved++; mArea += A.get(x.id); depth = Math.max(depth, d); if (c.ideal.never?.includes(x.id)) never.push(x.id); walk(x.contents || [], d + 1); } };
      for (const f of plan) walk(f.contents, 1);
      console.log(JSON.stringify({ case: c.name, order: smallFirst ? "small-first" : "big-first", seed, inHoles: moved, ideal: c.ideal.inHoles, depth, idealDepth: c.ideal.depth, areaM2: +(mArea / 1e6).toFixed(4), ms, problems: planProblems(data, plan), ...(never.length ? { never } : {}) }));
    }
  }
}
