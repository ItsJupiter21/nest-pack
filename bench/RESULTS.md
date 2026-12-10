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

