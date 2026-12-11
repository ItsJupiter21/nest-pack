# Bench: sparrow engine against SVGnest (2026-12-10, at commit f27fcc5)

`node bench/run-mt.mjs <export> <sparrow|svgnest> --seconds 60 --at 5,10,30,60` on each machine: one main thread and
cores − 1 helper threads, as a host runs nest-pack; every layout passes `checkLayout`. The jobs are robot plates
(test data, not in the repo): sheet 1000 × 600, margin 10, distance 10, quarter turns, turning over allowed.
Cells: the best layout so far at that time, as sheets and packing efficiency (outlines over the sheet area used, the
last sheet up to its rightmost part). "–": no layout yet; "none": no layout in 60 s.

Machines: thinkpad (i5-1235U, 10 cores, 11 workers), flow (Ryzen AI Max+ 395, 32 threads, 31 workers), wst (Ryzen 7
9800X3D, 16 threads, 15 workers; shared, other jobs ran on it).

| job | copies | machine | workers | engine | first layout | 5 s | 10 s | 30 s | 60 s |
|---|---|---|---|---|---|---|---|---|---|
| demo | 19 | thinkpad | 11 | sparrow | 0.7 s | 2, 75% | 2, 75% | 2, 75% | 2, 75% |
| demo | 19 | thinkpad | 11 | svgnest | 6.6 s | – | 3, 53% | 2, 69% | 2, 73% |
| robot job | 53 | thinkpad | 11 | sparrow | 2.0 s | 4, 76% | 4, 77% | 4, 78% | 4, 78% |
| robot job | 53 | thinkpad | 11 | svgnest | 9.2 s | – | 4, 67% | 4, 70% | 4, 75% |
| plates-50 | 50 | thinkpad | 11 | sparrow | 3.1 s | 4, 62% | 3, 68% | 3, 69% | 3, 71% |
| plates-50 | 50 | thinkpad | 11 | svgnest | none | – | – | – | – |
| plates-100 | 100 | thinkpad | 11 | sparrow | 10.7 s | – | – | 6, 71% | 6, 71% |
| plates-100 | 100 | thinkpad | 11 | svgnest | none | – | – | – | – |
| plates-160 | 160 | thinkpad | 11 | sparrow | 14.4 s | – | – | 9, 70% | 9, 70% |
| plates-160 | 160 | thinkpad | 11 | svgnest | none | – | – | – | – |


| job | copies | machine | workers | engine | first layout | 5 s | 10 s | 30 s | 60 s |
|---|---|---|---|---|---|---|---|---|---|
| demo | 19 | flow | 31 | sparrow | 0.7 s | 2, 75% | 2, 75% | 2, 75% | 2, 75% |
| demo | 19 | flow | 31 | svgnest | 3.7 s | 3, 53% | 2, 69% | 2, 73% | 2, 73% |
| robot job | 53 | flow | 31 | sparrow | 1.9 s | 4, 76% | 4, 78% | 4, 78% | 4, 80% |
| robot job | 53 | flow | 31 | svgnest | 6.0 s | – | 4, 67% | 4, 75% | 4, 75% |
| plates-50 | 50 | flow | 31 | sparrow | 2.6 s | 4, 62% | 3, 68% | 3, 72% | 3, 73% |
| plates-50 | 50 | flow | 31 | svgnest | none | – | – | – | – |
| plates-100 | 100 | flow | 31 | sparrow | 8.5 s | – | 6, 69% | 6, 71% | 6, 72% |
| plates-100 | 100 | flow | 31 | svgnest | none | – | – | – | – |
| plates-160 | 160 | flow | 31 | sparrow | 13.4 s | – | – | 9, 70% | 9, 71% |
| plates-160 | 160 | flow | 31 | svgnest | none | – | – | – | – |


| job | copies | machine | workers | engine | first layout | 5 s | 10 s | 30 s | 60 s |
|---|---|---|---|---|---|---|---|---|---|
| demo | 19 | wst | 15 | sparrow | 0.4 s | 2, 75% | 2, 75% | 2, 75% | 2, 75% |
| demo | 19 | wst | 15 | svgnest | 2.6 s | 3, 53% | 2, 69% | 2, 73% | 2, 73% |
| robot job | 53 | wst | 15 | sparrow | 1.2 s | 4, 76% | 4, 76% | 4, 79% | 4, 81% |
| robot job | 53 | wst | 15 | svgnest | 3.4 s | 4, 67% | 4, 70% | 4, 75% | 4, 76% |
| plates-50 | 50 | wst | 15 | sparrow | 1.8 s | 3, 68% | 3, 69% | 3, 72% | 3, 73% |
| plates-50 | 50 | wst | 15 | svgnest | none | – | – | – | – |
| plates-100 | 100 | wst | 15 | sparrow | 5.6 s | – | 6, 70% | 6, 72% | 6, 72% |
| plates-100 | 100 | wst | 15 | svgnest | none | – | – | – | – |
| plates-160 | 160 | wst | 15 | sparrow | 8.0 s | – | 9, 68% | 9, 70% | 9, 71% |
| plates-160 | 160 | wst | 15 | svgnest | none | – | – | – | – |


