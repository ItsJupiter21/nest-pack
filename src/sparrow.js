// The sparrow engine: sheets filled one by one with sparrow's placement search and separator (engine-sparrow/, built
// to WebAssembly by engine-sparrow/build-wasm.sh into src/sparrow/). A first pass gives a whole layout within seconds;
// passes with other seeds and more effort follow, on the helper workers when there are any, and the best one is kept.
import { partLoops, allowedAngles } from "./format.js";
import { checkLayout, lastSheetUse } from "./check.js";
import { initSync, solve_json, solve_json_watch, fill_json, fill_json_watch } from "./sparrow/glue.js";
import { WASM } from "./sparrow/wasm.js";
import { QUIET } from "./packer.js";
import { grow, holding } from "./shapes.js";
import { engineZones } from "./zones.js";
import { applyFill, fillFrame, fillRequest, openHoles, planOf, roomyHoles, shrink, smallestSide } from "./holes.js";

/** mm: outlines are simplified this much, holding the part (at most twice this outside it), to read them in faster. */
const HOLD = 0.1;
/** The parts' fail-fast poles (jagua-rs's n_pole_limits): fewer than sparrow's default, to read them in faster. */
const POLES = [[24, 0], [10, 0.8], [6, 0.9]];
/** The fill's poles: fewer still, as its parts are read in for a few hundred placements only (2 s less on plates-160). */
const FILL_POLES = [[8, 0], [4, 0.8], [2, 0.9]];
/** mm: an opened hole's channel, cut after growing (only the packer sees it: the part is cut whole). */
const OPEN_WIDTH = 0.02;
/** mm between parts and no-go zones beyond the distance: the engine's SLACK. */
const SLACK = 0.01;
/** No-go zones go to the engine in tiles at most this many times as long as the biggest part (it measures overlaps tile by tile). */
const ZONE_TILE = 1;

let loaded = null;

/** Loads the WebAssembly once; false when this place can't run it (a content security policy without wasm-unsafe-eval). */
export function ready() {
  if (loaded === null) {
    try {
      const text = atob(WASM);
      const bytes = new Uint8Array(text.length);
      for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
      initSync({ module: bytes });
      loaded = true;
    } catch (error) {
      console.warn("nest-pack: the sparrow engine can't run here", error);
      loaded = false;
    }
  }
  return loaded;
}

/**
 * Effort per pass. The first is the quick one; then quick ones with other seeds (another last sheet) alternate with
 * ones that push more parts onto each sheet (fewer sheets), harder as the passes go on. Every pass presses the last
 * sheet towards x = 0 (compress: failed steps allowed), for a clean strip at the right. Every fourth pass also turns
 * parts without a grain in 45° steps (step): on robot plates that is sometimes better, often not, so it is one try
 * among the others.
 */
export function passOptions(pass) {
  const round = Math.min(2, pass >> 3);       // pushes get harder with the passes, up to a point
  switch (pass % 4) {
    case 0: return pass === 0 ? { effort: 0, iters: 20, compress: 0 } : { effort: 1 + round, iters: 50, compress: 6 };
    case 1: return { effort: 1, iters: 20, compress: 6 };
    case 2: return { effort: 0, iters: 50, compress: 8, step: 45 };
    default: return { effort: 2 + round, iters: 20, compress: 6 };
  }
}

