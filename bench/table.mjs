// node bench/table.mjs <results.jsonl>... : a Markdown table of run-mt.mjs results (machine = the file's name up to "-").
import { readFileSync } from "node:fs";
const rows = [];
for (const file of process.argv.slice(2)) {
  const machine = file.split("/").pop().split("-")[0];
  for (const line of readFileSync(file, "utf8").split("\n")) if (line.startsWith("{")) rows.push({ machine, ...JSON.parse(line) });
}
const cell = (a) => (a && a.sheets != null ? `${a.sheets}, ${a.efficiency != null ? Math.round(a.efficiency * 100) + "%" : "(" + Math.round(a.used * 100) + "% of last)"}${a.ok === false ? " BAD" : ""}` : "–");
const marks = [...new Set(rows.flatMap((r) => r.at.map((a, i) => i)))];
const heads = rows[0].at.map((a, i) => `${[5, 10, 30, 60][i] ?? i} s`);
console.log(`| job | copies | machine | workers | engine | first layout | ${heads.join(" | ")} |`);
console.log(`|---|---|---|---|---|---|${heads.map(() => "---").join("|")}|`);
for (const r of rows) {
  console.log(`| ${r.job} | ${r.copies} | ${r.machine} | ${r.workers} | ${r.engine} | ${r.firstS == null ? "none" : r.firstS.toFixed(1) + " s"} | ${marks.map((i) => cell(r.at[i])).join(" | ")} |`);
}
console.log("\nCells: the best so far at that time: sheets, packing efficiency (outlines over the sheet area used, the last sheet up to its rightmost part).");
