// node test/api-doc-page.js : the whole page in API.md's quick start, in headless Chromium: paste an export, Nest, Stop, and the
// layout it shows passes the check. Needs chromium-browser.
import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import { checkLayout, parseExport } from "../src/index.js";
import { exportOf, lPart, rationalDisc, wavePart } from "./parts.js";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const page = /```html\n([\s\S]*?)```/.exec(fs.readFileSync(path.join(root, "API.md"), "utf8"))[1];
const text = JSON.stringify(exportOf([wavePart(), rationalDisc(), lPart()]));
const server = http.createServer((req, res) => {
  const name = new URL(req.url, "http://x").pathname, file = path.join(root, decodeURIComponent(name));
  if (name === "/") { res.writeHead(200, { "content-type": "text/html" }); res.end(page); return; }
  if (!file.startsWith(path.join(root, "src")) || !fs.existsSync(file)) { res.writeHead(404); res.end(); return; }
  res.writeHead(200, { "content-type": "text/javascript" });
  fs.createReadStream(file).pipe(res);
});
await new Promise((r) => server.listen(0, "127.0.0.1", r));
const { port } = server.address();
const profile = fs.mkdtempSync(path.join(os.tmpdir(), "nest-pack-"));
const browser = spawn("chromium-browser", ["--headless=new", `--remote-debugging-port=${port + 1}`, `--user-data-dir=${profile}`, "--no-first-run",
  "--disable-gpu", `http://127.0.0.1:${port}/`], { stdio: "ignore" });
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
let ok = false;
try {
  let tab;
  for (let i = 0; i < 100 && !tab; i++) {
    try { tab = (await (await fetch(`http://127.0.0.1:${port + 1}/json`)).json()).find((p) => p.type === "page"); } catch { /* not up yet */ }
    if (!tab) await wait(200);
  }
  const ws = new WebSocket(tab.webSocketDebuggerUrl);
  await new Promise((r) => ws.addEventListener("open", r));
  let n = 0;
  const js = (expression) => new Promise((resolve) => {
    const id = ++n;
    const on = (e) => { const m = JSON.parse(e.data); if (m.id === id) { ws.removeEventListener("message", on); resolve(m.result.result.value); } };
    ws.addEventListener("message", on);
    ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression, returnByValue: true } }));
  });
  const $ = (id) => `document.getElementById("${id}")`;
  while (!(await js(`!!${$("nest")}?.onclick`))) await wait(100);
  await js(`${$("export")}.value = "not an export"; ${$("nest")}.click()`);
  const refused = await js(`${$("state")}.textContent`);
  await js(`${$("export")}.value = ${JSON.stringify(text)}; ${$("nest")}.click()`);
  for (let i = 0; i < 300 && !(await js(`${$("layout")}.value`)); i++) await wait(200);
  await js(`${$("stop")}.click()`);
  await wait(300);
  const layout = JSON.parse(await js(`${$("layout")}.value`)), state = await js(`${$("state")}.textContent`);
  const drawn = await js(`document.querySelectorAll("#view .part").length`);
  const { data } = parseExport(text), { problems, placed } = checkLayout(data, layout);
  console.log({ refused, state, drawn, problems });
  ok = /export/.test(refused) && !problems.length && placed.length > 0 && drawn === placed.length && state.startsWith(`${placed.length} parts on `);
  ws.close();
} finally {
  const gone = new Promise((r) => browser.on("exit", r));
  browser.kill();
  await gone;
  server.close();
  fs.rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
}
console.log(ok ? "ok" : "FAILED");
process.exit(ok ? 0 : 1);