Nest's FeatureScript packer (by outline) in fsrun on flow, one thread, holes left out: the 53-copy job in about 38 s
(4 sheets), 50 plates in about 305 s (3 sheets, one plate left over), 100 plates not done in 20 minutes, 160 plates
not buildable in fsrun.

## At the branch head (6eb62b5: first pass without the press, effort capped)

| job | copies | machine | workers | engine | first layout | 5 s | 10 s | 30 s | 60 s |
|---|---|---|---|---|---|---|---|---|---|
| demo | 19 | flow | 31 | sparrow | 0.6 s | 2, 75% | 2, 75% | 2, 75% | 2, 75% |
| demo | 19 | flow | 31 | svgnest | 3.9 s | 3, 53% | 2, 69% | 2, 73% | 2, 73% |
| robot job | 53 | flow | 31 | sparrow | 1.1 s | 4, 76% | 4, 78% | 4, 78% | 4, 79% |
| robot job | 53 | flow | 31 | svgnest | 5.0 s | 4, 67% | 4, 67% | 4, 75% | 4, 75% |
| plates-50 | 50 | flow | 31 | sparrow | 2.5 s | 4, 60% | 3, 69% | 3, 72% | 3, 73% |
| plates-50 | 50 | flow | 31 | svgnest | none | – | – | – | – |
| plates-100 | 100 | flow | 31 | sparrow | 7.6 s | – | 6, 68% | 6, 71% | 6, 72% |
| plates-100 | 100 | flow | 31 | svgnest | none | – | – | – | – |
| plates-160 | 160 | flow | 31 | sparrow | 10.2 s | – | – | 9, 70% | 9, 70% |
| plates-160 | 160 | flow | 31 | svgnest | none | – | – | – | – |

| job | copies | machine | workers | engine | first layout | 5 s | 10 s | 30 s | 60 s |
|---|---|---|---|---|---|---|---|---|---|
| demo | 19 | thinkpad | 11 | sparrow | 0.6 s | 2, 75% | 2, 75% | 2, 75% | 2, 75% |
| robot job | 53 | thinkpad | 11 | sparrow | 1.3 s | 4, 76% | 4, 77% | 4, 78% | 4, 78% |
| plates-50 | 50 | thinkpad | 11 | sparrow | 3.1 s | 4, 60% | 3, 68% | 3, 69% | 3, 71% |
| plates-100 | 100 | thinkpad | 11 | sparrow | 8.6 s | – | 6, 68% | 6, 71% | 6, 71% |
| plates-160 | 160 | thinkpad | 11 | sparrow | 12.2 s | – | – | 9, 70% | 9, 70% |


## Parts in holes (2026-12-11, branch part-in-hole)

`node bench/run-mt.mjs <plates-160> sparrow --holes none|open|fill --workers 15 --seconds 60 --seed 1..3` on wst (15
workers). `--holes open`: holes a part could go in get a 0.02 mm channel to the outside in the outline the packer sees
(outlines grown here, engine distance 0, `keep_notches`). `--holes fill`: holes filled first (`bench/fill-plan.mjs`,
greedy, one thread), each filled part packed as one. Every layout below passes `checkLayout` on the original export.

On plates-160: 150 holes a part could go in (in 37 parts), 0.53 sheets of hole area after the distance; 127 copies
fit some hole by their box.

| holes | sheets | last sheet used (seeds 1, 2, 3) | efficiency (mean) | parts in holes | first layout | passes in 60 s |
|---|---|---|---|---|---|---|
| none | 9, 9, 9 | 47%, 29%, 39% (mean 38%) | 71.1% | 0 | 6.5–6.8 s | 29–33 |
| open | 9, 9, 9 | 14%, 26%, 21% (mean 20%) | 72.7% | 9–12 | 16.8–17.5 s | 9–17 |
| fill | 9, 9, 9 | 11%, 13%, 12% (mean 12%) | 73.4% | 13 | 4.8–5.0 s, after the plan | 41 |