/** The engine's request for an export: parts by index, outlines that hold them. */
export function request(data, { seed = 1, pass = 0, seconds = 300, open = false } = {}) {
  const { step, ...options } = passOptions(pass);
  // (open: holes a part could go in are opened to the outside by a hair-thin channel, so the packer can use them.
  // Outlines are grown here by half the distance, the holes shrunk by as much, and the channel cut after that: a channel
  // the engine had to grow would be at least the distance wide, and a neighbour's corner could reach in at its mouth.
  // The engine then gets distance 0 and the margin less half the distance.)
  const D = data.settings.distance;
  const side = open ? smallestSide(data) : 0;
  for (const p of data.parts) slant(p, data.settings.sheet);
  const outline = (p) => {
    const L = partLoops(p, "coarse");
    const held = holding(L.outline, HOLD);
    if (!open) return held;
    const grown = grow(held, D / 2);
    const holes = roomyHoles(L.holes, D, side).flatMap((h) => shrink(h, D / 2));
    return openHoles(grown, holes, OPEN_WIDTH) ?? grown;
  };
  return {
    sheet: open ? { ...data.settings.sheet, margin: data.settings.sheet.margin - D / 2 } : data.settings.sheet,
    distance: open ? 0 : D,
    ...zoneRequest(data),
    seconds,
    seed,
    workers: 1,
    poles: POLES,
    ...(open ? { keep_notches: true } : {}),
    ...options,
    parts: data.parts.map((p) => ({
      outline: outline(p).map((q) => [q.x, q.y]),
      w: p.w,
      copies: p.copies,
      angles: anglesFor(p, step),
      flip: p.up === "any",
    })),
  };
}

/** The request's no-go zones (grown as the parts are) and its limit on the sheets: nothing for an export without. */
function zoneRequest(data) {
  const { keepOut, maxSheets, distance } = data.settings;
  const longest = Math.max(...data.parts.map((p) => Math.max(p.w, p.h)));
  return {
    ...(keepOut?.length ? { keep_out: engineZones(data, (distance + SLACK) / 2, distance / 2, Math.max(1, longest * ZONE_TILE)) } : {}),
    ...(maxSheets ? { max_sheets: maxSheets } : {}),
  };
}

/**
 * The angles a part is tried at: its grain's, else quarter turns, or every `step` degrees when given; and a part without a
 * grain that only fits the sheet on the slant also gets the angle it fits best at (`slant`).
 */
function anglesFor(part, step) {
  if (part.angles) return allowedAngles(part);
  const base = step ? Array.from({ length: Math.round(360 / step) }, (_, i) => i * step) : allowedAngles(part);
  return [...base, ...(slanted.get(part) || [])];
}

/**
 * A part without a grain whose box fits no quarter turn inside the sheet's margin may still fit turned: the angle where
 * its outline's box leaves the most room (to 0.5°), and that turned over end for end. Worked out once per part and sheet.
 */
const slanted = new WeakMap();
function slant(part, sheet) {
  if (part.angles || slanted.has(part)) return;
  const W = sheet.width - 2 * sheet.margin, H = sheet.height - 2 * sheet.margin;
  const fits = (w, h) => w <= W + 1e-6 && h <= H + 1e-6;
  if (fits(part.w, part.h) || fits(part.h, part.w)) return slanted.set(part, []);
  const pts = holding(partLoops(part, "coarse").outline, HOLD);
  let best = null;
  for (let i = 1; i < 360; i++) {
    const a = i / 2, r = (a * Math.PI) / 180, c = Math.cos(r), s = Math.sin(r);
    let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
    for (const q of pts) {
      const x = q.x * c - q.y * s, y = q.x * s + q.y * c;
      if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
    }
    const room = Math.min(W - (x1 - x0), H - (y1 - y0));
    if (room >= 0 && (!best || room > best.room)) best = { a, room };
  }
  slanted.set(part, best ? [best.a, best.a + 180] : []);
}

/** Where a watched pass's frames go (`watch`): one sink at a time, set before the pass runs here. */
let frameSink = null;

/** Sends the frames of the next requests with `watch: true` that run here to `sink(frame)` (null: none). */
/** A watched pass's frames from a helper: at most one per this many ms (but every push given up). */
const FRAME_MS = 0;

export function watch(sink) {
  frameSink = sink;
}

/**
 * Runs one request here: { sheets, placements: [{ part, sheet, x, y, angle, flip }], unplaced, rounds }. With
 * `watch: true` and a sink (`watch`), also frames of it working: { sheet, stage, part, placements } (engine-sparrow's Frame).
 */
export function solve(req) {
  if (!ready()) throw new Error("nest-pack: the sparrow engine can't run here");
  if (req.watch && frameSink) {
    const sink = frameSink;
    return JSON.parse(solve_json_watch(JSON.stringify(req), (text) => sink(JSON.parse(text))));
  }
  return JSON.parse(solve_json(JSON.stringify(req)));
}

