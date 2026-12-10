FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "8bc4d09383f233c41e374405"); // nestCommon.fs
import(path : "d0e47ce81be9f6992aaacb51", version : "82f8ac3c608d6ff214b5f11e"); // nestOutline.fs

// Nest: packing parts by their outlines, sheet by sheet.

// ---- packing by outline ----
//
// The sheet is cut into horizontal strips. A part covers stretches of each strip, so its hollows stay free.
// A part is tried with every quarter turn at every strip, as far left as it goes. Strips are rounded
// outwards; sliding the parts together afterwards takes that rounding out again.

// Adds [low, high] to a sorted list of separate stretches, joining the ones it overlaps.
function nestAdd(list is array, low is number, high is number) returns array
{
    const n = size(list);
    if (n == 0 || low > list[n - 1][1])
        return append(list, [low, high]);
    var joined = [];
    var i = 0;
    while (i < n && list[i][1] < low)
    {
        joined = append(joined, list[i]);
        i += 1;
    }
    while (i < n && list[i][0] <= high)
    {
        low = min(low, list[i][0]);
        high = max(high, list[i][1]);
        i += 1;
    }
    joined = append(joined, [low, high]);
    while (i < n)
    {
        joined = append(joined, list[i]);
        i += 1;
    }
    return joined;
}

// The stretches a part covers in each strip, with its low corner at the bottom of the first strip.
function nestStrips(outline is map, flat is map, turn is number, strip is number) returns array
{
    const h = turn % 2 == 0 ? flat.h : flat.w;
    const n = ceil(h / strip - 1e-9);
    var strips = makeArray(n, []);
    var crossings = makeArray(n, []);       // of the line halfway up each strip
    for (var p in nestTurned(outline.pieces, flat, turn))
    {
        const up = p[1] <= p[3];
        const y0 = up ? p[1] : p[3];
        const y1 = up ? p[3] : p[1];
        const x0 = up ? p[0] : p[2];
        const x1 = up ? p[2] : p[0];
        const slope = y1 - y0 < 1e-6 ? 0 : (x1 - x0) / (y1 - y0);
        const last = min(n - 1, floor(y1 / strip));
        for (var i = max(0, min(n - 1, floor(y0 / strip))); i <= last; i += 1)
        {
            const a = slope == 0 ? x0 : x0 + slope * max(0, i * strip - y0);
            const b = slope == 0 ? x1 : x0 + slope * (min(y1, (i + 1) * strip) - y0);
            strips[i] = nestAdd(strips[i], min(a, b), max(a, b));
            const middle = (i + 0.5) * strip;
            if (y0 <= middle && middle < y1)
                crossings[i] = append(crossings[i], x0 + slope * (middle - y0));
        }
    }
    for (var i = 0; i < n; i += 1)
    {
        if (outline.loop)
        {
            // The inside, between the first and second crossing and so on.
            const across = size(crossings[i]) == 2 ?
                [min(crossings[i][0], crossings[i][1]), max(crossings[i][0], crossings[i][1])] :
                sort(crossings[i], function(a, b) { return a - b; });
            for (var c = 0; c + 1 < size(across); c += 2)
                strips[i] = nestAdd(strips[i], across[c], across[c + 1]);
        }
        else if (size(strips[i]) > 0)
        {
            var low = strips[i][0][0];
            var high = strips[i][0][1];
            for (var s in strips[i])
            {
                low = min(low, s[0]);
                high = max(high, s[1]);
            }
            strips[i] = [[low, high]];
        }
    }
    return strips;
}

// Strips grown by the gap on all sides: { strips, extra }, with "extra" more strips below and above.
function nestGrow(strips is array, strip is number, gap is number) returns map
{
    const extra = ceil(gap / strip);
    const n = size(strips);
    var grown = [];
    for (var i = -extra; i < n + extra; i += 1)
    {
        var all = [];
        for (var d = -extra; d <= extra; d += 1)
        {
            if (i + d < 0 || i + d >= n)
                continue;
            const apart = max(0, abs(d) - 1) * strip;
            if (apart >= gap)
                continue;
            const side = sqrt(gap * gap - apart * apart);
            for (var s in strips[i + d])
                all = nestAdd(all, s[0] - side, s[1] + side);
        }
        grown = append(grown, all);
    }
    return { "strips" : grown, "extra" : extra };
}

