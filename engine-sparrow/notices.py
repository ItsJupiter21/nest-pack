# python3 -I notices.py > ../THIRD-PARTY.md: the crates built into src/sparrow/wasm.js, with their licences.
import json, subprocess, sys
m = json.loads(subprocess.run(["cargo", "metadata", "--format-version", "1", "--filter-platform", "wasm32-unknown-unknown"],
                              capture_output=True, check=True, text=True).stdout)
res = m["resolve"]; nodes = {n["id"]: n for n in res["nodes"]}; pk = {p["id"]: p for p in m["packages"]}
seen, todo = set(), [res["root"]]
while todo:
    x = todo.pop()
    if x in seen: continue
    seen.add(x)
    todo += [d["pkg"] for d in nodes[x]["deps"] if any(k["kind"] in (None, "normal") for k in d["dep_kinds"])]
print("# Third-party code in nest-pack's sparrow engine\n")
print("`src/sparrow/wasm.js` is engine-sparrow/ (MIT, as nest-pack) compiled to WebAssembly together with the crates")
print("below. Notably: sparrow (MIT, Jeroen Gardeyn, https://github.com/JeroenGar/sparrow, `sparrow-LICENSE.txt`) and")
print("jagua-rs (MPL-2.0, Jeroen Gardeyn: its source, unchanged, is at https://crates.io/crates/jagua-rs/2.0.0 and")
print("https://github.com/JeroenGar/jagua-rs). SVGnest's notice is in `SVGnest-LICENSE.txt`.\n")
print("| crate | version | licence | source |\n|---|---|---|---|")
for i in sorted(seen - {res["root"]}, key=lambda i: pk[i]["name"]):
    p = pk[i]
    print(f"| {p['name']} | {p['version']} | {p['license'] or '?'} | {p.get('repository') or ''} |")
