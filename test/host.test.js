// The worker shell: whatever the engine gives, only layouts that pass the check reach the host.
import test from "node:test";
import assert from "node:assert/strict";
import { startNesting } from "../src/index.js";
import { runMain } from "../src/run.js";
import * as engine from "../src/engine.js";
import { exportOf, lPart, parsed } from "./helpers.js";

const data = parsed(exportOf([lPart({ copies: 2 })]));
const at = (x) => ({ id: "L", x, y: 10, sheet: 0, check: "13,14,15" });
const good = { settings: data.settings, placements: [at(10), at(200)] };
const bad = { settings: data.settings, placements: [at(10), at(15)] };          // the two copies overlap

test("an engine's layout that fails the check never reaches the host", async () => {
  const fake = {
    pack: async (d, { onBest, onProgress }) => {
      onBest({ layout: bad, sheets: 1, tries: 1, tooBig: [] });
      onProgress({ tries: 1, rejected: 0 });
      onBest({ layout: good, sheets: 1, tries: 2, tooBig: [] });
      return { tries: 2, tooBig: [], none: false };
    },
  };
  const posted = [];
  await runMain({ engine: fake, data, run: () => Promise.reject(new Error("no tasks")), post: (m) => posted.push(m) });
  const bests = posted.filter((m) => m.type === "best");
  assert.equal(bests.length, 1);
  assert.deepEqual(bests[0].layout, good);
  assert.equal(posted.find((m) => m.type === "progress").rejected, 1);
  assert.deepEqual(posted.at(-1), { type: "done", tries: 2, tooBig: [], none: false });
});

test("the engine's tasks run through the host's runner", async () => {
  let asked = 0;
  const run = (task, payload) => { asked++; return Promise.resolve(engine.tasks[task](payload)); };
  const posted = [];
  await runMain({ engine, data, quietMs: 0, seed: 1, run, post: (m) => posted.push(m) });
  assert.ok(asked > 0, "tasks went through run()");
  assert.ok(posted.some((m) => m.type === "best"));
});

test("workers in all: the cores but one by default, at least 2; as many as asked for", () => {
  const count = (cores, options) => {
    const real = Object.getOwnPropertyDescriptor(globalThis, "navigator");
    Object.defineProperty(globalThis, "navigator", { value: { hardwareConcurrency: cores }, configurable: true });
    let made = 0;
    const createWorker = () => { made++; return { postMessage() {}, terminate() {} }; };
    try {
      startNesting({ parts: [] }, { createWorker, ...options }).stop();
    } finally {
      if (real) Object.defineProperty(globalThis, "navigator", real); else delete globalThis.navigator;
    }
    return made;
  };
  assert.equal(count(32), 31);
  assert.equal(count(4), 3);
  assert.equal(count(2), 2);
  assert.equal(count(1), 2);
  assert.equal(count(32, { workers: 6 }), 6);
  assert.equal(count(32, { helpers: 3 }), 4);
});
