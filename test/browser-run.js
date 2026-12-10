// node test/browser-run.js [factory] : runs startNesting in headless Chromium (real module workers and MessagePorts) and checks
// what comes back. Needs chromium-browser.
import http from "node:http";
import fs from "node:fs";
import path from "node:path";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import os from "node:os";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const types = { ".js": "text/javascript", ".html": "text/html", ".json": "application/json" };
const server = http.createServer((req, res) => {
  const file = path.join(root, decodeURIComponent(new URL(req.url, "http://x").pathname));
  if (!file.startsWith(root) || !fs.existsSync(file)) { res.writeHead(404); res.end(); return; }
  res.writeHead(200, { "content-type": types[path.extname(file)] || "application/octet-stream" });
  fs.createReadStream(file).pipe(res);
});
await new Promise((r) => server.listen(0, "127.0.0.1", r));
const port = server.address().port, debug = port + 1;
const profile = fs.mkdtempSync(path.join(os.tmpdir(), "nest-pack-"));
const query = process.argv[2] === "factory" ? "?factory" : "";
const browser = spawn("chromium-browser", ["--headless=new", `--remote-debugging-port=${debug}`, `--user-data-dir=${profile}`,
  "--no-first-run", "--disable-gpu", `http://127.0.0.1:${port}/test/browser.html${query}`], { stdio: "ignore" });
let bad = 1;
try {
  let page;
  for (let i = 0; i < 100 && !page; i++) {
    try { page = (await (await fetch(`http://127.0.0.1:${debug}/json`)).json()).find((p) => p.type === "page"); } catch { /* not up yet */ }
    if (!page) await new Promise((r) => setTimeout(r, 200));
  }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((r) => ws.addEventListener("open", r));
  let n = 0;
  const js = (expression) => new Promise((resolve) => {
    const id = ++n;
    const on = (e) => { const m = JSON.parse(e.data); if (m.id === id) { ws.removeEventListener("message", on); resolve(m.result.result.value); } };
    ws.addEventListener("message", on);
    ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression, returnByValue: true } }));
  });
  let result;
  for (let i = 0; i < 600 && !result; i++) { result = await js("window.result"); if (!result) await new Promise((r) => setTimeout(r, 200)); }
  console.log(JSON.stringify(result));
  const ok = result && !result.error && result.bests > 0 && result.engine === "sparrow" && result.problems.length === 0 && result.missing.length === 0;
  console.log(ok ? "ok: packed in workers by the sparrow engine, the layout passes the check" : "FAILED");
  bad = ok ? 0 : 1;
  ws.close();
} finally {
  browser.kill();
  server.close();
  fs.rmSync(profile, { recursive: true, force: true });
}
process.exit(bad);