/** The engine's answer as a layout for Sheet layout; copies are numbered in the order they were placed. */
export function toLayout(data, answer) {
  const copies = new Map();
  const placements = answer.placements.map((q) => {
    const part = data.parts[q.part];
    const copy = copies.get(part.id) || 0;
    copies.set(part.id, copy + 1);
    const placement = { id: part.id, copy, sheet: q.sheet, x: q.x, y: q.y, angle: q.angle };
    if (q.flip) placement.flip = true;
    placement.check = part.check;
    return placement;
  });
  // (without the no-go zones: they are the export's, and their outlines can be long)
  const { keepOut: _zones, ...settings } = data.settings;
  return { settings, placements };
}

/** Lower is better: fewer sheets, then less of the last sheet's width used (a bigger offcut), then fewer left out. */
function score(data, layout, placed, sheets) {
  const missing = data.parts.reduce((n, p) => n + p.copies, 0) - layout.placements.length;
  const use = lastSheetUse(data, placed);
  return [missing, sheets, use ? use.used : 1, use ? use.covered : 1];
}
function better(a, b) {
  for (let i = 0; i < a.length; i++) if (Math.abs(a[i] - b[i]) > 1e-9) return a[i] < b[i];
  return false;
}

/**
 * Packs until `quietMs` passes without a better layout, `maxTries` passes are done, or `shouldStop()` says so; the same interface as packer.js's
 * pack. run(task, payload) sends a pass to a helper worker ("solve"); `helpers` says how many there are, to keep each
 * busy. Passes are taken in order, so a seed gives the same layouts at the same try counts.
 */
