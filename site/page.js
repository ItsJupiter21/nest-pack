// The nest-pack page: paste the export from Nest's External tab (or open its Link), nest it with nest-pack (../src/,
// the same files as the package), show the best layout so far.
import { parseExport, startNesting, canWatch, checkLayout, lastSheetUse, svg, partLoops, place, box, gap } from "../src/index.js";
import { zonesOn } from "../src/zones.js";
import { ClipperLib } from "../src/vendor/clipper.js";

const $ = (id) => document.getElementById(id);

// #nest=<export> (the Link box in Nest's External tab) fills in the export and starts nesting. The address then goes
// back to the plain page, so a reload or a bookmark does not carry the parts. #demo loads the demo, and stays; #watch
// loads it with Watch it work open; #texas loads Long Islands in Texas, also with it open.
function fromHash() {
  const hash = location.hash;
  if (hash === "#demo") { loadDemo(); return; }
  if (hash === "#watch") { $("nestlive").open = true; loadDemo(); return; }
  if (hash === "#texas") { loadTexas(); return; }
  if (!hash.startsWith("#nest=")) return;
  history.replaceState(null, "", location.pathname + location.search);
  let text = hash.slice("#nest=".length);
  try {
    text = decodeURIComponent(text);
  } catch {
    // Not encoded right: parseExport() below says what is wrong with it.
  }
  $("nestin").value = text;
  start();
}
addEventListener("hashchange", fromHash);

// ---------------------------------------------------------------- nesting

let nesting = null;                   // nest-pack's { done, stop() } while it runs
let data = null;
let started = 0;
let timer = null;
let tries = 0;
let best = null;
let ended = "";

function plural(n, word, many = `${word}s`) { return `${n} ${n === 1 ? word : many}`; }

function stopNesting() {
  if (nesting) nesting.stop();
  nesting = null;
  clearInterval(timer);
  liveOn = false;
  liveQueue = [];
  latest = null;
}

// ---------------------------------------------------------------- watch it work

// The engine sends every step, far faster than the eye. Slowed down: they are played back at a pace that can be
// followed, behind the packing itself; a try is played to its end, the next one played is the newest try already
// finished (one where parts are pushed in, when there is one), so the tries in between are skipped. Live: the newest
// step is drawn at each screen refresh, the ones in between are never seen. The pace can be changed while it runs.
let liveQueue = [];
let latest = null;
let drawQueued = false;
let livePlaying = false;
let liveOn = false;
let playingPass = -1;
/** ms each kind of step stays on screen. */
const STEP_MS = { place: 45, push: 170, press: 60, "gave up": 1200, fill: 70, full: 250 };

/** The no-go zones of a sheet as { outline, holes }, the same objects each time (what is worked out for them is kept). */
const zoneItems = new WeakMap();
function zonesAt(sheet) {
  return zonesOn(data, sheet).map((z) => {
    if (!zoneItems.has(z)) zoneItems.set(z, { ...partLoops(z, "coarse") });
    return zoneItems.get(z);
  });
}

/** Where two placed copies (or a copy and a no-go zone) clash: each grown by half the spacing, where they overlap (polygons, mm). */
function clash(a, b, d) {
  const S = 1000; // (Clipper works in integers: µm)
  const region = (it) => {
    if (it.region) return it.region;       // (a zone's is kept: it doesn't move)
    const rings = [it.outline, ...it.holes].map((r, i) => {
      const path = r.map((q) => ({ X: Math.round(q.x * S), Y: Math.round(q.y * S) }));
      // (outline one way round, holes the other, as the offset reads them)
      if (ClipperLib.Clipper.Orientation(path) !== (i === 0)) path.reverse();
      return path;
    });
    const offset = new ClipperLib.ClipperOffset(2, 0.25 * S);
    offset.AddPaths(rings, ClipperLib.JoinType.jtRound, ClipperLib.EndType.etClosedPolygon);
    const out = new ClipperLib.Paths();
    offset.Execute(out, (d / 2) * S);
    return out;
  };
  if (!b.box) b.region = region(b);
  const c = new ClipperLib.Clipper();
  c.AddPaths(region(a), ClipperLib.PolyType.ptSubject, true);
  c.AddPaths(region(b), ClipperLib.PolyType.ptClip, true);
  const out = new ClipperLib.Paths();
  c.Execute(ClipperLib.ClipType.ctIntersection, out, ClipperLib.PolyFillType.pftNonZero, ClipperLib.PolyFillType.pftNonZero);
  return out.map((p) => p.map((q) => ({ x: q.X / S, y: q.Y / S })));
}

