// Draws a frame of startNesting's onFrame (watching it work): the sheet being filled, and in red where parts clash.

import { ClipperLib } from "./vendor/clipper.js";
import { box, gap, place } from "./check.js";
import { svg, TITLE } from "./draw.js";
import { partLoops } from "./format.js";
import { zonesOn } from "./zones.js";

/** The no-go zones of a sheet as { outline, holes }, the same objects each time (what is worked out for them is kept). */
const zoneItems = new WeakMap();
function zonesAt(data, sheet) {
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
function framePlaced(data, frame) {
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
  const zones = zonesAt(data, frame.sheet);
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

/**
 * One <svg> of the sheet a frame is filling, as svg() draws it, plus: class "hot" on the parts that overlap another or a
 * no-go zone (or are too close to it), and a path of class "clash" over where they do.
 */
export function frameSvg(data, frame) {
  const items = framePlaced(data, frame);
  // (svg's frame: y up, the sheet TITLE mm below its name)
  const H = data.settings.sheet.height;
  const ring = (r) => "M" + r.map((q) => `${+q.x.toFixed(1)} ${+(TITLE + H - q.y).toFixed(1)}`).join("L") + "Z";
  // (filled here too, for a page without a style for it)
  const marks = items.clash.length ? `<path class="clash" fill="red" fill-rule="nonzero" d="${items.clash.map(ring).join("")}"/>` : "";
  return svg(data, items, 1, frame.sheet).replace(">Sheet 1<", `>Sheet ${frame.sheet + 1}<`).replace(/<\/svg>$/, `${marks}</svg>`);
}
