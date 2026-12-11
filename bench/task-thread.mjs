// A helper thread for bench/run-mt.mjs: works out the engine's tasks, as nest-pack's helper workers do (a watched
// request's frames first, as { id, frame }).
import { parentPort } from "node:worker_threads";
import { tasks, watch } from "../src/engine.js";
parentPort.on("message", ({ id, task, payload }) => {
  if (payload.watch) watch((frame) => parentPort.postMessage({ id, frame }));
  try {
    parentPort.postMessage({ id, result: tasks[task](payload) });
  } finally {
    watch(null);
  }
});