/**
 * A frame's copies on its sheet, placed, each with mark "hot" when it overlaps another or a no-go zone (or is too close to it); and
 * where they clash (`items.clash`, polygons).
 */
function framePlaced(frame) {
  const d = data.settings.distance;
  const byId = new Map(data.parts.map((p) => [p.id, p]));
  const items = frame.layout.placements.filter((p) => p.sheet === frame.sheet).map((pl) => {
    const part = byId.get(pl.id);
    const loops = partLoops(part, "coarse");
    const flip = !!pl.flip;
    const outline = place(loops.outline, pl.angle, pl.x, pl.y, flip, part.w);
    return {
      id: pl.id, copy: pl.copy, sheet: 0, angle: pl.angle, flip, outline,
      holes: loops.holes.map((h) => place(h, pl.angle, pl.x, pl.y, flip, part.w)), box: box(outline),
    };
  });
  // (the fill only puts parts where they are clear: and its contents lie inside their host's outline)
  const clashes = [];
  if (frame.stage === "fill" || frame.stage === "full") { items.clash = clashes; return items; }
  const zones = zonesAt(frame.sheet);
  for (let i = 0; i < items.length; i++) {
    for (let j = i + 1; j < items.length; j++) {
      const a = items[i].box, b = items[j].box;
      if (a.x0 > b.x1 + d || b.x0 > a.x1 + d || a.y0 > b.y1 + d || b.y0 > a.y1 + d) continue;
      if (gap(items[i], items[j], d) < d - 0.05) {
        items[i].mark = items[j].mark = "hot";
        clashes.push(...clash(items[i], items[j], d));
      }
    }
    for (const zone of zones) {
      if (gap(items[i], zone, d) < d - 0.05) {
        items[i].mark = "hot";
        clashes.push(...clash(items[i], zone, d));
      }
    }
  }
  items.clash = clashes;
  return items;
}

function drawLive(frame) {
  const items = framePlaced(frame);
  // (where parts clash, in red over them: svg's frame, y up, the sheet 34 mm below its name as in draw.js)
  const H = data.settings.sheet.height;
  const ring = (r) => "M" + r.map((q) => `${+q.x.toFixed(1)} ${+(34 + H - q.y).toFixed(1)}`).join("L") + "Z";
  const marks = items.clash.length ? `<path class="clash" fill-rule="nonzero" d="${items.clash.map(ring).join("")}"/>` : "";
  $("nestliveview").innerHTML = svg(data, items, 1, frame.sheet).replace(">Sheet 1<", `>Sheet ${frame.sheet + 1}<`).replace(/<\/svg>$/, `${marks}</svg>`);
  // (one short line of about the same length whatever happens, so the page doesn't jump: the part's name and the
  // overlaps are in the picture)
  const line = $("nestlivestate");
  line.classList.add("ticker");
  line.classList.toggle("stuck", frame.stage === "gave up");
  if (frame.stage === "fill" || frame.stage === "full") {
    line.textContent = `Filling holes · ${frame.host} · ${frame.inside} in` + (frame.stage === "full" ? ` · no room left for ${frame.part}` : "");
    return;
  }
  line.textContent = `Try ${frame.pass + 1} · sheet ${frame.sheet + 1} · ` + (
    frame.stage === "gave up" ? "a part got stuck, kept for later" :
    frame.stage === "place" ? "placing the parts" :
    frame.stage === "push" ? "pushing a part in" :
    "pressing to the left");
}

/** The next frame to show: the rest of the try being played, then the newest finished try (see above). */
function nextLiveFrame() {
  if (liveQueue.length && liveQueue[0].pass !== playingPass) {
    const newest = liveQueue[liveQueue.length - 1].pass;
    const done = liveQueue.filter((f) => f.pass < newest);
    const pushing = done.filter((f) => f.stage === "push" || f.stage === "gave up");
    const pick = (pushing.length ? pushing : done).reduce((p, f) => Math.max(p, f.pass), -1);
    playingPass = pick >= 0 ? pick : newest;
    liveQueue = liveQueue.filter((f) => f.pass >= playingPass);
  }
  return liveQueue.shift();
}

