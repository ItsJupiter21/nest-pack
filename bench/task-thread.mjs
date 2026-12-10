// A helper thread for bench/run-mt.mjs: works out the engine's tasks, as nest-pack's helper workers do.
import { parentPort } from "node:worker_threads";
import { tasks } from "../src/engine.js";
parentPort.on("message", ({ id, task, payload }) => parentPort.postMessage({ id, result: tasks[task](payload) }));
