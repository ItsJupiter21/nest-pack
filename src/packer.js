// Packs the parts of a Sheet layout export with SVGnest's method: no-fit polygons and a genetic algorithm. Runs
// anywhere (a worker, or Node for the tests); the no-fit polygons can be worked out elsewhere (helper workers).
//
// Everything is in the export's frame: millimetres, y up, angles counterclockwise about the part's own (0, 0). SVGnest
// turns a part about (0, 0) and then moves it, which is the layout's rule too, so its positions are the answer as they
// are. A part turned over is a shape of its own: its outline mirrored about x = w / 2. Every result is checked with
// checkLayout before it is passed on.

import { GeometryUtil } from "./vendor/geometryutil.js";
import { PlacementWorker, rotatePolygon } from "./vendor/placementworker.js";
import { allowedAngles, COARSE, partLoops } from "./format.js";
import { grow, outerNfp, SCALE } from "./shapes.js";
import { checkLayout } from "./check.js";

const EXTRA = 0.005;                  // mm more than half the distance, for rounding positions to 0.001 mm
export const QUIET = 60000;           // ms without a better layout before it stops by itself
// mm: how far the outlines may lie outside the parts. The search runs at the first; when it stops by itself, its best
// order is placed again at the others in turn. Every one holds the whole part, so every layout is valid.
export const LEVELS = [2, 0.5];
// How much the width the parts reach to on the earlier sheets counts against the last sheet's (1: SVGnest's score). The
// earlier sheets are used whole; what is left over is a strip on the last sheet, so that one counts most.
export const EARLIER_SHEETS = 0.1;

const norm = (a) => ((a % 360) + 360) % 360;
const round3 = (v) => +v.toFixed(3);