function playLive() {
  if (!liveOn || !liveQueue.length) { livePlaying = false; return; }
  livePlaying = true;
  const frame = nextLiveFrame();
  drawLive(frame);
  setTimeout(playLive, STEP_MS[frame.stage] ?? 100);
}

function drawLatest() {
  drawQueued = false;
  if (liveOn && latest) drawLive(latest);
}

function onFrame(frame) {
  if (!$("nestlive").open) return;     // (closed: the watched pass still running is not drawn)
  if ($("nestpace").value === "live") {
    latest = frame;
    liveQueue = [];
    playingPass = -1;
    if (!drawQueued) { drawQueued = true; requestAnimationFrame(drawLatest); }
    return;
  }
  liveQueue.push(frame);
  if (!livePlaying) playLive();
}

function showState() {
  const seconds = Math.floor((performance.now() - started) / 1000);
  const total = data.parts.reduce((n, p) => n + p.copies, 0);
  let head;
  if (!best) head = ended ? "No layout found" : "Nesting...";
  else {
    const placed = best.layout.placements.length;
    head = `${placed === total ? "All" : `${placed} of`} ${plural(total, "part")} on ${plural(best.sheets, "sheet")}`;
  }
  $("nesthead").textContent = head;
  const use = best && best.use ?
    `${Math.round(best.use.efficiency * 100)}% packed, ${Math.round(best.use.free)} mm free on the ${best.sheets === 1 ? "sheet" : "last sheet"}. ` : "";
  $("neststate").textContent = use + `${plural(tries, "try", "tries")} in ${seconds} s. ` +
    (ended || "Press Stop when result is adequate.");
  $("nestcard").classList.toggle("finished", !!ended);
  $("neststop").hidden = !!ended;
}

function showBest() {
  const check = checkLayout(data, best.layout);
  best.use = lastSheetUse(data, check.placed);
  $("nestview").innerHTML = svg(data, check.placed, best.sheets);
  // nest-pack's layout carries the settings it was made for, so Nest can tell one made for another sheet or distance.
  const text = JSON.stringify(best.layout);
  $("nestout").value = check.problems.length ? "" : text;
  $("nestcopy").disabled = !!check.problems.length;
  $("nestcopied").textContent = "";
  const list = $("nestmissing");
  list.replaceChildren();
  const tooBig = new Set(best.tooBig || []);
  for (const m of check.missing) {
    const li = document.createElement("li");
    li.textContent = `${plural(m.count, "copy", "copies")} of "${m.id}" ` +
      (tooBig.has(m.id) ? "cannot fit on the sheet at any allowed angle." : "did not fit.") +
      " Onshape parks it left of the sheets.";
    list.append(li);
  }
  for (const p of check.problems) {               // never expected: nest-pack only passes on layouts that pass
    const li = document.createElement("li");
    li.textContent = p;
    list.append(li);
  }
  list.hidden = !list.children.length;
}

// Nest's Exported parts box (and so its Link) holds at most this many characters: a longer export comes out cut off.
const BOX = 100000;
// The start of an export that does not read as JSON: it was cut off (or only part of it was copied).
function cutOff(text) {
  if (!text.startsWith('{"format"')) return false;
  try { JSON.parse(text); return false; } catch { return true; }
}
function cutOffMessage(text) {
  const size = text.length.toLocaleString("en-US");
  return text.length >= BOX - 1000
    ? `This export is cut off at ${size} characters: Nest's box holds at most ${BOX.toLocaleString("en-US")}. ` +
      "Nest fewer parts at a time (two Nest features, for example), and export each."
    : `This export is cut off after ${size} characters. Copy all of the Exported parts box (Ctrl+A, Ctrl+C) and paste it again.`;
}

