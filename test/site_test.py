#!/usr/bin/env python3
"""Try the nest-pack page (index.html, site/) in a real browser.
Usage: test/site_test.py chromium|firefox [--url URL] [--export EXPORT.json] [--seconds N]
Without --url it serves this repo on 127.0.0.1; with it, it tries that page (the live one:
--url https://itsjupiter21.github.io/nest-pack/, with the slash). Pastes the export (default: Sean's plates), nests
for N seconds (default 20), checks the layout the page gives, then opens it as Nest's Link (#nest=<export>).
SHOT=FOLDER saves screenshots, THEME=dark uses the dark colors, WIDTH=390 makes the window narrow.
Needs the websockets package, and chromium-browser or firefox."""
import argparse, asyncio, base64, functools, http.server, json, os, shutil, socket, subprocess, sys, tempfile
import threading, time, urllib.request
from pathlib import Path
import websockets

ROOT = Path(__file__).resolve().parent.parent
WIDTH = int(os.environ.get("WIDTH", "1000"))


class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *arguments):
        pass


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class Chromium:
    def __init__(self, profile, port):
        self.process = subprocess.Popen(["chromium-browser", "--headless=new", f"--remote-debugging-port={port}",
            f"--user-data-dir={profile}", "--no-first-run", "--disable-gpu", "about:blank"],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.port, self.n = port, 0

    async def connect(self, url):
        for _ in range(100):
            try:
                pages = json.load(urllib.request.urlopen(f"http://127.0.0.1:{self.port}/json"))
                page = next(p for p in pages if p["type"] == "page")
                break
            except Exception:
                await asyncio.sleep(.2)
        self.ws = await websockets.connect(page["webSocketDebuggerUrl"], max_size=None)
        await self.send("Page.enable")
        await self.send("Emulation.setEmulatedMedia",
                        features=[{"name": "prefers-color-scheme", "value": os.environ.get("THEME", "light")}])
        await self.send("Emulation.setDeviceMetricsOverride", width=WIDTH, height=900, deviceScaleFactor=1, mobile=False)
        await self.go(url)

    async def go(self, url):
        await self.send("Page.navigate", url=url)
        while not await self.js(f"location.href === {json.dumps(url)} && document.readyState === 'complete'"):
            await asyncio.sleep(.1)

    async def open_link(self, link):
        """Goes to a link without waiting for it: the page changes its own address at once."""
        await self.send("Page.navigate", url=link)

    async def send(self, method, **params):
        self.n += 1
        await self.ws.send(json.dumps({"id": self.n, "method": method, "params": params}))
        while True:
            reply = json.loads(await self.ws.recv())
            if reply.get("id") == self.n:
                if "error" in reply:
                    raise RuntimeError(reply["error"])
                return reply["result"]

    async def js(self, code):
        result = await self.send("Runtime.evaluate", expression=code, awaitPromise=True, returnByValue=True)
        return result["result"].get("value")

    async def shot(self, path):
        Path(path).write_bytes(base64.b64decode((await self.send("Page.captureScreenshot", captureBeyondViewport=True, clip=dict(
            x=0, y=0, width=WIDTH, height=await self.js("document.documentElement.scrollHeight"), scale=1)))["data"]))


class Firefox(Chromium):
    def __init__(self, profile, port):
        theme = 0 if os.environ.get("THEME") == "dark" else 1
        Path(profile, "user.js").write_text(f'user_pref("layout.css.prefers-color-scheme.content-override", {theme});\n')
        self.process = subprocess.Popen(["firefox", "--headless", "--no-remote", "--profile", profile,
            f"--remote-debugging-port={port}", "about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.port, self.n = port, 0

    async def connect(self, url):
        for _ in range(150):
            try:
                self.ws = await websockets.connect(f"ws://127.0.0.1:{self.port}/session", max_size=None)
                break
            except Exception:
                await asyncio.sleep(.2)
        await self.send("session.new", capabilities={})
        tree = await self.send("browsingContext.getTree")
        self.context = tree["contexts"][0]["context"]
        await self.send("browsingContext.setViewport", context=self.context, viewport={"width": WIDTH, "height": 900})
        await self.go(url)

    async def go(self, url):
        await self.send("browsingContext.navigate", context=self.context, url=url, wait="complete")

    async def open_link(self, link):
        await self.send("browsingContext.navigate", context=self.context, url=link, wait="complete")

    async def js(self, code):
        result = await self.send("script.evaluate", expression=f"Promise.resolve({code}).then(JSON.stringify)",
                                 target={"context": self.context}, awaitPromise=True)
        value = result["result"].get("value")
        return json.loads(value) if value else None

    async def shot(self, path):
        Path(path).write_bytes(base64.b64decode(
            (await self.send("browsingContext.captureScreenshot", context=self.context, origin="document"))["data"]))


async def wait_for(browser, code, seconds=90):
    end = time.time() + seconds
    while not (value := await browser.js(code)):
        await asyncio.sleep(.1)
        if time.time() > end:
            return {"type": "timeout"}
    return value


# The layout in the box, checked again with the page's own nest-pack (src/, next to index.html).
CHECK = """(async () => { const P = await import(new URL('src/index.js', document.baseURI).href);
  const data = P.parseExport(document.getElementById('nestin').value).data;
  const text = document.getElementById('nestout').value; if (!text) return null;
  const r = P.checkLayout(data, JSON.parse(text));
  return {problems: r.problems, missing: r.missing, placed: r.placed.length, head: document.getElementById('nesthead').textContent,
          parts: document.querySelectorAll('#nestview path.part').length}; })()"""


def paste(text):
    return f"(() => {{ document.getElementById('nestin').value = {json.dumps(text)}; document.getElementById('nestgo').click(); return true; }})()"


async def steps(browser, url, export, seconds):
    async def shot(name):
        if os.environ.get("SHOT"):
            await browser.shot(Path(os.environ["SHOT"]) / f"site-{name}-{os.environ.get('THEME', 'light')}-{WIDTH}.png")

    await browser.go(url)
    await shot("idle")
    yield "the title is nest-pack", await browser.js("document.title === 'nest-pack' && document.querySelector('h1').textContent === 'nest-pack'")
    yield "no team branding", await browser.js(
        "!/4481|Rembrandt|CAM tools|G-code|Bebas/i.test(document.documentElement.outerHTML) && !document.querySelector('img')")
    yield "the licences, the repo and Nest's Onshape document are linked", await browser.js("""(async () => {
      const own = ['LICENSE', 'SVGnest-LICENSE.txt'].map((f) => new URL(f, document.baseURI).href);
      const links = [...document.querySelectorAll('a')].map((a) => a.href);
      if (!own.every((f) => links.includes(f))) return false;
      if (!links.includes('https://github.com/ItsJupiter21/nest-pack') ||
          !links.some((l) => l.startsWith('https://cad.onshape.com/documents/'))) return false;
      return (await Promise.all(own.map((f) => fetch(f).then((r) => r.ok)))).every(Boolean); })()""")
    await browser.js("(() => { window.blocked = []; document.addEventListener('securitypolicyviolation', e => blocked.push(e.violatedDirective + ' ' + e.blockedURI)); return true; })()")
    await browser.js("(() => { document.getElementById('nestdemo').click(); return true; })()")
    demo = await wait_for(browser, CHECK, 120)
    yield "the demo loads, with part names, and nests", (bool(demo) and demo.get("type") != "timeout" and demo["problems"] == []
        and await browser.js("JSON.parse(document.getElementById('nestin').value).parts.every((p) => /[A-Za-z]/.test(p.id))"))
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    await browser.js(paste("hello"))
    yield "text that is not an export: a message", await browser.js(
        "!document.getElementById('nestproblem').hidden && document.getElementById('nestcard').hidden")
    await browser.js(paste('{"format":"nest-layout 1"}'))
    yield "another format: says which", "nest-layout 3" in await browser.js("document.getElementById('nestproblem').textContent")
    await shot("problem")
    text = export.read_text()
    await browser.js(paste(text[: len(text) // 2]))
    yield "a cut-off export: says so", "cut off after" in await browser.js("document.getElementById('nestproblem').textContent")
    # Many parts, built in the page (a long expression does not get through the test's connection), cut as Nest's box would.
    await browser.js(f"""(() => {{ const w = JSON.parse({json.dumps(text)});
      w.parts = Array.from({{ length: 2000 }}, (_, i) => w.parts.map((p) => ({{ ...p, id: p.id + ' ' + i }}))).flat();
      document.getElementById('nestin').value = JSON.stringify(w).slice(0, 100000);
      document.getElementById('nestgo').click(); return true; }})()""")
    message = await browser.js("document.getElementById('nestproblem').textContent")
    yield "an export cut off at Nest's box size: says why", "holds at most 100,000" in message or message

    await browser.js(paste(text))
    started = time.time()
    first = await wait_for(browser, CHECK, 120)
    yield f"a first layout after {time.time() - started:.1f} s", bool(first) and first.get("type") != "timeout"
    await asyncio.sleep(max(0, seconds - (time.time() - started)))
    await shot("running")
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    result = await browser.js(CHECK)
    state = await browser.js("document.getElementById('neststate').textContent")
    print("   ", result["head"], "|", state)
    yield "the layout passes the check", result["problems"] == []
    yield "every part placed", result["missing"] == []
    yield "the picture shows every placed part", result["parts"] == result["placed"]
    yield "Stop stops it", "Stopped." in state and await browser.js("document.getElementById('neststop').hidden")
    yield "no part of the page was blocked", await browser.js("blocked.length === 0") or await browser.js("blocked")
    yield "the page fits the window", await browser.js("document.documentElement.scrollWidth <= innerWidth")
    await shot("done")

    # Nest's Link box: the page link with the export after #nest=, with only %, # and spaces encoded.
    link = url + "#nest=" + text.replace("%", "%25").replace("#", "%23").replace(" ", "%20")
    await browser.go("about:blank")
    await browser.open_link(link)      # a fresh load, as when the Link is pasted into a new tab
    started = time.time()
    first = await wait_for(browser, CHECK, 120)
    yield f"a Link from Nest nests straight away, first layout after {time.time() - started:.1f} s", (
        bool(first) and first.get("type") != "timeout" and first["problems"] == [])
    yield "the export from the Link is in the box", await browser.js(
        f"JSON.stringify(JSON.parse(document.getElementById('nestin').value)) === JSON.stringify({json.dumps(json.loads(text))})")
    yield "the address is back to the plain page", await browser.js(f"location.href === {json.dumps(url)}")
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    await browser.go("about:blank")
    await browser.open_link(url + "#demo")
    demo = await wait_for(browser, CHECK, 120)
    yield "#demo loads the demo and nests", (bool(demo) and demo.get("type") != "timeout" and demo["problems"] == []
        and "Turnbuckle Support Plate" in await browser.js("document.getElementById('nestin').value"))
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    # The engine behind the page's runs: sparrow (WebAssembly) in its workers, not the SVGnest fallback.
    engine = await browser.js("""(async () => { const P = await import(new URL('src/index.js', document.baseURI).href);
      const data = P.parseExport(document.getElementById('nestin').value).data; let engine = 'svgnest';
      const run = P.startNesting(data, { workers: 2, quietMs: 500, onBest: (b) => { engine = b.engine || 'svgnest'; } });
      await run.done; return engine; })()""")
    yield f"the workers run the sparrow engine ({engine})", engine == "sparrow"
    # Watching it work: canWatch() on the page itself (its own CSP must let WebAssembly compile), frames drawn.
    yield "canWatch() is true on the page", await browser.js(
        "(async () => (await import(new URL('src/index.js', document.baseURI).href)).canWatch())()") is True
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    await browser.js("(() => { document.getElementById('nesttexas').click(); return true; })()")
    texas = await wait_for(browser, "/of 272 parts on 1 sheet/.test(document.getElementById('nesthead').textContent) && document.getElementById('nesthead').textContent", 90)
    yield f"Rhode Islands in Texas: packs one sheet round its no-go zone ({texas})", bool(texas) and isinstance(texas, str)
    live = await wait_for(browser, "document.getElementById('nestlive').open && !!document.querySelector('#nestliveview svg .zone')", 60)
    yield "... with Watch it work open, Texas drawn in it", live is True
    await browser.js("(() => { document.getElementById('neststop').click(); document.getElementById('nestlive').open = false; return true; })()")
    await browser.go("about:blank")
    await browser.open_link(url + "#watch")
    seen = await wait_for(browser, "!!document.querySelector('#nestliveview svg')", 60)
    state = await browser.js("document.getElementById('nestlivestate').textContent")
    yield f"#watch shows it working ({state[:60]!r})", seen is True and "WebAssembly" not in state
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    # Watch it work opened and closed while it runs: frames come once it is open, and stop being drawn once closed.
    await browser.go("about:blank")
    await browser.open_link(url)
    await wait_for(browser, "document.readyState === 'complete'", 30)
    await asyncio.sleep(.5)
    await browser.js("(() => { document.getElementById('nestdemo').click(); return true; })()")
    await wait_for(browser, "document.getElementById('nestout').value.length > 0", 60)
    closed = await browser.js("!document.getElementById('nestlive').open && !document.querySelector('#nestliveview svg')")
    await browser.js("(() => { document.getElementById('nestlive').open = true; return true; })()")
    opened = await wait_for(browser, "!!document.querySelector('#nestliveview svg')", 60)
    await browser.js("(() => { document.getElementById('nestlive').open = false; return true; })()")
    await asyncio.sleep(.5)
    before = await browser.js("document.getElementById('nestliveview').innerHTML.length + ':' + document.getElementById('nestlivestate').textContent")
    await asyncio.sleep(1.5)
    after = await browser.js("document.getElementById('nestliveview').innerHTML.length + ':' + document.getElementById('nestlivestate').textContent")
    yield "Watch it work: closed draws nothing, opened mid-run shows frames, closed again stops", closed is True and opened is True and before == after
    await browser.js("(() => { document.getElementById('neststop').click(); return true; })()")
    await browser.js("(() => { location.hash = '#nest=%E0%A4%A'; return true; })()")      # the same page: hashchange
    await asyncio.sleep(.5)
    yield "a broken Link: a message", await browser.js(
        "!document.getElementById('nestproblem').hidden && document.getElementById('nestcard').hidden")


async def test(kind, url, export, seconds):
    server = None
    if not url:
        server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Quiet, directory=str(ROOT)))
        threading.Thread(target=server.serve_forever, daemon=True).start()
        url = f"http://127.0.0.1:{server.server_address[1]}/"
    profile = tempfile.mkdtemp(prefix="nest-pack-site-", dir=os.environ.get("TEST_TMP"))
    browser = {"chromium": Chromium, "firefox": Firefox}[kind](profile, free_port())
    failed = 0
    try:
        print("page:", url)
        await browser.connect(url)
        async for what, okay in steps(browser, url, export, seconds):
            print(("ok: " if okay is True else "FAILED: ") + what + ("" if okay in (True, False) else f" {okay}"))
            failed += okay is not True
    finally:
        browser.process.terminate()
        browser.process.wait(20)
        shutil.rmtree(profile, ignore_errors=True)
        if server:
            server.shutdown()
    return 1 if failed else 0


if __name__ == "__main__":
    sys.dont_write_bytecode = True
    parser = argparse.ArgumentParser(description="Try the nest-pack page in a real browser.")
    parser.add_argument("browser", choices=["chromium", "firefox"])
    parser.add_argument("--url", help="the page to try (default: this repo, served locally)")
    parser.add_argument("--export", type=Path, default=ROOT / "test" / "fixtures" / "external-sample-sean-export.json")
    parser.add_argument("--seconds", type=float, default=20)
    a = parser.parse_args()
    sys.exit(asyncio.run(test(a.browser, a.url, a.export, a.seconds)))