// The search's random numbers come from a seed, so the same seed runs the same tries in the same order. The default
// seed is the parts and settings themselves: the same export always runs the same way.
function hash(text) {
  let h = 2166136261;                                   // FNV-1a, 32 bits
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return h >>> 0;
}
export function seededRandom(seed) {
  let a = typeof seed === "number" ? seed >>> 0 : hash(String(seed));
  return () => {                                        // mulberry32
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/**
 * Packs until `quietMs` passes without a better layout, `maxTries` tries are done, or `shouldStop()` says so.
 * onBest({ layout, sheets, tries, tooBig, tolerance }) gets every better layout (tolerance: the level it was placed at) that passes the check; the layout is
 * { settings, placements } as Sheet layout reads it. onProgress({ tries, rejected }) after every try.
 * nfp(A, B, level) works out a no-fit polygon (default: here, at once); level 0 is the search's. levels: tolerances, see LEVELS. Gives { best, tries,
 * tooBig, none }. seed (number or text; default: the export data) fixes the order of tries: the same seed and data give
 * the same layouts at the same try counts. Only when it stops (quietMs, shouldStop) depends on time.
 */
export async function pack(data, options = {}) {
  const { onBest = () => {}, onProgress = () => {}, quietMs = QUIET, maxTries = Infinity, shouldStop = () => false } = options;
  const levels = options.levels ?? (options.tolerance !== undefined ? [options.tolerance] : LEVELS);
  const random = seededRandom(options.seed ?? JSON.stringify(data));
  const work = options.nfp || (options.run ? (A, B) => options.run("nfp", { A, B }) : (A, B) => Promise.resolve(outerNfp(A, B)));
  const config = { clipperScale: SCALE, populationSize: 10, mutationRate: 10, rotations: 4, earlierSheets: options.earlierSheets ?? EARLIER_SHEETS };
  const sh = data.settings.sheet, half = data.settings.distance / 2;
  // Parts grow by half the distance, so the sheet's usable area grows by that much too: then the real outline ends
  // exactly `margin` (plus EXTRA) from the sheet edge.
  const x0 = sh.margin - half, y0 = sh.margin - half, x1 = sh.width - sh.margin + half, y1 = sh.height - sh.margin + half;
  const bin = [{ x: x0, y: y0 }, { x: x1, y: y0 }, { x: x1, y: y1 }, { x: x0, y: y1 }];
  if (GeometryUtil.polygonArea(bin) > 0) bin.reverse();
  bin.id = -1;
  const binBox = GeometryUtil.getPolygonBounds(bin);

  // sources: one per part and side up, with its grown outline at each level (polys). poses: per part, the
  // {source, angle} it may take; whether it fits the sheet is judged at the search's level.
  const sources = [];
  const poses = [];
  const tooBig = [];
  data.parts.forEach((part, index) => {
    const sides = part.up === "any" ? [false, true] : [false];
    const list = [];
    for (const flip of sides) {
      const polys = levels.map((tol) => {
        const outline = partLoops(part, tol).outline;
        const points = flip ? outline.map((p) => ({ x: part.w - p.x, y: p.y })).reverse() : outline.map((p) => ({ x: p.x, y: p.y }));
        return grow(points, half + EXTRA);
      });
      const s = sources.length;
      sources.push({ part, index, flip, polys });
      for (const angle of allowedAngles(part)) {
        const b = GeometryUtil.getPolygonBounds(rotatePolygon(polys[0], angle));
        if (b.width < binBox.width && b.height < binBox.height) list.push({ s, angle });
      }
    }
    if (!list.length && part.copies) tooBig.push(part.id);
    poses.push(list);
  });

  // ------------------------------------------------------------- no-fit polygons
  // Turning both parts turns their no-fit polygon with them, so only pairs with the first part at 0 degrees are worked
  // out, all at once.
  // One cache per level: the placer reads `cache` by key, so a level's keys must not meet another's.
  const caches = levels.map(() => ({ cache: {}, upright: new Map() }));
  const uprightKey = (a, b, turn) => `${a} ${b} ${turn}`;
  async function need(keys, level) {
    const { cache, upright } = caches[level];
    const missing = new Map();
    for (const key of keys) {
      const text = JSON.stringify(key);
      if (text in cache) continue;
      if (key.inside) {
        const nfp = GeometryUtil.noFitPolygonRectangle(bin, rotatePolygon(sources[key.B].polys[level], key.Brotation));
        if (nfp) for (const n of nfp) if (GeometryUtil.polygonArea(n) > 0) n.reverse();
        cache[text] = nfp && nfp.length ? nfp : null;
        continue;
      }
      const turn = norm(key.Brotation - key.Arotation);
      const u = uprightKey(key.A, key.B, turn);
      if (!upright.has(u) && !missing.has(u)) {
        missing.set(u, work(sources[key.A].polys[level], rotatePolygon(sources[key.B].polys[level], turn), level)
          .then((nfp) => upright.set(u, nfp)));
      }
    }
    await Promise.all(missing.values());
    for (const key of keys) {
      const text = JSON.stringify(key);
      if (text in cache || key.inside) continue;
      const nfp = upright.get(uprightKey(key.A, key.B, norm(key.Brotation - key.Arotation)));
      cache[text] = nfp ? nfp.map((n) => rotatePolygon(n, key.Arotation)) : null;
    }
  }

  // ------------------------------------------------------------- the genetic algorithm (from SVGnest's svgnest.js)
  // Copies of a part are separate items with their own uid. A gene's pose says which side is up and the angle.

  const randomPose = (item) => {
    const list = poses[item.part];
    return list[Math.floor(random() * list.length)];
  };
  function mutate(one) {
    const clone = { placement: one.placement.slice(), pose: one.pose.slice() };
    for (let i = 0; i < clone.placement.length; i++) {
      if (random() < 0.01 * config.mutationRate && i + 1 < clone.placement.length) {
        [clone.placement[i], clone.placement[i + 1]] = [clone.placement[i + 1], clone.placement[i]];
        [clone.pose[i], clone.pose[i + 1]] = [clone.pose[i + 1], clone.pose[i]];
      }
      if (random() < 0.01 * config.mutationRate) clone.pose[i] = randomPose(clone.placement[i]);
    }
    return clone;
  }
  function mate(male, female) {
    const cut = Math.round(Math.min(Math.max(random(), 0.1), 0.9) * (male.placement.length - 1));
    const child = (a, b) => {
      const gene = a.placement.slice(0, cut), pose = a.pose.slice(0, cut);
      const have = new Set(gene.map((g) => g.uid));
      b.placement.forEach((g, i) => { if (!have.has(g.uid)) { gene.push(g); pose.push(b.pose[i]); } });
      return { placement: gene, pose };
    };
    return [child(male, female), child(female, male)];
  }
  function pick(population, exclude) {
    const pop = population.filter((p) => p !== exclude);
    const rand = random();
    const weight = 1 / pop.length;
    let lower = 0, upper = weight;
    for (let i = 0; i < pop.length; i++) {
      if (rand > lower && rand < upper) return pop[i];
      lower = upper;
      upper += 2 * weight * ((pop.length - i) / pop.length);
    }
    return pop[0];
  }
  function generation(population) {
    population.sort((a, b) => a.fitness - b.fitness);
    const next = [population[0]];
    while (next.length < population.length) {
      const male = pick(population);
      const children = mate(male, pick(population, male));
      next.push(mutate(children[0]));
      if (next.length < population.length) next.push(mutate(children[1]));
    }
    return next;
  }

  async function evaluate(one, level) {
    const list = one.placement;
    const keys = [];
    for (let i = 0; i < list.length; i++) {
      keys.push({ A: -1, B: one.pose[i].s, inside: true, Arotation: 0, Brotation: one.pose[i].angle });
      for (let j = 0; j < i; j++) {
        keys.push({ A: one.pose[j].s, B: one.pose[i].s, inside: false, Arotation: one.pose[j].angle, Brotation: one.pose[i].angle });
      }
    }
    await need(keys, level);
    const paths = list.map((item, i) => {
      const p = sources[one.pose[i].s].polys[level].slice();
      p.id = one.pose[i].s;
      p.source = item.uid;
      p.rotation = one.pose[i].angle;
      return p;
    });
    const placer = new PlacementWorker(bin, paths, paths.map((p) => p.id), one.pose.map((p) => p.angle), config, caches[level].cache);
    return placer.placePaths(paths);
  }

  // SVGnest's answer as a layout for Sheet layout. Copies are alike, so they are numbered in the order they were placed.
  function layout(result) {
    const copies = new Map();
    const placements = [];
    result.placements.forEach((sheet, s) => {
      for (const p of sheet) {
        const { part, flip } = sources[p.id];
        const copy = copies.get(part.id) || 0;
        copies.set(part.id, copy + 1);
        const placement = { id: part.id, copy, sheet: s, x: round3(p.x), y: round3(p.y), angle: p.rotation };
        if (flip) placement.flip = true;
        placement.check = part.check;
        placements.push(placement);
      }
    });
    return { settings: data.settings, placements };
  }

  // ------------------------------------------------------------- run

  const items = [];
  data.parts.forEach((part, index) => {
    if (!poses[index].length) return;
    for (let c = 0; c < part.copies; c++) items.push({ part: index, uid: items.length });
  });
  if (!items.length) return { best: null, tries: 0, tooBig, none: true };
  // The first try: biggest first, as SVGnest does.
  const area = (item) => Math.abs(GeometryUtil.polygonArea(sources[poses[item.part][0].s].polys[0]));
  items.sort((a, b) => area(b) - area(a));
  let population = [{ placement: items, pose: items.map(randomPose) }];
  while (population.length < config.populationSize) population.push(mutate(population[0]));

  let best = null, tries = 0, rejected = 0, last = Date.now(), searchBest = null, searchBestOrder = null;
  // A layout better than the best so far, checked, is passed on. Gives false only when it failed the check.
  function offer(result, level) {
    if (!result || (best && result.fitness >= best.fitness)) return true;
    const out = layout(result);
    const check = checkLayout(data, out);
    if (check.problems.length) {
      // Should not happen. Such a layout is never passed on.
      rejected++;
      console.warn("nest-pack: a layout failed the check", check.problems);
      return false;
    }
    best = { fitness: result.fitness, layout: out, sheets: result.placements.length };
    last = Date.now();
    onBest({ layout: out, sheets: best.sheets, tries, tooBig, tolerance: levels[level] });
    return true;
  }
  for (;;) {
    let one = population.find((p) => p.fitness === undefined);
    if (!one) {
      population = generation(population);
      one = population[1];
    }
    const result = await evaluate(one, 0);
    tries++;
    one.fitness = result ? result.fitness : Infinity;
    // The search compares orders at its own level.
    if (result && (!searchBest || result.fitness < searchBest)) {
      searchBest = result.fitness;
      if (offer(result, 0)) searchBestOrder = one;
      else one.fitness = Infinity;
    }
    onProgress({ tries, rejected });
    if (Date.now() - last > quietMs || tries >= maxTries || shouldStop()) {
      // Stopping by itself: the search's best order is placed again at each finer level, and kept where it is better.
      // Placing parts one by one with finer outlines moves them a little rather than packing them tighter, so this is
      // done once, at the end, and not while the search runs.
      for (let level = 1; level < levels.length && searchBestOrder && !shouldStop(); level++) {
        offer(await evaluate(searchBestOrder, level), level);
      }
      return { best, tries, tooBig, none: false };
    }
  }
}
