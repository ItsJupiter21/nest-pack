FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");

// Nest: packing rectangles, and the free spots parked parts use.

// ---- packing rectangles ----

function nestOverlap(a is map, b is map) returns boolean
{
    return a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
}

function nestInside(a is map, b is map) returns boolean
{
    return a.x >= b.x && a.y >= b.y && a.x + a.w <= b.x + b.w && a.y + a.h <= b.y + b.h;
}

// Free rectangles (maximal, overlapping) left after a part takes "used". Untouched ones never lie
// inside each other, so only the cut pieces are checked.
function nestSplit(free is array, used is map) returns array
{
    var kept = [];
    var pieces = [];
    for (var f in free)
    {
        if (!nestOverlap(f, used))
        {
            kept = append(kept, f);
            continue;
        }
        if (used.x > f.x)
            pieces = append(pieces, { "x" : f.x, "y" : f.y, "w" : used.x - f.x, "h" : f.h });
        if (used.x + used.w < f.x + f.w)
            pieces = append(pieces, { "x" : used.x + used.w, "y" : f.y, "w" : f.x + f.w - used.x - used.w, "h" : f.h });
        if (used.y > f.y)
            pieces = append(pieces, { "x" : f.x, "y" : f.y, "w" : f.w, "h" : used.y - f.y });
        if (used.y + used.h < f.y + f.h)
            pieces = append(pieces, { "x" : f.x, "y" : used.y + used.h, "w" : f.w, "h" : f.y + f.h - used.y - used.h });
    }
    const untouched = size(kept);
    for (var i = 0; i < size(pieces); i += 1)
    {
        var drop = false;
        for (var j = 0; j < untouched && !drop; j += 1)
            drop = nestInside(pieces[i], kept[j]);
        for (var j = 0; j < size(pieces) && !drop; j += 1)
            drop = i != j && nestInside(pieces[i], pieces[j]) && (j < i || !nestInside(pieces[j], pieces[i]));
        if (!drop)
            kept = append(kept, pieces[i]);
    }
    return kept;
}

// The best spot for a w x h rectangle: least space left over on the tighter side.
export function nestSpot(free is array, w is number, h is number, lock is number)
{
    var best = undefined;
    for (var f in free)
        for (var turned in [false, true])
        {
            if ((lock == 1 && turned) || (lock == 2 && !turned))
                continue;
            const rw = turned ? h : w;
            const rh = turned ? w : h;
            if (rw > f.w || rh > f.h)
                continue;
            const short = min(f.w - rw, f.h - rh);
            const long = max(f.w - rw, f.h - rh);
            if (best == undefined || short < best.short || (short == best.short && long < best.long))
                best = { "x" : f.x, "y" : f.y, "w" : rw, "h" : rh, "turned" : turned, "short" : short, "long" : long };
        }
    return best;
}

// Packs rects { w, h, lock, ... } in the given order. Returns { sheets, extent, placed, missing }.
function nestPackOrder(rects is array, width is number, height is number, gap is number) returns map
{
    var sheets = [];
    var extents = [];
    var placed = [];
    var missing = 0;
    const empty = [{ "x" : 0, "y" : 0, "w" : width + gap, "h" : height + gap }];
    for (var rect in rects)
    {
        var spot = undefined;
        var at = 0;
        for (var s = 0; s < size(sheets) && spot == undefined; s += 1)
        {
            spot = nestSpot(sheets[s], rect.w + gap, rect.h + gap, rect.lock);
            at = s;
        }
        if (spot == undefined)
        {
            spot = nestSpot(empty, rect.w + gap, rect.h + gap, rect.lock);
            if (spot == undefined)
            {
                missing += 1;
                continue;
            }
            at = size(sheets);
            sheets = append(sheets, empty);
            extents = append(extents, 0);
        }
        sheets[at] = nestSplit(sheets[at], spot);
        extents[at] = max(extents[at], spot.x + spot.w);
        placed = append(placed, mergeMaps(rect, { "sheet" : at, "x" : spot.x, "y" : spot.y, "turned" : spot.turned }));
    }
    return { "sheets" : size(sheets), "placed" : placed, "missing" : missing,
            "extent" : size(sheets) == 0 ? 0 : extents[size(sheets) - 1] };
}

// Tries a few orders and keeps the one with the fewest sheets, then the shortest last sheet.
export function nestPack(rects is array, width is number, height is number, gap is number) returns map
{
    const keys = [
            function(r) { return r.w * r.h; },
            function(r) { return max(r.w, r.h); },
            function(r) { return min(r.w, r.h); },
            function(r) { return r.w + r.h; }];
    var best = undefined;
    for (var key in keys)
    {
        const order = sort(rects, function(a, b)
            {
                const d = key(b) - key(a);
                return d == 0 ? a.index - b.index : d;
            });
        const result = nestPackOrder(order, width, height, gap);
        if (best == undefined || result.missing < best.missing ||
            (result.missing == best.missing && (result.sheets < best.sheets ||
                    (result.sheets == best.sheets && result.extent < best.extent))))
            best = result;
    }
    return best;
}
