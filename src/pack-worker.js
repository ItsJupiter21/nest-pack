// The packing worker. Gets { data, quietMs, ports } (ports: one MessagePort per helper worker, maybe none) and posts
// { type: "best", layout, sheets, tries, tooBig, tolerance }, { type: "progress", tries, rejected } and { type: "done", ... }.
// { type: "lost", helper } says a helper broke: its jobs, and every later one, are worked out here.
import { pack } from "./packer.js";
import { outerNfp } from "./shapes.js";

let ports = [];
const jobs = new Map();
let nextJob = 0;

// With 3 helpers or more, the last third work only for the finer levels and the rest only for the search, so neither
// waits behind the other's jobs (a finer one takes several times as long). A broken helper's share goes to the others.
function nfp(A, B, level = 0) {
  const live = ports.filter(Boolean);
  if (!live.length) return Promise.resolve(outerNfp(A, B));
  const fine = ports.length >= 3 ? Math.ceil(ports.length / 3) : 0;
  const mine = live.filter((p) => (ports.indexOf(p) >= ports.length - fine) === (level > 0));
  const pool = mine.length ? mine : live;
  const job = nextJob++;
  const at = ports.indexOf(pool[job % pool.length]);
  return new Promise((done) => {
    jobs.set(job, { A, B, done, at });
    ports[at].postMessage({ job, A, B });
  });
}

function listen(port) {
  port.onmessage = (event) => {
    const { job, nfp: result } = event.data;
    const waiting = jobs.get(job);
    if (!waiting) return;
    jobs.delete(job);
    waiting.done(result);
  };
}

self.onmessage = async (event) => {
  const m = event.data;
  if (m.type === "lost") {
    ports[m.helper] = null;
    for (const [job, w] of jobs) if (w.at === m.helper) { jobs.delete(job); w.done(outerNfp(w.A, w.B)); }
    return;
  }
  ports = m.ports || [];
  ports.forEach(listen);
  const result = await pack(m.data, {
    nfp,
    quietMs: m.quietMs,
    onBest: (best) => postMessage({ type: "best", ...best }),
    onProgress: (progress) => postMessage({ type: "progress", ...progress }),
  });
  postMessage({ type: "done", tries: result.tries, tooBig: result.tooBig, none: result.none });
};