// The spot with the lowest cost for one shape on a sheet: { x, row, cost }, or undefined when nothing is
// below "limit". The cost weighs how far right and how far up the part reaches: aim.x and aim.y, with
// aim.w and aim.h for the part of its own width and height that counts.
export function nestSeat(taken is array, shape is map, width is number, height is number, strip is number, aim is map, limit)
{
    const last = floor((height - shape.h) / strip + 1e-9);
    const grown = shape.grown.strips;
    const n = size(grown);
    const rows = size(taken);
    const step = shape.step;
    var best = undefined;
    var k = 0;
    for (var row = 0; row <= last; row += 1)
    {
        const base = aim.x * aim.w * shape.w + aim.y * (row * strip + aim.h * shape.h);
        var most = width - shape.w + 1;     // it must lie left of this
        if (limit != undefined)
            most = min(most, (limit - base) / aim.x);
        if (most <= 0)
            continue;
        const first = row - shape.grown.extra;
        var x = 0;
        var clean = 0;
        // Strips are visited in big steps, starting where the last row got stuck: that meets what is in the way sooner.
        while (clean < n)
        {
            const at = first + k;
            var hit = false;
            if (at >= 0 && at < rows && taken[at] != [])
            {
                const here = taken[at];
                for (var s in grown[k])
                    for (var t in here)
                    {
                        if (x + s[1] <= t[0] + 1e-3)
                            break;          // the rest lies further right
                        if (x + s[0] < t[1] - 1e-3)     // a rounding error must not push for ever
                        {
                            x = ceil(t[1] - s[0]);
                            hit = true;
                        }
                    }
                if (x >= most)
                    break;
            }
            if (hit)
                clean = 0;
            else
            {
                clean += 1;
                k = (k + step) % n;
            }
        }
        if (clean < n || x >= most)
            continue;
        limit = base + aim.x * x;
        best = { "x" : x, "row" : row, "cost" : limit };
    }
    return best;
}

// The next of a fixed row of random whole numbers: the same parts always give the same layout.
function nestRandom(seed is number) returns number
{
    return (seed * 16807) % 2147483647;
}

// One try at one sheet: places as many rects as it can, in order. Returns { placed, rest, area, seed }.
function nestFillSheet(rects is array, shapes is map, width is number, height is number, strip is number, aim is map, seed is number) returns map
{
    var taken = makeArray(ceil(height / strip), []);
    var placed = [];
    var rest = [];
    var area = 0;
    var full = {};      // shapes that no longer fit on this sheet, whatever the aim
    for (var rect in rects)
    {
        var found = undefined;
        if (full[rect.key] != true)
            for (var shape in shapes[rect.key])
            {
                if (shape.w > width || shape.h > height)
                    continue;
                if (aim.vary)
                {
                    seed = nestRandom(seed);
                    aim.w = seed % 2 == 0 ? 1 : 0.5;
                    aim.h = seed % 4 < 2 ? 1 : 0.5;
                }
                const seat = nestSeat(taken, shape, width, height, strip, aim, found == undefined ? undefined : found.cost);
                if (seat != undefined && (found == undefined || seat.cost < found.cost))
                    found = mergeMaps(seat, { "shape" : shape });
            }
        if (found == undefined)
        {
            full[rect.key] = true;
            rest = append(rest, rect);
            continue;
        }
        for (var i = 0; i < size(found.shape.strips); i += 1)
        {
            var row = taken[found.row + i];
            for (var s in found.shape.strips[i])
                row = nestAdd(row, found.x + s[0], found.x + s[1]);
            taken[found.row + i] = row;
        }
        area += found.shape.area;
        placed = append(placed, mergeMaps(rect, { "sheet" : 0, "x" : found.x, "y" : floor(found.row * strip), "turn" : found.shape.turn,
                        "w" : found.shape.w, "h" : found.shape.h }));
    }
    return { "placed" : placed, "rest" : rest, "area" : area, "seed" : seed };
}

function nestDivisor(a is number, b is number) returns number
{
    while (b > 0)
    {
        const c = a % b;
        a = b;
        b = c;
    }
    return a;
}

