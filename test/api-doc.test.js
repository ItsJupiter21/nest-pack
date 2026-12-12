// API.md is what other tools go by: everything nest-pack exports is in it and in the types, and its Node example runs.
// (The page in its quick start runs in the browser: node test/api-doc-page.js.)
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as nestPack from "../src/index.js";
import { exportOf, lPart, rationalDisc } from "./helpers.js";

const read = (file) => readFileSync(new URL(`../${file}`, import.meta.url), "utf8");
const doc = read("API.md"), types = read("src/index.d.ts");

test("API.md and the types have every export, and no others", () => {
  for (const name of Object.keys(nestPack)) {
    assert.match(doc, new RegExp(`\`${name}\\b`), `API.md: ${name}`);
    assert.match(types, new RegExp(`export (const|function) ${name}\\b`), `index.d.ts: ${name}`);
  }
  for (const [, name] of types.matchAll(/export (?:const|function) (\w+)/g)) assert.ok(name in nestPack, name);
});

test("API.md: the values it names", () => {
  assert.match(doc, new RegExp(`now \\*\\*${nestPack.API_VERSION}\\*\\*`));
  const lines = doc.split("\n");
  for (const [name, value] of [["`quietMs`", nestPack.QUIET], ["`MAX_LAYOUT_TEXT`", nestPack.MAX_LAYOUT_TEXT], ["`MAX_COPIES`", nestPack.MAX_COPIES],
    ["`COARSE`", nestPack.COARSE], ["`DENSE`", nestPack.DENSE], ["`earlierSheets`", nestPack.EARLIER_SHEETS]]) {
    assert.ok(lines.some((l) => l.includes(name) && l.includes(String(value))), `${name} ${value}`);
  }
  // every option startNesting takes, and every stage the engine sends
  const options = /startNesting\(data, \{([^}]*)\}/.exec(read("src/index.js"))[1].split(",").map((o) => o.trim().split(" ")[0]);
  for (const o of options) { assert.match(doc, new RegExp(`\`${o}\\b`), o); assert.match(types, new RegExp(`\\b${o}\\?:`), o); }
});

test("the page uses only what API.md promises", () => {
  const [stable] = doc.split("\n## Without workers");
  for (const file of ["site/page.js", "index.html"]) {
    const text = read(file);
    assert.deepEqual([...text.matchAll(/["'(]([^"'()\s]*src\/[^"'()\s]*)["')]/g)].map((m) => m[1]).filter((f) => f !== "../src/index.js" && !/^site\//.test(f)), [], file);
    for (const [, names] of text.matchAll(/import \{([^}]*)\} from "\.\.\/src\/index\.js"/g)) {
      for (const name of names.split(",").map((n) => n.trim())) assert.match(stable, new RegExp(`\`${name}\\(`), name);
    }
  }
});

test("frameSvg: clashing parts are marked, clear ones aren't", () => {
  const data = nestPack.parseExport(exportOf([lPart({ copies: 2 })])).data, [part] = data.parts;
  const frame = (x) => ({ pass: 1, sheet: 1, stage: "push", part: part.id, layout: { settings: data.settings, placements: [0, x].map((dx, copy) =>
    ({ id: part.id, copy, sheet: 1, x: 50 + dx, y: 50, angle: 0, check: part.check })) } });
  const hot = nestPack.frameSvg(data, frame(5)), clear = nestPack.frameSvg(data, frame(part.w + data.settings.distance + 1));
  assert.deepEqual([hot.match(/ hot"/g)?.length, /class="clash"/.test(hot), />Sheet 2</.test(hot)], [2, true, true]);
  assert.deepEqual([/ hot"/.test(clear), /class="clash"/.test(clear), clear.match(/class="part/g).length], [false, false, 2]);
});

test("API.md: links lead somewhere", () => {
  const slug = (h) => h.toLowerCase().replace(/[`]/g, "").replace(/[^\w\- ]/g, "").trim().replace(/ /g, "-");
  const anchors = (text) => new Set([...text.matchAll(/^#+ (.*)$/gm)].map((m) => slug(m[1])));
  for (const file of ["API.md", "FORMAT.md"]) {
    for (const [, to, anchor] of read(file).matchAll(/\]\((?!http)([^)#]*)(?:#([^)]*))?\)/g)) {
      if (to.endsWith("/")) continue;
      const target = read(to || file);
      if (anchor) assert.ok(anchors(target).has(anchor), `${file}: ${to}#${anchor}`);
    }
  }
});

test("API.md: the example without workers", async () => {
  const code = /```js\n(import[\s\S]*?)```/.exec(doc)[1].replace('"nest-pack"', JSON.stringify(new URL("../src/index.js", import.meta.url).href));
  const { nest } = await import(`data:text/javascript,${encodeURIComponent(code)}`);
  const layout = await nest(JSON.stringify(exportOf([lPart(), rationalDisc()])), 1);
  assert.ok(layout.placements.length > 0);
  await assert.rejects(nest("{}"), Error);
  // with a no-go zone and a limit on the sheets: packed round it, and what doesn't fit left out
  const job = { ...exportOf([lPart({ copies: 200 })]), format: "nest-layout 4" };
  job.settings = { ...job.settings, maxSheets: 1, keepOut: [{ outline: [0, 0, 0, 400, 0, 0, 400, 2000, 0, 0, 2000, 0] }] };
  const { data, error } = nestPack.parseExport(job);
  assert.equal(error, undefined);
  const check = nestPack.checkLayout(data, await nest(JSON.stringify(job), 1));
  assert.deepEqual(check.problems, []);
  assert.ok(check.placed.length > 0 && check.missing.length > 0);
});

test("pack: the engine isn't loaded with index.js", () => {
  assert.doesNotMatch(read("src/index.js"), /^(import|export) .*"\.\/(engine|sparrow)\.js"/m);
});

test("startNesting: a worker that can't start rejects done, the ones that did are ended", async () => {
  const data = nestPack.parseExport(exportOf([lPart()])).data;
  let made = 0, ended = 0;
  const createWorker = () => {
    if (++made === 3) throw new Error("no worker here");
    return { postMessage() {}, terminate() { ended++; } };
  };
  const run = nestPack.startNesting(data, { workers: 4, createWorker });
  await assert.rejects(run.done, /no worker here/);
  run.watch(true); run.stop();
  assert.deepEqual([made, ended], [3, 2]);
});
