// Benchmark jobs from one export: seeded random subsets of its parts, and all of them.
//   node bench/jobs.mjs <export.json> <out folder> [--sizes 20,50,100] [--draws 3]
// Writes <out>/<name>-<n>-<draw>.json and <out>/<name>-all.json (each a whole export, one copy of every part).
import { readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { basename, join } from "node:path";
import { seededRandom } from "../src/packer.js";

const args = process.argv.slice(2);
const opt = (name, fallback) => { const i = args.indexOf(`--${name}`); return i < 0 ? fallback : args[i + 1]; };
const [src, out] = args.filter((a, i) => !a.startsWith("--") && !(i > 0 && args[i - 1].startsWith("--")));
const sizes = opt("sizes", "20,50,100").split(",").map(Number);
const draws = Number(opt("draws", "3"));
const data = JSON.parse(readFileSync(src, "utf8"));
const name = basename(src, ".json");
mkdirSync(out, { recursive: true });
const write = (file, parts) => writeFileSync(join(out, file), JSON.stringify({ ...data, parts }));
for (const n of sizes) {
  if (n >= data.parts.length) continue;
  for (let d = 1; d <= draws; d++) {
    const random = seededRandom(`${name} ${n} ${d}`);
    const order = data.parts.map((p) => ({ p, k: random() })).sort((a, b) => a.k - b.k).map((x) => x.p);
    write(`${name}-${n}-${d}.json`, order.slice(0, n));
  }
}
write(`${name}-all.json`, data.parts);
console.log(`jobs written to ${out}`);
