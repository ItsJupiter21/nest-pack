// Where WebAssembly can't run (a content security policy without wasm-unsafe-eval), the engine falls back to
// SVGnest's packer, and its layouts still pass the check. Its own file: the engine's "can it load" answer is cached.
import test from "node:test";
import assert from "node:assert/strict";
import { checkLayout } from "../src/check.js";
import { exportOf, lPart, pacPart, parsed } from "./helpers.js";

test("no WebAssembly: SVGnest packs, and the layout passes the check", async () => {
  delete globalThis.WebAssembly;
  const warn = console.warn;
  console.warn = () => {};
  try {
    const engine = await import("../src/engine.js");
    const data = parsed(exportOf([pacPart(), lPart({ copies: 4 })]));
    const bests = [];
    const result = await engine.pack(data, { maxTries: 5, onBest: (b) => bests.push(b) });
    assert.ok(result.best, "a layout");
    assert.ok(bests.length && bests.every((b) => b.engine === undefined), "SVGnest's, not sparrow's");
    assert.deepEqual(checkLayout(data, result.best.layout).problems, []);
    assert.deepEqual(checkLayout(data, result.best.layout).missing, []);
  } finally {
    console.warn = warn;
  }
});
