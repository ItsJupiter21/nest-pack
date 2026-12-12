// Draws placed parts on their sheets, as SVG text, arcs as arcs. y up on the sheet, so it is flipped here.

import { zoneLoops } from "./zones.js";

export const TITLE = 34;           // mm above each sheet, for its name

const esc = (t) => String(t).replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const n = (v) => +v.toFixed(2);

/**
 * data: a parsed export. placed: from checkLayout. sheets: how many to draw (at least the ones used). One <svg> per
 * sheet. Classes: sheetname, sheet, margin, zone (the no-go zones), part k0..k5, label. `from`: the sheet the first one
 * drawn is, for its no-go zones (a caller that draws one sheet of a layout as the first).
 */
export function svg(data, placed, sheets, from = 0) {
  const W = data.settings.sheet.width, H = data.settings.sheet.height, m = data.settings.sheet.margin;
  const count = Math.max(sheets || 1, ...placed.map((p) => p.sheet + 1));
  const kinds = new Map(data.parts.map((p, i) => [p.id, i % 6]));
  const out = [];
  for (let s = 0; s < count; s++) {
    const top = TITLE;
    out.push(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="-4 -4 ${W + 8} ${TITLE + H + 8}" role="img" ` +
      `aria-label="The parts on ${count === 1 ? "the sheet" : `sheet ${s + 1} of ${count}`}">`);
    const Y = (y) => n(top + H - y);
    // Flipping y keeps the picture, so b > 0 still turns counterclockwise on screen, which is SVG's sweep 0.
    const ring = (pts) => "M" + `${n(pts[0].x)} ${Y(pts[0].y)}` + pts.map((p, i) => {
      const q = pts[(i + 1) % pts.length];
      if (!p.b) return `L${n(q.x)} ${Y(q.y)}`;
      const r = Math.hypot(q.x - p.x, q.y - p.y) / (2 * Math.abs(Math.sin(2 * Math.atan(p.b))));
      return `A${n(r)} ${n(r)} 0 ${Math.abs(p.b) > 1 ? 1 : 0} ${p.b < 0 ? 1 : 0} ${n(q.x)} ${Y(q.y)}`;
    }).join("") + "Z";
    out.push(`<text class="sheetname" x="0" y="${top - 10}">Sheet ${s + 1}</text>`);
    out.push(`<rect class="sheet" x="0" y="${top}" width="${W}" height="${H}"/>`);
    out.push(`<rect class="margin" x="${m}" y="${top + m}" width="${W - 2 * m}" height="${H - 2 * m}"/>`);
    const zones = zoneLoops(data, s + from);
    if (zones.length) {
      // (filled here too, lightly, for a page without a style for them)
      out.push(`<path class="zone" fill="currentColor" fill-opacity="0.15" fill-rule="evenodd" d="${zones.map(ring).join("")}"><title>No-go zone</title></path>`);
    }
    for (const p of placed.filter((q) => q.sheet === s)) {
      const d = ring(p.outline) + p.holes.map(ring).join("");
      // (p.mark: a class of the caller's, e.g. the page's "hot" for parts overlapping in a watched frame)
      out.push(`<path class="part k${kinds.get(p.id)}${p.mark ? ` ${esc(p.mark)}` : ""}" fill-rule="evenodd" d="${d}"><title>${esc(p.id)}, copy ${p.copy}, ` +
        `${n(p.angle)}°${p.flip ? ", turned over" : ""}</title></path>`);
      const b = p.box, w = b.x1 - b.x0, h = b.y1 - b.y0;
      const size = Math.min(24, h * 0.3, (w * 1.6) / Math.max(String(p.id).length, 1));
      if (size >= 9) {
        out.push(`<text class="label" x="${n((b.x0 + b.x1) / 2)}" y="${n(Y((b.y0 + b.y1) / 2) + size * 0.35)}" ` +
          `font-size="${n(size)}">${esc(p.id)}</text>`);
      }
    }
    out.push("</svg>");
  }
  return out.join("");
}
