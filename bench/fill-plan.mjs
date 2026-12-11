// Which parts go in which parts' holes (src/holes.js fillPlan), for bench/run-mt.mjs --holes fill --plan <file>.
//   node bench/fill-plan.mjs <export.json> <plan.json>
import { readFileSync, writeFileSync } from "node:fs";
import { parseExport } from "../src/index.js";
import { fillPlan } from "../src/holes.js";

const [file, out] = process.argv.slice(2);
const { data, error } = parseExport(readFileSync(file, "utf8"));
if (error) throw new Error(error);
const t0 = performance.now();
const plan = fillPlan(data);
writeFileSync(out, JSON.stringify(plan));
console.log(JSON.stringify({ hosts: plan.length, moved: plan.reduce((n, f) => n + f.contents.length, 0), seconds: +((performance.now() - t0) / 1000).toFixed(1) }));
