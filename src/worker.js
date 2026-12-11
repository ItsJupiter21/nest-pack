// nest-pack's one worker file: hosts bundle this one file (package export "nest-pack/worker") and nothing else.
// The first message says what it is:
//   { role: "main", data, quietMs, seed, ports, watch }: runs the packing, with one MessagePort per helper (maybe none), and
//     posts { type: "best" | "progress" | "done", ... }; with watch, also { type: "frame", frame } as it works. { type: "lost", helper } says a helper broke: its jobs, and
//     every later one, are worked out here.
//   { role: "helper", port }: works out the engine's tasks sent over that port.
import * as engine from "./engine.js";
import { runMain } from "./run.js";

let ports = [];
const jobs = new Map();
let nextJob = 0;

// Jobs go to the least busy helper; a broken helper's share goes to the others.
function run(task, payload) {
  const live = ports.filter(Boolean);
  if (!live.length) return Promise.resolve(engine.tasks[task](payload));
  const job = nextJob++;
  // the helper with the fewest jobs waiting
  const load = (i) => [...jobs.values()].filter((w) => w.at === i).length;
  const at = live.map((p) => ports.indexOf(p)).reduce((a, b) => (load(b) < load(a) ? b : a));
  return new Promise((done) => {
    jobs.set(job, { task, payload, done, at });
    ports[at].postMessage({ job, task, payload });
  });
}

function listen(port) {
  port.onmessage = (event) => {
    const { job, result } = event.data;
    const waiting = jobs.get(job);
    if (!waiting) return;
    jobs.delete(job);
    waiting.done(result);
  };
}

self.onmessage = (event) => {
  const m = event.data;
  if (m.role === "helper") {
    m.port.onmessage = (e) => {
      const { job, task, payload } = e.data;
      m.port.postMessage({ job, result: engine.tasks[task](payload) });
    };
  } else if (m.type === "lost") {
    ports[m.helper] = null;
    for (const [job, w] of jobs) if (w.at === m.helper) { jobs.delete(job); w.done(engine.tasks[w.task](w.payload)); }
  } else if (m.role === "main") {
    ports = m.ports || [];
    ports.forEach(listen);
    runMain({ engine, data: m.data, quietMs: m.quietMs, seed: m.seed, run, helpers: ports.length, watch: !!m.watch, partsInHoles: !!m.partsInHoles, post: (message) => postMessage(message) })
      .catch((error) => setTimeout(() => { throw error; }));     // to the host's onerror
  }
};