// Packs by outline, one sheet after the other. Each sheet is tried in a few fixed ways (towards the left and
// towards the bottom) and then in random ones, and the try that uses the most of the sheet wins; on the last
// sheet the one that leaves the biggest clean strip. "gap" includes room for the curves' pads.
export function nestPackOutlines(rects is array, outlines is map, width is number, height is number, gap is number) returns map
{
    // Finer strips fit better and cost more time, so fewer parts get finer ones.
    const n = size(rects);
    const strip = max(500, ceil(height / (n <= 12 ? 128 : (n <= 40 ? 80 : 50))));
    var shapes = {};
    for (var rect in rects)
        if (shapes[rect.key] == undefined)
        {
            const found = outlines[rect.key];
            var all = [];
            for (var turn in rect.lock == 1 ? [0, 2] : (rect.lock == 2 ? [1, 3] : [0, 1, 2, 3]))
            {
                if (found.outline.plain && turn > 1)
                    continue;       // looks the same
                const strips = nestStrips(found.outline, found.flat, turn, strip);
                // A step through the strips that visits each one once.
                const grown = nestGrow(strips, strip, gap);
                var step = max(1, round(0.38 * size(grown.strips)));
                while (nestDivisor(step, size(grown.strips)) > 1)
                    step += 1;
                all = append(all, { "turn" : turn, "step" : step, "w" : turn % 2 == 0 ? found.flat.w : found.flat.h, "h" : turn % 2 == 0 ? found.flat.h : found.flat.w,
                            "strips" : strips, "grown" : grown, "area" : size(all) == 0 ? nestArea(strips) : all[0].area });       // rounding must not make turns differ
            }
            shapes[rect.key] = all;
        }
    var rest = sort(rects, function(a, b)
        {
            const d = b.w * b.h - a.w * a.h;
            return d == 0 ? a.index - b.index : d;
        });
    const byLength = sort(rects, function(a, b)
        {
            const d = max(b.w, b.h) - max(a.w, a.h);
            return d == 0 ? a.index - b.index : d;
        });
    var placed = [];
    var sheet = 0;
    var seed = 1;
    while (size(rest) > 0)
    {
        var best = undefined;
        const tries = max(2, min(120, floor(NEST_TRIES / size(rest))));
        for (var i = 0; i < tries; i += 1)
        {
            var order = rest;
            var aim = { "x" : 1, "y" : 0, "w" : 1, "h" : 1, "vary" : false };
            if (i == 1)
                aim = { "x" : 0.02, "y" : 1, "w" : 1, "h" : 1, "vary" : false };
            else if (i == 2 || i == 3)
                aim.w = 0.5;
            else if (i > 3)
            {
                seed = nestRandom(seed);
                const x = seed / 2147483647;
                seed = nestRandom(seed);
                const y = seed / 2147483647;
                aim = { "x" : max(0.02, x * x), "y" : y * y, "w" : 1, "h" : 1, "vary" : true };
            }
            if (i % 2 == 1 && i > 1)
            {
                // The same parts by length instead of area.
                var left = {};
                for (var rect in rest)
                    left[rect.index] = true;
                order = filter(byLength, function(rect) { return left[rect.index] == true; });
            }
            const result = nestFillSheet(order, shapes, width, height, strip, aim, seed);
            seed = result.seed;
            if (best == undefined || result.area > best.area * (1 + 1e-9) ||
                (result.area > best.area * (1 - 1e-9) && nestEnd(result.placed, width, height).strip > nestEnd(best.placed, width, height).strip))
                best = result;
        }
        if (size(best.placed) == 0)
            break;
        for (var p in best.placed)
            placed = append(placed, mergeMaps(p, { "sheet" : sheet }));
        sheet += 1;
        rest = sort(best.rest, function(a, b)
            {
                const d = b.w * b.h - a.w * a.h;
                return d == 0 ? a.index - b.index : d;
            });
    }
    return { "placed" : placed, "missing" : size(rest) };
}

// The area of strips, in strips of one micrometre.
function nestArea(strips is array) returns number
{
    var area = 0;
    for (var row in strips)
        for (var s in row)
            area += s[1] - s[0];
    return area;
}

// How many sheets a layout takes, and the biggest clean strip left on the last one: to the right of the
// parts over the full height, or above them over the full width.
function nestEnd(lying is array, width is number, height is number) returns map
{
    var sheets = 0;
    var x = 0;
    var y = 0;
    for (var p in lying)
    {
        if (p.sheet + 1 > sheets)
        {
            x = 0;
            y = 0;
        }
        sheets = max(sheets, p.sheet + 1);
        if (p.sheet + 1 == sheets)
        {
            x = max(x, p.x + p.w);
            y = max(y, p.y + p.h);
        }
    }
    return { "sheets" : sheets, "strip" : max((width - x) * height, (height - y) * width) };
}

// True when layout a is better than b: fewer parts left out, then fewer sheets, then a bigger strip left over.
export function nestBetter(a is map, b is map, width is number, height is number) returns boolean
{
    if (a.missing != b.missing)
        return a.missing < b.missing;
    const ea = nestEnd(a.placed, width, height);
    const eb = nestEnd(b.placed, width, height);
    return ea.sheets == eb.sheets ? ea.strip > eb.strip : ea.sheets < eb.sheets;
}
