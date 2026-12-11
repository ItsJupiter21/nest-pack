// Which parts go in which parts' holes (the engine's fill, src/sparrow.js holesPlan), for a look or for
// bench/run-mt.mjs --holes fill --plan <file>.
//   node bench/fill-plan.mjs <export.json> <plan.json> [--samples 400]
import { readFileSync, writeFileSync } from "node:fs";
import { parseExport } from "../src/index.js";
import { holesPlan } from "../src/sparrow.js";
import { applyFill } from "../src/holes.js";

const args = process.argv.slice(2);
const i = args.indexOf("--samples");
const samples = i < 0 ? undefined : Number(args[i + 1]);
const [file, out] = args.filter((a, k) => !a.startsWith("--") && !(k > 0 && args[k - 1].startsWith("--")));
const { data, error } = parseExport(readFileSync(file, "utf8"));
if (error) throw new Error(error);
const t0 = performance.now();
const plan = holesPlan(data, { samples });
writeFileSync(out, JSON.stringify(plan));
console.log(JSON.stringify({ hosts: plan.length, moved: applyFill(data, plan).moved, seconds: +((performance.now() - t0) / 1000).toFixed(2) }));
