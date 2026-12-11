// nest-pack's one worker file: hosts bundle this one file (package export "nest-pack/worker") and nothing else.
// The first message says what it is:
//   { role: "main", data, quietMs, seed, ports, frames, watch }: runs the packing, with one MessagePort per helper (maybe
//     none), and posts { type: "best" | "progress" | "done", ... }; with frames, also { type: "frame", frame } from one
//     pass at a time while watching (watch: at the start; { type: "watch", on } changes it). { type: "lost", helper }
//     says a helper broke: its jobs, and every later one, are worked out here.
//   { role: "helper", port }: works out the engine's tasks sent over that port; for a request with watch: true, posts
//     { job, frame } for each frame before { job, result }.
import * as engine from "./engine.js";
import { runMain } from "./run.js";

let ports = [];
let watching = false;
const jobs = new Map();
let nextJob = 0;

/** A task worked out here, its frames (watch: true) to onFrame. */
function local(task, payload, onFrame) {
  if (!onFrame || !payload.watch) return engine.tasks[task]({ ...payload, watch: false });
  engine.watch(onFrame);
  try {
    return engine.tasks[task](payload);
  } finally {
    engine.watch(null);
  }
}

// Jobs go to the least busy helper; a broken helper's share goes to the others (and to here when none is left).
function run(task, payload, onFrame) {
  const live = ports.filter(Boolean);
  if (!live.length) return Promise.resolve(local(task, payload, onFrame));
  const job = nextJob++;
  // the helper with the fewest jobs waiting
  const load = (i) => [...jobs.values()].filter((w) => w.at === i).length;
  const at = live.map((p) => ports.indexOf(p)).reduce((a, b) => (load(b) < load(a) ? b : a));
  return new Promise((done) => {
    jobs.set(job, { task, payload, done, at, onFrame });
    ports[at].postMessage({ job, task, payload });
  });
}

function listen(port) {
  port.onmessage = (event) => {
    const { job, result, frame } = event.data;
    const waiting = jobs.get(job);
    if (!waiting) return;
    if (frame !== undefined) return waiting.onFrame?.(frame);
    jobs.delete(job);
    waiting.done(result);
  };
}

self.onmessage = (event) => {
  const m = event.data;
  if (m.role === "helper") {
    m.port.onmessage = (e) => {
      const { job, task, payload } = e.data;
      m.port.postMessage({ job, result: local(task, payload, (frame) => m.port.postMessage({ job, frame })) });
    };
  } else if (m.type === "lost") {
    ports[m.helper] = null;
    for (const [job, w] of jobs) if (w.at === m.helper) { jobs.delete(job); w.done(local(w.task, w.payload)); }
  } else if (m.type === "watch") {
    watching = !!m.on;
  } else if (m.role === "main") {
    ports = m.ports || [];
    ports.forEach(listen);
    watching = !!m.watch;
    runMain({ engine, data: m.data, quietMs: m.quietMs, seed: m.seed, run, helpers: ports.length, frames: !!m.frames, watching: () => watching, partsInHoles: !!m.partsInHoles, post: (message) => postMessage(message) })
      .catch((error) => setTimeout(() => { throw error; }));     // to the host's onerror
  }
};