function start() {
  stopNesting();
  $("nestproblem").hidden = true;
  const text = $("nestin").value.trim();
  const parsed = parseExport(text);
  if (parsed.error && cutOff(text)) parsed.error = cutOffMessage(text);
  if (!parsed.error && !canWatch() && (parsed.data.settings.keepOut?.length || parsed.data.settings.maxSheets)) {
    parsed.error = "No-go zones and a limit on the sheets need WebAssembly, which is off in this browser.";
  }
  if (parsed.error) {
    $("nestcard").hidden = true;
    $("nestproblem").textContent = parsed.error;
    $("nestproblem").hidden = false;
    return;
  }
  data = parsed.data;
  best = null;
  tries = 0;
  ended = "";
  started = performance.now();
  $("nestview").innerHTML = svg(data, [], 1);
  $("nestout").value = "";
  $("nestcopy").disabled = true;
  $("nestmissing").hidden = true;
  $("nestcard").hidden = false;
  // Watch it work: a section, closed at first. Frames come from one helper's passes only while it is open (the others
  // pack as they would), so it can be opened and closed as it runs.
  const can = canWatch();
  $("nestlive").hidden = false;
  $("nestliveview").hidden = !can;
  $("nestpace").hidden = !can;
  $("nestliveview").innerHTML = "";
  $("nestlivestate").textContent = can ? "Starting..."
    : "Watching needs WebAssembly, which is off in this browser: it packs without it (SVGnest's method, slower), unwatched.";
  liveOn = can;
  liveQueue = [];
  latest = null;
  playingPass = -1;
  $("nestlivestate").classList.remove("ticker");
  showState();
  timer = setInterval(showState, 100);
  // The seed is the text as pasted, spaces and all: the same text runs the same tries, and a space anywhere runs others.
  const run = startNesting(data, {
    seed: $("nestin").value,
    partsInHoles: $("nestholes").checked,
    onBest: (b) => { best = b; tries = b.tries; showBest(); showState(); },
    onProgress: (p) => { tries = p.tries; },
    ...(can ? { onFrame, watching: $("nestlive").open } : {}),
  });
  nesting = run;
  run.done.then((result) => {
    if (nesting !== run || result.stopped) return;       // a newer run, or Stop (which says so itself)
    ended = result.none ? "No part fits on the sheet." : "No better layout in the last minute, so it stopped.";
    if (result.none) best = null;
    nesting = null;
    clearInterval(timer);
    showState();
  }, () => {
    if (nesting !== run) return;
    ended = "The browser could not run the nesting.";
    nesting = null;
    $("nestlive").hidden = true;
    clearInterval(timer);
    showState();
  });
  $("nestcard").scrollIntoView({ block: "nearest" });
}

$("nestgo").addEventListener("click", start);
// The demo: a robot's plates, as Nest exports them. (Or another export in site/.)
async function loadDemo(file = "demo.json") {
  try {
    const response = await fetch(new URL(file, import.meta.url));
    if (!response.ok) throw new Error(response.statusText);
    $("nestin").value = (await response.text()).trim();
  } catch {
    $("nestproblem").textContent = "The demo could not be loaded.";
    $("nestproblem").hidden = false;
    return;
  }
  start();
}
$("nestdemo").addEventListener("click", () => loadDemo());
// How many Long Islands fit in Texas: one sheet, everything outside Texas a no-go zone, 1 mm = 1 km. 160 of them have
// Texas's area. Outlines: US Census Bureau cartographic boundaries (1:500,000, 2023), drawn equal-area.
function loadTexas() {
  $("nestlive").open = true;
  loadDemo("demo-texas.json");
}
$("nesttexas").addEventListener("click", loadTexas);
// Watch it work, opened or closed: frames from the next pass on, or none.
function watchToggled() {
  const open = $("nestlive").open;
  if (nesting) nesting.watch(open);
  if (!open) { liveQueue = []; latest = null; playingPass = -1; }
}
$("nestlive").addEventListener("toggle", watchToggled);
watchToggled();
$("neststop").addEventListener("click", () => {
  stopNesting();
  ended = "Stopped.";
  showState();
});
$("nestcopy").addEventListener("click", async () => {
  try {
    await navigator.clipboard.writeText($("nestout").value);
    $("nestcopied").textContent = "Copied. Paste it into Layout in Nest's External tab.";
  } catch {
    // (no clipboard API: a page not on https, such as a preview on the local network) the text selected and copied
    // the older way, which still works there; else it stays selected to copy by hand
    const out = $("nestout");
    out.focus();
    out.select();
    out.setSelectionRange(0, out.value.length);
    let copied = false;
    try { copied = document.execCommand("copy"); } catch { copied = false; }
    $("nestcopied").textContent = copied ? "Copied. Paste it into Layout in Nest's External tab." : "Selected: copy it with Ctrl+C (or hold it and Copy).";
  }
});

fromHash();