export async function pack(data, options = {}) {
  if (!options.fillHoles) return packAll(data, options);
  // Parts in holes: the holes are filled first (the engine's fill), each filled part is packed as one, and every
  // layout is given back for the export as it is, the contents placed with their hosts and checked once more.
  if (!ready()) throw new Error("nest-pack: the sparrow engine can't run here");
  const { onBest = () => {}, onFrame, onProgress = () => {}, shouldStop = () => false } = options;
  let best = null;           // the best so far, of either job: { score, layout, sheets }
  const offer = (b, layout, tooBig) => {
    const check = checkLayout(data, layout);
    if (check.problems.length) return console.warn("nest-pack: a layout with parts in holes failed the check");
    const s = score(data, layout, check.placed, b.sheets);
    if (best && !better(s, best.score)) return;
    best = { score: s, layout, sheets: b.sheets, bound: boundOf(data, check.placed, b.sheets, s) };
    onBest({ ...b, layout, tooBig });
  };
  // The fill first, alone (on a helper, when there are any), then the filled job. Passes of the job as it is alongside
  // the fill took the cores from it and gave only layouts the filled job soon beat: on 160 plates every layout came 3–7 s
  // sooner without them, the first (already the filled job's) about 4 s later.
  const tries = 0, from = 0;
  // Watching: the fill is shown while it works (each part going in, as a layout of the host with its holes' contents)
  // when it is watched from the start.
  const fillFrames = onFrame && (options.watching ? options.watching() : true) ? (f) => onFrame(fillFrame(data, f)) : null;
  const plan = options.run
    ? await options.run("fill", fillFrames ? { ...data, watch: true } : data, fillFrames || undefined)
    : holesPlan(data, fillFrames ? { onFrame: fillFrames } : {});
  if (shouldStop()) return { best: null, tries: 0, tooBig: [], none: false };
  const progress = (p) => onProgress({ ...p, tries: p.tries + tries });
  if (!plan.length) {
    // nothing goes in a hole: the job as it is, on from the passes already done
    const rest = await packAll(data, { ...options, from, bound: () => best?.bound, onProgress: progress, onBest: (b) => offer(b, b.layout, b.tooBig) });
    return { ...rest, tries: rest.tries + tries, best: best && { layout: best.layout, sheets: best.sheets } };
  }
  const filled = applyFill(data, plan);
  const host = (id) => id.replace(/#filled\d+$/, "");
  const result = await packAll(filled.data, {
    ...options,
    bound: () => best?.bound,
    onProgress: progress,
    onBest: (b) => offer(b, filled.expand(b.layout), [...new Set(b.tooBig.map(host))]),
    ...(onFrame ? { onFrame: (f) => onFrame({ ...f, pass: f.pass + tries, part: f.part && host(f.part), layout: filled.expand(f.layout) }) } : {}),
  });
  return { ...result, tries: result.tries + tries, tooBig: [...new Set(result.tooBig.map(host))], best: best && { layout: best.layout, sheets: best.sheets } };
}

/** Which parts go in which parts' holes: the engine's fill, as a plan for applyFill ([] when none fit). */
export function holesPlan(data, options = {}) {
  if (!ready()) throw new Error("nest-pack: the sparrow engine can't run here");
  // frames (engine-sparrow's FillFrame) to options.onFrame, or (a helper's task with watch: true) to the sink (`watch`)
  const { onFrame, ...rest } = options;
  const sink = onFrame || (data.watch ? frameSink : null);
  const req = fillRequest(data, { poles: FILL_POLES, smallFirst: true, ...rest });
  const text = sink
    ? fill_json_watch(JSON.stringify({ ...req, frame_ms: FRAME_MS }), (t) => sink(JSON.parse(t)))
    : fill_json(JSON.stringify(req));
  return planOf(data, JSON.parse(text));
}

async function packAll(data, options = {}) {
  const { onBest = () => {}, onProgress = () => {}, quietMs = QUIET, maxTries = Infinity, shouldStop = () => false, onFrame } = options;
  const base = typeof options.seed === "number" ? options.seed >>> 0 : hash(String(options.seed ?? JSON.stringify(data)));
  const run = options.run || ((task, payload) => Promise.resolve(tasks[task](payload)));
  const inFlight = Math.max(1, options.helpers || 0);
  const total = data.parts.reduce((n, p) => n + p.copies, 0);
  if (!total) return { best: null, tries: 0, tooBig: [], none: true };
  const req = request(data, { open: !!options.openHoles });
  const turns = new Map();     // step -> the parts' angles at that step
  const partsAt = (step) => {
    if (!step) return req.parts;
    if (!turns.has(step)) turns.set(step, req.parts.map((p, i) => ({ ...p, angles: anglesFor(data.parts[i], step) })));
    return turns.get(step);
  };
  let best = null, tries = 0, rejected = 0, last = Date.now(), tooBig = [];
  // Each pass is told the best so far (this run's, or the caller's: options.bound()), and stops once it can't beat it.
  const grownBy = options.openHoles ? data.settings.distance / 2 : 0;
  const boundNow = () => (options.noBound ? null : tighter(best?.bound, options.bound?.()));
  let cut = 0;
  // quick: every pass as light as the first (a first layout soon, and no long pass left running when this run stops)
  const quick = !!options.quick;
  const queue = [];
  let next = options.from || 0;      // (the first pass: on from passes another run did)
  // Watching (onFrame): frames as layouts (copies numbered as placed), with the part being pushed in (or given up on) by
  // id. With helpers (options.run), one pass at a time is sent to be watched while options.watching() says so (never
  // a run's first pass: it gives the first layout, and frames slow a pass down), and the others pack as they would;
  // with none, every pass runs here, one after the other, all watched.
  const inline = !!onFrame && !options.run;
  const watchingNow = options.watching || (() => true);
  const firstPass = next;
  let watched = false;           // a watched pass is out
  const frames = (pass) => (f) => onFrame({
    pass, sheet: f.sheet, stage: f.stage, part: f.part === null ? null : data.parts[f.part].id,
    layout: toLayout(data, { placements: f.placements }),
  });
  const send = () => {
    const pass = next++;
    const { step, ...options } = passOptions(quick ? 0 : pass);
    const bound = boundNow();
    const payload = { ...req, ...options, parts: partsAt(step), seed: (base + pass * 0x9e3779b9) >>> 0, ...(bound ? { bound } : {}) };
    if (inline) {
      watch(frames(pass));
      // (every frame: a pass takes well under a second, so the host plays them back at its own pace)
      track(Promise.resolve(tasks.solve({ ...payload, watch: true, frame_ms: 0 })));
    } else if (onFrame && pass > firstPass && !watched && watchingNow()) {
      watched = true;
      const answer = run("solve", { ...payload, watch: true, frame_ms: options.frameMs ?? FRAME_MS }, frames(pass));
      answer.then(() => { watched = false; });
      track(answer);
    } else {
      track(run("solve", payload));
    }
    queue[queue.length - 1].stepped = !!step;
  };
  // (a part with no grain may fit only on the slant, as a plate drawn at an angle in its Part Studio: a pass that
  // places nothing says nothing fits only when it tried the 45° steps too, or no part could take them)
  const turnable = data.parts.some((p) => !p.angles);
  // Passes are taken in order, but a new one is sent as soon as any helper is free (not only when the oldest is in),
  // so one slow pass doesn't leave the others idle; a few answers wait at most.
  let running = 0, wake = null;
  const track = (promise) => {
    const entry = { done: false, answer: null };
    running++;
    promise.then((answer) => { entry.done = true; entry.answer = answer; running--; wake?.(); });
    queue.push(entry);
  };
  for (;;) {
    while (running < (inline ? 1 : inFlight) && queue.length < (inline ? 1 : 4 * inFlight) && next < maxTries) send();
    if (!queue[0].done) {
      await new Promise((done) => { wake = done; });
      wake = null;
      continue;
    }
    const { answer, stepped } = queue.shift();
    tries++;
    if (answer.cut) {
      cut++; // it stopped where it could no longer beat the best: nothing to offer
    } else if (!answer.placements.length) {
      // no part fits on a sheet at any angle it may take: as SVGnest's packer says it
      if (stepped || !turnable) return { best: null, tries, tooBig: [...new Set(answer.unplaced.map((i) => data.parts[i].id))], none: true };
    }
    const layout = toLayout(data, answer);
    const check = checkLayout(data, layout);
    if (!answer.cut && !answer.placements.length) {
      // (nothing placed yet: the 45° passes are still to come)
    } else if (check.problems.length) {
      rejected++;
      console.warn("nest-pack: a sparrow layout failed the check", check.problems);
    } else {
      const s = score(data, layout, check.placed, answer.sheets);
      if (!best || better(s, best.score)) {
        // (with every sheet there is used, a copy left over may only have found no room)
        const full = data.settings.maxSheets && answer.sheets >= data.settings.maxSheets;
        tooBig = full ? [] : [...new Set(answer.unplaced.map((i) => data.parts[i].id))];
        best = { score: s, layout, sheets: answer.sheets, bound: boundOf(data, check.placed, answer.sheets, s, grownBy) };
        last = Date.now();
        onBest({ layout, sheets: answer.sheets, tries, tooBig, engine: "sparrow" });
      }
    }
    onProgress({ tries, rejected, cut });
    if (Date.now() - last > quietMs || tries >= maxTries || shouldStop()) return { best, tries, tooBig, none: false, sent: next };
  }
}

/**
 * A layout's bound for the engine: { sheets, right }, how far right its last sheet reaches (mm, sheet coordinates) as
 * the request's outlines reach (grownBy more than the parts', plus 1 mm to spare). null when parts are missing.
 */
export function boundOf(data, placed, sheets, s, grownBy = 0) {
  if (s[0] > 0) return null;
  const use = lastSheetUse(data, placed);
  if (!use) return null;
  const { width, margin } = data.settings.sheet;
  return { sheets, right: margin + use.used * (width - 2 * margin) + grownBy + 1 };
}
const tighter = (a, b) => (!a ? b || null : !b ? a : a.sheets !== b.sheets ? (a.sheets < b.sheets ? a : b) : a.right <= b.right ? a : b);

function hash(text) {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return h >>> 0;
}

export const tasks = { solve };
