# The nest-layout format

Two JSON texts between a CAD feature and a layout tool:

1. The **feature** writes an **export**: the parts, how many of each, and the sheets.
2. The **layout tool** (the nester) reads it, and writes a **layout**: where every copy lies.
3. The feature reads the layout and moves the parts there.

This file is all you need to write either side. "Must" is a rule the other side relies on.
[`nest-pack`](README.md) is a layout tool; [Nest and Sheet layout](featurescript/README.md) are Onshape features.

- [Conventions](#conventions) · [The export](#the-export) · [Loops](#loops) · [No-go zones](#no-go-zones-and-the-sheet-limit-nest-layout-4)
- [The layout](#the-layout) · [Placing a part](#placing-a-part) · [What a layout must keep to](#what-a-layout-must-keep-to)
- [Writing a layout tool](#writing-a-layout-tool) · [Writing a feature](#writing-a-feature) · [A whole example](#a-whole-example)

> **`nest-layout 3` is being deprecated: don't use it for anything new.** New features write `nest-layout 4`, with or without its
> new settings. Layout tools read both for now, as existing features still write 3. Everything else is the same in both.

## Conventions

- JSON, UTF-8. Lengths are **millimetres**, angles **degrees, counterclockwise**. **x points right, y points up.**
- Sheets and copies **count from 0**.
- Numbers are finite. Field order doesn't matter. Ignore fields you don't know.
- Two frames: a **part's own**, where its box's lower left corner is (0, 0), and a **sheet's**, where the sheet's lower left
  corner is (0, 0) (the sheet's own corner, not the margin's).

## The export

```
{ "format": "nest-layout 4", "units": "mm", "settings": { ... }, "parts": [ ... ] }
```

| Field | | |
| --- | --- | --- |
| `format` | required | `"nest-layout 4"`. Older features write `"nest-layout 3"`, which has no [`keepOut` or `maxSheets`](#no-go-zones-and-the-sheet-limit-nest-layout-4). |
| `units` | required | `"mm"`, always. |
| `settings.sheet` | required | `{ "width", "height", "margin" }`. Every sheet is this size. Width and height over 0, margin 0 or more and less than half of each. |
| `settings.distance` | required | The smallest gap between two parts, 0 or more. |
| `settings.grain` | optional | `"width"` or `"height"`: which way the sheet's grain runs. For information: each part's `angles` already allow for it. |
| `parts` | required | At least one part. |

Each part:

| Field | | |
| --- | --- | --- |
| `id` | required | Text, not empty, different for every part. The layout names parts by it. |
| `copies` | required | Whole number, 0 or more; at least 1 over all the parts. |
| `w`, `h` | required | The size of the outline's box, measured on the true curves (not on a spline's control points). Turning a part over uses `w`, so it must be right. |
| `outline` | required | A [loop](#loops): the part's edge seen from above, counterclockwise, its box's lower left corner at (0, 0). |
| `holes` | optional | A list of loops, clockwise: every hole through the part. They lie inside the outline and don't overlap. |
| `up` | required | `"any"`: the part may be turned over. `"fixed"`: it may not (it has a top side). |
| `angles` | optional | The only angles it may lie at, e.g. `[0, 180]` for a part that keeps its grain; at least one. Without it, any angle, whatever `grain` says. |
| `check` | required | Text that says what the part was when it was exported. A layout tool copies it into the layout and never reads it. |
| `t` | optional | Thickness, for information. |

The export holds the shapes **as they are**: no spacing added, no curves turned into points. Keeping the distance and
flattening curves are the layout tool's job.

**Reading versions:** refuse a `format` you don't know, and say which ones you read. Never read a newer one as an older
one: you would miss rules, such as no-go zones. A `nest-layout 3` with `keepOut` or `maxSheets` in it, even empty, is a mistake: refuse it.
Apart from those two settings, 3 and 4 are read the same way.

**Limits.** nest-pack reads at most 1000 copies in one export, all parts together, splines of degree 1 to 25, and zones on sheets 0 to 999. Other
tools may differ, but a feature does well to stay within these and to say so when a job is bigger.

**Leave out** what you have no value for. Don't write `null`: some readers take it as missing and others as wrong.

## Loops

A loop is one flat list of **x, y, edge** triples:

```
[x0, y0, edge0,  x1, y1, edge1,  x2, y2, edge2, ...]
```

Each triple starts a piece at (x, y) that runs to the next triple's point. The last one runs back to the first point, which
is not repeated. `edge` says what the piece is:

**`0`: a straight line.**

**Any other number: an arc**, as a DXF bulge: `tan(sweep / 4)`, where sweep is the angle the arc turns through, positive
counterclockwise. So `0.414214` is a quarter circle to the left, `-1` a half circle clockwise, and more than 1 (or less than
-1) is over half a circle. A full circle is two half circles. For an arc from p to q with bulge b:

- sweep = 4 · atan(b)
- radius = |pq| · (1 + b²) / (4 · |b|)
- centre = (p + q) / 2 + (1 − b²) / (4 · b) · (−(q.y − p.y), q.x − p.x)

An arc can reach further than its two ends, so work out its box from the curve.

**An object: a B-spline**, exact:

```
{ "degree": 3, "knots": [0,0,0,0, 0.4, 1,1,1,1], "points": [x,y, x,y, ...], "weights": [...], "periodic": true }
```

- `points`: the control points, flat, in the same frame as the loop. With n of them there are exactly `n + degree + 1` `knots`,
  never decreasing.
- The curve runs over u from `knots[degree]` to `knots[n]`, which are 0 and 1.
- `weights` (optional): one per control point, over 0: a rational spline, as an ellipse is. Without it, all are 1.
- `periodic` (optional): the curve closes smoothly on itself. Its knots reach outside 0 to 1 and its last `degree` control
  points repeat its first ones. **Evaluate it like any other**: nothing is special about it.
- It runs the way the loop does: u = 0 is the piece's own point and u = 1 the next one, to within 0.005 mm. (The point on the
  curve, not the first control point: for a periodic one they differ.)

A loop of **one** triple is a closed spline, ending where it starts. Any other loop has at least two triples: two arcs are fine, two
straight lines are not.

Write outlines counterclockwise and holes clockwise, so the material is always on the left. A reader takes either: work out
the loop's area and turn it round if it runs the wrong way, which also changes the sign of every bulge.

These work out any point of a loop (JavaScript):

```js
/** A point of an arc from p to q with bulge b, s from 0 (p) to 1 (q). */
function arcPoint(p, q, b, s) {
  const k = (1 - b * b) / (4 * b);
  const c = { x: (p.x + q.x) / 2 - (q.y - p.y) * k, y: (p.y + q.y) / 2 + (q.x - p.x) * k };
  const a = 4 * Math.atan(b) * s, dx = p.x - c.x, dy = p.y - c.y;
  return { x: c.x + dx * Math.cos(a) - dy * Math.sin(a), y: c.y + dx * Math.sin(a) + dy * Math.cos(a) };
}

/** A point of a B-spline at u, 0 to 1 (de Boor, with weights). */
function splinePoint({ degree: p, knots, points, weights }, u) {
  const n = points.length / 2;
  let k = p;
  while (k < n - 1 && u >= knots[k + 1]) k++;
  const d = [];
  for (let j = 0; j <= p; j++) {
    const i = k - p + j, w = weights ? weights[i] : 1;
    d.push([points[2 * i] * w, points[2 * i + 1] * w, w]);
  }
  for (let r = 1; r <= p; r++) {
    for (let j = p; j >= r; j--) {
      const i = k - p + j, span = knots[i + p - r + 1] - knots[i];
      const t = span > 0 ? (u - knots[i]) / span : 0;
      d[j] = d[j].map((v, c) => (1 - t) * d[j - 1][c] + t * v);
    }
  }
  return { x: d[p][0] / d[p][2], y: d[p][1] / d[p][2] };
}
```

## No-go zones and the sheet limit (`nest-layout 4`)

Two optional settings, new in `nest-layout 4`.

**`settings.keepOut`**: a list of places where no part may lie: an area already used, a clamp, or everything outside a sheet
that isn't a rectangle.

```
"keepOut": [ { "sheet": 0, "outline": [0,0,0, 400,0,0, 400,600,0, 0,600,0], "holes": [ ... ] } ]
```

- `outline` and `holes` are loops like a part's, but **in the sheet's frame**. A zone may reach past the sheet, and zones may overlap.
- Parts may lie in a zone's hole, `distance` from its edge too, unless another zone covers it.
- `sheet`: one sheet (`0`) or a list (`[1,2,3]`, not empty). Without it, the zone is on every sheet. A sheet that isn't used doesn't matter.
- Parts stay `distance` away from a zone, as from another part. The margin is not added to that (make the zone
  bigger for more), but it still holds at the sheet's own edges.

For example, on 1000 × 600 mm sheets:

- A clamp in the corner of every sheet: `[{"outline":[0,0,0, 80,0,0, 80,50,0, 0,50,0]}]`
- The first sheet already used up to 600 mm, the others full:
  `[{"sheet":0,"outline":[0,0,0, 600,0,0, 600,600,0, 0,600,0]}]`. Tools fill sheets in order, so put partly used ones first.
- A smaller sheet: what it lacks is a zone.
- A sheet of another shape: a zone past all its edges, with the shape as its hole ([`site/demo-texas.json`](site/demo-texas.json)).

**`settings.maxSheets`**: how many sheets there are, a whole number from 1. Copies that don't fit on them are left out of the layout;
which ones is up to the layout tool.

## The layout

```
{ "settings": { "sheet": { "width", "height", "margin" }, "distance" },
  "placements": [ { "id", "copy", "sheet", "x", "y", "angle", "flip", "check" }, ... ] }
```

| Field | A layout tool writes | A feature reading it without |
| --- | --- | --- |
| `settings` | The export's `sheet` and `distance`, so the feature can tell a layout made for other settings. Others may come along; leave out `keepOut`, which can be long. | Doesn't compare. |
| `id` | The part's id. | An error. |
| `copy` | Which copy, from 0 to `copies` − 1, each at most once. | Takes the lowest copy no earlier placement has. (Name all copies, or none.) |
| `sheet` | Which sheet, from 0. | 0 |
| `x`, `y` | The move, in mm ([below](#placing-a-part)). | An error. |
| `angle` | The turn, in degrees. Any number: −90, 270 and 630 are the same. | 0 |
| `flip` | `true` when the part is turned over. Leave it out otherwise. | `false` |
| `check` | The part's `check`, copied exactly. | Can't tell whether the part changed. Nest goes by its own last export instead; Sheet layout doesn't move that part. |

A copy that has no place is simply **left out**. The layout may also be just the list of placements, without `settings`: a feature
reads both.

## Placing a part

In this order, for each point (px, py) of the part, in its own frame:

1. **Turn it over**, if `flip`: X = w − px, else X = px. (`w` is the part's `w`.)
2. **Turn** it counterclockwise by `angle` about (0, 0).
3. **Move** it by (`x`, `y`).

```js
function placePoint(p, w, { x, y, angle = 0, flip = false }) {
  const X = flip ? w - p.x : p.x, a = (angle * Math.PI) / 180;
  return { x: X * Math.cos(a) - p.y * Math.sin(a) + x, y: X * Math.sin(a) + p.y * Math.cos(a) + y };
}
```

So `x`, `y` is where the part's own (0, 0) ends up (when it isn't flipped), **not** the corner of the turned part. Turned by 180°,
a part lies left of and below its `x`, `y`. To check your own code, with `w` = 200:

| Point | Placement | Ends up at |
| --- | --- | --- |
| (200, 60) | x 270, y 10 | (470, 70) |
| (200, 60) | x 270, y 10, flip | (270, 70) |
| (200, 60) | x 265, y 215, angle 180 | (65, 155) |
| (200, 60) | x 100, y 50, angle 90, flip | (40, 50) |
| (0, 0) | x 100, y 50, angle 90, flip | (100, 250) |

Flipping a loop also turns it the other way round. To keep it counterclockwise, reverse the order of its pieces; each arc then
keeps its bulge. Without reversing, every bulge changes sign.

## What a layout must keep to

1. Every `id` is in the export; every `copy` is in range and used once; every `sheet` is a whole number from 0, and below
   `maxSheets` if there is one.
2. Every part lies at least `margin` from all four edges of the sheet.
3. Any two parts on the same sheet are at least `distance` apart, measured between the true curves, at any point. With
   distance 0 they may touch but not overlap.
4. Every part is at least `distance` from every zone on its sheet, and not inside one.
5. A part with `angles` lies at one of them (full turns don't count), also when flipped.
6. Only a part with `"up": "any"` is flipped.

Measure these on the curves themselves: `w` and `h` are not enough for a turned part.

A part **may** lie in another part's hole, `distance` from its edge. A layout tool that doesn't do that can ignore holes: the
result is still right.

nest-pack's checker allows 0.000001 mm of rounding on these (with distance 0, an overlap of up to 0.003 mm counts as touching), and Nest 0.002 mm. Aim to be on the safe side of the limit, not at it.

## Writing a layout tool

1. Read the export; refuse what you don't know ([versions](#the-export)).
2. Turn each loop into a polygon. Chords cut corners off a curve bulging outwards, so a plain polygon is **smaller** than the
   part. Either put the points outside (where the curve's tangents meet), or add your largest chord error wherever you
   keep clear: to the margin once, and to the distance once for each of the two shapes, zones included.
3. Pack: keep the margins, distances, zones, angles and `up`. Simplest way to keep the distance: grow every part and zone by half of it
   (round or mitred corners, never cut off), shrink the margin by as much, and let the grown shapes touch.
4. Round `x` and `y` to 0.001 mm, and leave some room for it: nest-pack keeps 0.01 mm more than asked.
5. Check the layout against the true curves before you give it out. Your packer works on polygons; the rules are about the parts.
6. Write it with every `check` copied, and leave out the copies that didn't fit.

What makes a layout good is up to you. nest-pack wants the most copies placed, then the fewest sheets, then the last sheet's parts
furthest left, so what is left over is one clean strip.

**Drawing it as SVG** (y points down there): flip y, and write a piece from p to q with bulge b as `A r r 0 large sweep q.x q.y`,
with r the radius above, large = 1 when |b| > 1, and sweep = 1 when b < 0.

In JavaScript, nest-pack's `parseExport` and `checkLayout` do steps 1 and 5 for you, whatever does the packing ([`API.md`](API.md)).

## Writing a feature

**The export**

1. Lay each part flat, its thickness up, its box's lower corner at (0, 0, 0). Remember that move: you need it again. Keep it the
   same from one rebuild to the next, or layouts made earlier will put parts elsewhere.
2. Write the outline and the holes **through** it as loops, seen from above. Two pockets back to back are not a hole either. Pockets are not holes. If the part is wider
   somewhere in its thickness, write the outline that holds all of it (its rectangle, if nothing better).
3. Three decimals for millimetres, six for bulges, knots and weights are enough.
4. `up` is `"any"` only when it doesn't matter which side ends up on top.
5. With a grain, write `angles`: the two ways round that line the part's grain up with the sheet's.
6. Make a `check`: any text that stays the same while the part does and changes when its shape changes. The size of its box and its
   area, as whole numbers, already catch most changes, but not a
   part swapped for its mirror image, or a hole that moved: add something that tells those apart, such as where the edges' middle lies. Units and
   order are your own business: only your feature reads it.
7. Remember which part each `id` is.

**The layout**

1. Read it, and refuse text that isn't JSON, an unknown `id`, a copy out of range or placed twice, and numbers that aren't numbers.
2. Compare `settings.sheet` and `settings.distance` with your own, to within 0.002 mm. If they differ, say the layout is out of date.
3. Compare each `check` with what the part is now. If it differs, don't place that part: its shape is not the one that was laid out.
4. Check at least `angles`, `up` and the margins. Check the distances too unless you trust the tool; measuring every pair is slow.
   Whatever breaks a rule must not end up looking right: stop and say why (as Nest does), or leave that copy out and say so. (Sheet
   layout leaves out a copy whose `check` or margins are wrong. Any other mistake, such as an unknown `id` or an angle that isn't allowed, and it uses none of
   the layout, with a warning. It doesn't check distances.)
5. Move each copy: the move from step 1 above, then, if `flip`, turn it over (x → w − x and z → t − z, half a turn about the
   upright line through its middle, not a mirror image), then turn by `angle` about z, then move by (x, y), then to where you draw that sheet.
6. Put the copies that aren't in the layout (or failed a check) beside the sheets, and say so.

How the two texts travel is up to you. Nest uses text boxes and a link, and Sheet layout an attribute and a parameter
([how](featurescript/README.md#external-tab)); those hold at most 100,000 characters, so keep a layout under that.

## A whole example

A plate with one rounded corner and a round hole, three of them, on sheets with a clamp in the corner. (The feature is made up. Its `check` is
the box in micrometres and the area in hundredths of mm²; Nest and Sheet layout write more numbers.)

```json
{
  "format": "nest-layout 4",
  "units": "mm",
  "settings": {
    "sheet": { "width": 500, "height": 300, "margin": 10 },
    "distance": 5,
    "keepOut": [ { "outline": [0,0,0, 60,0,0, 60,40,0, 0,40,0] } ]
  },
  "parts": [
    {
      "id": "Plate", "copies": 3, "w": 200, "h": 100, "t": 6, "up": "any", "angles": [0, 180],
      "check": "200000,100000,1894976",
      "outline": [0,0,0, 200,0,0, 200,60,0.414214, 160,100,0, 0,100,0],
      "holes": [ [55,50,-1, 25,50,-1] ]
    }
  ]
}
```

A layout for it, the second copy turned over and the third turned by 180°:

```json
{
  "settings": { "sheet": { "width": 500, "height": 300, "margin": 10 }, "distance": 5 },
  "placements": [
    { "id": "Plate", "copy": 0, "sheet": 0, "x": 65, "y": 10, "angle": 0, "check": "200000,100000,1894976" },
    { "id": "Plate", "copy": 1, "sheet": 0, "x": 270, "y": 10, "angle": 0, "flip": true, "check": "200000,100000,1894976" },
    { "id": "Plate", "copy": 2, "sheet": 0, "x": 265, "y": 215, "angle": 180, "check": "200000,100000,1894976" }
  ]
}
```

The first copy can't go further left: the clamp ends at 60 and the distance is 5. Real exports and layouts, from before
`nest-layout 4`, are in
[`featurescript/doc/`](featurescript/doc/) (`external-sample-*.json`), [`site/demo.json`](site/demo.json) and
[`site/demo-texas.json`](site/demo-texas.json).
