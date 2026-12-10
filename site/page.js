// The nest-pack page: paste the export from Nest's External tab (or open its Link), nest it with nest-pack (../src/,
// the same files as the package), show the best layout so far.
import { parseExport, startNesting, checkLayout, lastSheetUse, svg } from "../src/index.js";

const $ = (id) => document.getElementById(id);

// #nest=<export> (the Link box in Nest's External tab) fills in the export and starts nesting. The address then goes
// back to the plain page, so a reload or a bookmark does not carry the parts. #demo loads the demo, and stays.
function fromHash() {
  const hash = location.hash;
  if (hash === "#demo") { loadDemo(); return; }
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
  showState();
  timer = setInterval(showState, 100);
  // The seed is the text as pasted, spaces and all: the same text runs the same tries, and a space anywhere runs others.
  const run = startNesting(data, {
    seed: $("nestin").value,
    onBest: (b) => { best = b; tries = b.tries; showBest(); showState(); },
    onProgress: (p) => { tries = p.tries; },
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
    clearInterval(timer);
    showState();
  });
  $("nestcard").scrollIntoView({ block: "nearest" });
}

$("nestgo").addEventListener("click", start);
// The demo: a robot's plates, as Nest exports them.
async function loadDemo() {
  try {
    const response = await fetch(new URL("demo.json", import.meta.url));
    if (!response.ok) throw new Error(response.statusText);
    $("nestin").value = (await response.text()).trim();
  } catch {
    $("nestproblem").textContent = "The demo could not be loaded.";
    $("nestproblem").hidden = false;
    return;
  }
  start();
}
$("nestdemo").addEventListener("click", loadDemo);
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
    $("nestout").select();
    $("nestcopied").textContent = "Press Ctrl+C to copy it.";
  }
});

fromHash();