The fill plan (13 parts in 6 parts' holes) took 1030 s on wst, one thread (JavaScript, Clipper no-fit polygons).

The fill in the engine (`fill`, sparrow's placement search over each hole), same bench, run as `--holes fill`
without a plan (the fill on the main thread, then the passes):

| holes | sheets | last sheet used (seeds 1, 2, 3) | efficiency (mean) | parts in holes | first layout | passes in 60 s |
|---|---|---|---|---|---|---|
| none | 9, 9, 9 | 47%, 29%, 41% (mean 39%) | 71.0% | 0 | 6.6 s | 25–33 |
| fill (engine) | 9, 9, 9 | 12%, 15%, 10% (mean 12%) | 73.4% | 13 | 8.4 s | 33–37 |

The engine's fill: 3.1 s on wst in WebAssembly, one thread (13 parts in 7 parts' holes; 1.1 s native on 12 threads).
The first layout is that much later; the passes after it are as quick as without.

Fill order (2026-12-11), the fill alone on plates-160, seeds 1–3, one thread native: biggest parts first with the holes
of what went in filled after (3 deep): 15, 15, 15 parts in holes, 0.162, 0.160, 0.161 m² of parts; smallest holes
first, each filled part then going in bigger holes with what is in it (`small_first`): 14, 14, 16 parts,
0.161, 0.163, 0.165 m². The same within the seeds' spread; 2.2–2.6 s either way.

Synthetic parts-in-holes jobs (`node bench/holes-cases.mjs`, test/holes-cases.js), seeds 1–3, parts in holes / ideal:

| job | biggest first | smallest holes first |
|---|---|---|
| rings (6 nested rings, 2 core discs) | 6/7, 3 deep (the depth limit) | 7/7, 6 deep |
| lightened (6 plates × 8 triangular cut-outs, 40 gussets) | 40/40 | 40/40 |
| tight (squares with 0.25 mm to spare) | 4/4 | 4/4 |
| mixed (no turning over, a grain part kept out) | 8/8 | 8/8 |
| laser-grid (0.5 mm apart, 2 × 2 squares to a hole) | 12/12 | 12/12 |
| laser-rings (0.5 mm apart, 14 rings) | 11/14, 3 deep | 14/14, 14 deep |

Every plan passes the check at every host angle, turned over or not. Smallest holes first is the default since.

Laser cut, 0.5 mm apart (2026-12-11): laser-grid (3 plates, 2 × 2 squares of 49 mm to a 100 mm hole) and laser-rings
(14 rings 8 mm wide, 0.5 mm to spare). Before: 9/12 and 13/14. Two causes: the fill simplified the parts' outlines
(sparrow's tolerance, 0.1 % of the area, can grow a part by more than 0.5 mm), and its search only refines clear
spots, so a part never slides into a gap narrower than its samples hit. Now the outlines are kept, and when no clear
spot is found a second try (100 samples) scores overlapping spots by how much they overlap: 12/12 and 14/14, 14 deep.
On plates-160 that puts 16 parts in holes every seed (14, 14, 15 before), the fill 1.9 s native one thread (1.5 s
before), 7.3 s in wasm on the Thinkpad (5.4 s).

Sooner and more passes (2026-12-11), plates-160 with fillHoles, Flow, 8 threads (`run-mt.mjs --holes fill --workers 8
--seconds 90`), old (fill first, passes taken and sent strictly in order) and new run side by side, seeds 1–3:

| seed | first layout | passes in 90 s | best at 90 s |
|---|---|---|---|
| 1 | 8.2 → 5.1 s | 33 → 65 | 9 sheets, last 9.6 % → 8 sheets (at 72 s) |
| 2 | 8.6 → 5.2 s | 32 → 58 | 8 sheets at 66 s → at 50 s |
| 3 | 8.3 → 5.3 s | 33 → 57 | 9 sheets, last 9.1 % → 8.8 % |

Three changes: the fill runs on a helper while at most two light passes pack the job as it is (the first layout as
soon as without parts in holes); a new pass is sent as soon as any helper is free, to the least busy one (one long pass
no longer leaves the others idle; answers are still taken in order); and each pass is told the best so far and stops
once the copies it has left need more area than that layout has left (its full sheets and its last one up to its
rightmost part): 26–35 passes cut per run, never one that could have won. On the page (headless Chromium, the
Thinkpad), the first layout 17–19 s → 10–11 s.

Watching it work (2026-12-11), plates-160 with fillHoles, Flow, 8 threads, 90 s, the three side by side per seed
(`run-mt.mjs --watch --frame-ms 0|40`: frames from one helper's passes, counted on the main thread and dropped):

| watch | first layout (seeds 1–3) | passes in 90 s | the same final best at |
|---|---|---|---|
| off | 5.7, 5.8, 6.1 s | 41, 29, 37 | 57, 77, 54 s |
| on, every frame (2,400–3,200 frames) | 5.7, 6.2, 6.2 s | 42, 30, 36 | 60, 85, 56 s |
| on, ≤ 1 per 40 ms (2,200–2,600) | 5.7, 5.8, 6.2 s | 42, 33, 34 | 66, 78, 49 s |

The same layouts, about as many passes: the cost is within the runs' spread (before, watching ran every pass on one
worker, about a seventh of the passes on 8 threads). Every frame stays the default, for a smooth slowed-down playback.
