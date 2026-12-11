FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "bb611c2625b5d94d08d3a7e7"); // nestCommon.fs

// Nest: parts' outlines as seen from above, and sliding parts together by them.

// ---- outlines, and sliding parts together by them ----
//
// An outline is the part's edges seen from above, as straight pieces in the part's flat frame
// (micrometres). Each piece has a pad: how far the real edge may bulge past it. Two pieces must stay the
// distance plus both pads apart, so real parts are never closer than the distance.

// The segments of one edge: { points, pad }, or a pad of undefined when it is too curved to follow.
function nestEdgePoints(context is Context, edge is Query, flat is Transform, straight is boolean) returns map
{
    var n = straight ? 1 : 8;
    while (true)
    {
        // Every second point is only used to see how far the edge bulges past the piece.
        const parameters = straight ? [0, 1] : mapArray(nestCount(2 * n + 1), function(i) { return i / (2 * n); });
        // Written out in plain numbers: this runs for every point of every edge.
        const m = flat.linear;
        const x0 = flat.translation[0] / meter;
        const y0 = flat.translation[1] / meter;
        var z = undefined;      // micrometres above the bottom, at the first point
        var points = [];
        for (var l in evEdgeTangentLines(context, { "edge" : edge, "parameters" : parameters }))
        {
            const x = l.origin[0].value;
            const y = l.origin[1].value;
            if (z == undefined)
                z = 1e6 * (m[2][0] * x + m[2][1] * y + m[2][2] * l.origin[2].value + flat.translation[2] / meter);
            points = append(points, [1e6 * (m[0][0] * x + m[0][1] * y + m[0][2] * l.origin[2].value + x0), 1e6 * (m[1][0] * x + m[1][1] * y + m[1][2] * l.origin[2].value + y0)]);
        }
        if (straight)
            return { "points" : points, "pad" : 0, "z" : z };
        var sag = 0;
        var kept = [points[0]];
        for (var i = 0; i < n; i += 1)
        {
            const a = points[2 * i];
            const b = points[2 * i + 2];
            sag = max(sag, nestPointToPiece(points[2 * i + 1], a, b));
            kept = append(kept, b);
        }
        if (sag <= NEST_SAG || n >= 256)
            return { "points" : kept, "pad" : sag > 20 * NEST_SAG ? undefined : (sag < 0.01 ? 0 : 1.5 * sag), "z" : z, "center" : nestArcCenter(points) };
        n = min(256, max(n + 2, ceil(1.02 * n * sqrt(sag / NEST_SAG))));       // the bulge shrinks with n squared
    }
}

// The centre of the circle all the points lie on (within 1 micrometre), as seen from above, or undefined.
// A circle seen at a slant is an ellipse, so only arcs lying flat are found.
function nestArcCenter(points is array)
{
    // A third of the way apart, as a closed edge ends where it starts.
    const a = points[0];
    const b = points[floor(size(points) / 3)];
    const c = points[floor(2 * size(points) / 3)];
    const d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1]));
    if (abs(d) < 1e-9)
        return undefined;
    const sa = a[0] * a[0] + a[1] * a[1];
    const sb = b[0] * b[0] + b[1] * b[1];
    const sc = c[0] * c[0] + c[1] * c[1];
    const x = (sa * (b[1] - c[1]) + sb * (c[1] - a[1]) + sc * (a[1] - b[1])) / d;
    const y = (sa * (c[0] - b[0]) + sb * (a[0] - c[0]) + sc * (b[0] - a[0])) / d;
    const r = sqrt((a[0] - x) ^ 2 + (a[1] - y) ^ 2);
    if (r > 1e7)
        return undefined;       // over 10 m: as good as straight
    for (var p in points)
        if (abs(sqrt((p[0] - x) ^ 2 + (p[1] - y) ^ 2) - r) > 1)
            return undefined;
    return [x, y];
}

function nestPointToPiece(p is array, a is array, b is array) returns number
{
    const dx = b[0] - a[0];
    const dy = b[1] - a[1];
    const l = dx * dx + dy * dy;
    const t = l < 1e-6 ? 0 : clamp(((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l, 0, 1);
    return sqrt((a[0] + t * dx - p[0]) ^ 2 + (a[1] + t * dy - p[1]) ^ 2);
}

// True when the part's silhouette is made of edges only. It is not when a curved face turns over
// (a round side, a ball), because the outermost points then lie inside the face.
function nestEdgesBound(context is Context, body is Query, flat is Transform) returns boolean
{
    const faces = qOwnedByBody(body, EntityType.FACE);
    var parameters = [];
    for (var u in [0, 0.25, 0.5, 0.75, 1])
        for (var v in [0, 0.25, 0.5, 0.75, 1])
            parameters = append(parameters, vector(u, v));
    for (var face in evaluateQuery(context, qSubtraction(faces, qGeometry(faces, GeometryType.PLANE))))
    {
        var low = 0;
        var high = 0;
        for (var tangent in evFaceTangentPlanes(context, { "face" : face, "parameters" : parameters }))
        {
            const z = (flat.linear * tangent.normal)[2];
            low = min(low, z);
            high = max(high, z);
        }
        if (low < -1e-4 && high > 1e-4)
            return false;
    }
    return true;
}

export function nestPointKey(x is number, y is number) returns string
{
    return round(x / 5) ~ "," ~ round(y / 5);
}

// A point already known within 5 micrometres of p, or p.
function nestSnap(known is map, p is array) returns array
{
    const kx = round(p[0] / 5);
    const ky = round(p[1] / 5);
    for (var dx in [0, -1, 1])
        for (var dy in [0, -1, 1])
        {
            const q = known[(kx + dx) ~ "," ~ (ky + dy)];
            if (q != undefined && abs(q[0] - p[0]) <= 5 && abs(q[1] - p[1]) <= 5)
                return q;
        }
    return p;
}

// The outline of a part: { pieces : [[x1, y1, x2, y2, pad, arc]], pad, plain, loop, all, levels, centers,
// curvePad }. "plain" marks a plain rectangle, "loop" pieces that are one counterclockwise loop. "arc" is the
// piece's index in "centers" when it is a chord of a flat arc, else -1; "curvePad" is the pad of the other curves.
export function nestOutline(context is Context, body is Query, flat is map) returns map
{
    const w = flat.w;
    const h = flat.h;
    const rectangle = { "pieces" : [[0, 0, w, 0, 0], [w, 0, w, h, 0], [w, h, 0, h, 0], [0, h, 0, 0, 0]], "pad" : 0, "plain" : true, "loop" : true };
    if (!nestEdgesBound(context, body, flat.transform))
        return rectangle;
    const edges = qOwnedByBody(body, EntityType.EDGE);
    const lines = qGeometry(edges, GeometryType.LINE);
    var pieces = [];
    var known = {};     // the points so far, by key
    var levels = [];
    var seen = {};
    var pad = 0;
    var centers = [];
    var curvePad = 0;
    for (var straight in [true, false])
        for (var edge in evaluateQuery(context, straight ? lines : qSubtraction(edges, lines)))
        {
            const found = nestEdgePoints(context, edge, flat.transform, straight);
            if (found.pad == undefined)
                return rectangle;
            var arc = -1;
            if (found.center != undefined)
            {
                arc = size(centers);
                centers = append(centers, found.center);
            }
            else
                curvePad = max(curvePad, found.pad);
            for (var i = 0; i + 1 < size(found.points); i += 1)
            {
                // Ends within 5 micrometres are one point, even across a step of the point keys.
                const a = nestSnap(known, found.points[i]);
                const b = nestSnap(known, found.points[i + 1]);
                const ka = nestPointKey(a[0], a[1]);
                const kb = nestPointKey(b[0], b[1]);
                known[ka] = a;
                known[kb] = b;
                if (ka == kb)
                    continue;       // an upright edge
                // The same edge at the top and the bottom is kept once. "levels" notes where it was seen:
                // 1 at the bottom, 2 at the top, 3 both (a hole through the part, not a pocket).
                const level = found.z < NEST_SAME_THICKNESS ? 1 : (found.z > flat.t - NEST_SAME_THICKNESS ? 2 : 0);
                const key = seen[kb ~ ";" ~ ka] != undefined ? kb ~ ";" ~ ka : ka ~ ";" ~ kb;
                if (seen[key] != undefined)
                {
                    levels[seen[key]] = levels[seen[key]] == level ? level : (levels[seen[key]] + level == 3 ? 3 : max(levels[seen[key]], level));
                    continue;
                }
                seen[key] = size(pieces);
                levels = append(levels, level);
                pieces = append(pieces, [a[0], a[1], b[0], b[1], found.pad, arc]);
            }
            pad = max(pad, found.pad);
        }
    const all = pieces;
    const outer = nestOuter(pieces);
    pieces = outer.pieces;
    var isPlain = true;
    for (var p in pieces)
    {
        const x = p[0] + p[2];
        const y = p[1] + p[3];
        isPlain = isPlain && p[4] == 0 && ((abs(p[0] - p[2]) < NEST_TOLERANCE && (x < 2 * NEST_TOLERANCE || x > 2 * w - 2 * NEST_TOLERANCE)) ||
                (abs(p[1] - p[3]) < NEST_TOLERANCE && (y < 2 * NEST_TOLERANCE || y > 2 * h - 2 * NEST_TOLERANCE)));
    }
    const more = { "all" : all, "levels" : levels, "centers" : centers, "curvePad" : curvePad };
    return isPlain ? mergeMaps(rectangle, mergeMaps(more, { "pad" : pad })) : mergeMaps(more, { "pieces" : pieces, "pad" : pad, "plain" : false, "loop" : outer.loop });
}

// Groups of pieces joined end to end: { members, simple, x0, y0, x1, y1 }. "simple" marks a group in which
// every point joins exactly two pieces.
export function nestGroups(pieces is array) returns array
{
    var at = {};        // the pieces at each point
    for (var i = 0; i < size(pieces); i += 1)
        for (var k in [nestPointKey(pieces[i][0], pieces[i][1]), nestPointKey(pieces[i][2], pieces[i][3])])
            at[k] = append(at[k] == undefined ? [] : at[k], i);
    var group = makeArray(size(pieces), undefined);
    var groups = [];
    for (var i = 0; i < size(pieces); i += 1)
    {
        if (group[i] != undefined)
            continue;
        var g = { "members" : [i], "simple" : true, "x0" : 1e12, "y0" : 1e12, "x1" : -1e12, "y1" : -1e12 };
        group[i] = size(groups);
        for (var m = 0; m < size(g.members); m += 1)
        {
            const p = pieces[g.members[m]];
            g.x0 = min(g.x0, min(p[0], p[2]));
            g.x1 = max(g.x1, max(p[0], p[2]));
            g.y0 = min(g.y0, min(p[1], p[3]));
            g.y1 = max(g.y1, max(p[1], p[3]));
            for (var k in [nestPointKey(p[0], p[1]), nestPointKey(p[2], p[3])])
            {
                g.simple = g.simple && size(at[k]) == 2;
                for (var j in at[k])
                    if (group[j] == undefined)
                    {
                        group[j] = size(groups);
                        g.members = append(g.members, j);
                    }
            }
        }
        groups = append(groups, g);
    }
    return groups;
}

// Leaves out holes and pockets: groups of joined pieces that lie inside the outermost group, when that
// is a simple loop. Returns { pieces, loop }.
function nestOuter(pieces is array) returns map
{
    const groups = nestGroups(pieces);
    var outer = 0;
    for (var i = 1; i < size(groups); i += 1)
        if ((groups[i].x1 - groups[i].x0) * (groups[i].y1 - groups[i].y0) > (groups[outer].x1 - groups[outer].x0) * (groups[outer].y1 - groups[outer].y0))
            outer = i;
    if (!groups[outer].simple)
        return { "pieces" : pieces, "loop" : false };
    const loop = nestWalk(mapArray(groups[outer].members, function(m) { return pieces[m]; }));
    var kept = loop;
    for (var i = 0; i < size(groups); i += 1)
        if (i != outer && !nestGroupInside(groups[i], mapArray(groups[i].members, function(m) { return pieces[m]; }), loop))
            kept = concatenateArrays([kept, mapArray(groups[i].members, function(m) { return pieces[m]; })]);
    return { "pieces" : kept, "loop" : size(kept) == size(loop) };
}

// The pieces of a simple loop in order, counterclockwise.
export function nestWalk(pieces is array) returns array
{
    var at = {};
    for (var i = 0; i < size(pieces); i += 1)
        for (var k in [nestPointKey(pieces[i][0], pieces[i][1]), nestPointKey(pieces[i][2], pieces[i][3])])
            at[k] = append(at[k] == undefined ? [] : at[k], i);
    var walk = [];
    var area = 0;
    var i = 0;
    var p = pieces[0];
    for (var n = 0; n < size(pieces); n += 1)
    {
        walk = append(walk, p);
        area += p[0] * p[3] - p[2] * p[1];
        const k = nestPointKey(p[2], p[3]);
        i = at[k][0] == i ? at[k][1] : at[k][0];
        p = pieces[i];
        if (nestPointKey(p[0], p[1]) != k)
            p = nestFlip(p);
    }
    return area > 0 ? walk : mapArray(walk, function(q) { return nestFlip(q); });
}

// A piece the other way round.
export function nestFlip(p is array) returns array
{
    return size(p) > 5 ? [p[2], p[3], p[0], p[1], p[4], p[5]] : [p[2], p[3], p[0], p[1], p[4]];
}

// True when the group lies inside the loop: none of its pieces touches a piece of the loop, and its first point
// is inside. (Not by the group's box: beside a slanted side, a hole's box can reach past the side.)
export function nestGroupInside(g is map, members is array, loop is array) returns boolean
{
    var near = [];
    for (var p in loop)
        if (max(p[0], p[2]) >= g.x0 && min(p[0], p[2]) <= g.x1 && max(p[1], p[3]) >= g.y0 && min(p[1], p[3]) <= g.y1)
            near = append(near, p);
    for (var q in members)
        for (var p in near)
            if (nestPiecesTouch(p, q))
                return false;
    const x = members[0][0];
    const y = members[0][1];
    var inside = false;
    for (var p in loop)
        if ((p[1] > y) != (p[3] > y) && x < p[0] + (y - p[1]) / (p[3] - p[1]) * (p[2] - p[0]))
            inside = !inside;
    return inside;
}

// True when two pieces cross or touch.
function nestPiecesTouch(p is array, q is array) returns boolean
{
    if (max(p[0], p[2]) < min(q[0], q[2]) || max(q[0], q[2]) < min(p[0], p[2]) || max(p[1], p[3]) < min(q[1], q[3]) || max(q[1], q[3]) < min(p[1], p[3]))
        return false;
    const a = (p[2] - p[0]) * (q[1] - p[1]) - (p[3] - p[1]) * (q[0] - p[0]);
    const b = (p[2] - p[0]) * (q[3] - p[1]) - (p[3] - p[1]) * (q[2] - p[0]);
    const c = (q[2] - q[0]) * (p[1] - q[1]) - (q[3] - q[1]) * (p[0] - q[0]);
    const d = (q[2] - q[0]) * (p[3] - q[1]) - (q[3] - q[1]) * (p[2] - q[0]);
    return a * b <= 0 && c * d <= 0;
}

// Pieces after a number of quarter turns, with the box's low corner still at the origin.
export function nestTurned(pieces is array, flat is map, turn is number) returns array
{
    if (turn == 0)
        return pieces;
    const w = flat.w;
    const h = flat.h;
    var turned = [];
    for (var p in pieces)
    {
        if (turn == 1)
            turned = append(turned, [h - p[1], p[0], h - p[3], p[2], p[4]]);
        else if (turn == 2)
            turned = append(turned, [w - p[0], h - p[1], w - p[2], h - p[3], p[4]]);
        else
            turned = append(turned, [p[1], w - p[0], p[3], w - p[2], p[4]]);
    }
    return turned;
}

// An outline prepared for sliding along one axis, for a part turned by "turn" quarter turns. In pieces and
// points "a" runs along the slide and "c" across it: pieces [cLow, cHigh, aLow, aHigh, pad, length, highest
// a, lowest a] sorted by cLow, points [c, a, pad] sorted by c. Only the side that can touch is kept: facing
// down the slide for the part that moves ("front"), up for the one that stays ("back").
function nestProfile(outline is map, flat is map, turn is number, axis is number) returns map
{
    const turned = nestTurned(outline.pieces, flat, turn);
    var sides = [];
    for (var front in [true, false])
    {
        var pieces = [];
        var known = {};
        var points = [];
        for (var p in turned)
        {
            const a1 = axis == 0 ? p[0] : p[1];
            const c1 = axis == 0 ? p[1] : p[0];
            const a2 = axis == 0 ? p[2] : p[3];
            const c2 = axis == 0 ? p[3] : p[2];
            if (outline.loop)
            {
                // Counterclockwise, the outside lies to the right of a piece.
                const facing = axis == 0 ? c2 - c1 : c1 - c2;
                if (front ? facing >= 1e-3 : facing <= -1e-3)
                    continue;
            }
            const l = sqrt((a2 - a1) ^ 2 + (c2 - c1) ^ 2);
            pieces = append(pieces, c1 <= c2 ? [c1, c2, a1, a2, p[4], l, max(a1, a2), min(a1, a2)] : [c2, c1, a2, a1, p[4], l, max(a1, a2), min(a1, a2)]);
            for (var e in [[c1, a1], [c2, a2]])
            {
                const k = nestPointKey(e[0], e[1]);
                if (known[k] == undefined)
                {
                    known[k] = size(points);
                    points = append(points, [e[0], e[1], p[4]]);
                }
                else
                    points[known[k]][2] = max(points[known[k]][2], p[4]);
            }
        }
        sides = append(sides, {
                    "pieces" : sort(pieces, function(a, b) { return a[0] - b[0]; }),
                    "points" : sort(points, function(a, b) { return a[0] - b[0]; }),
                    "pad" : outline.pad });
    }
    return { "front" : sides[0], "back" : sides[1] };
}

// How far along +a the zone within r of a piece reaches on the line across it at c (sign -1: along -a,
// with the sign flipped). Undefined when the line misses the zone.
function nestReach(p is array, c is number, r is number, sign is number)
{
    var best = undefined;
    const low = c - p[0];
    const high = c - p[1];
    if (abs(low) < r)
        best = sign * p[2] + sqrt(r * r - low * low);
    if (abs(high) < r)
    {
        const at = sign * p[3] + sqrt(r * r - high * high);
        if (best == undefined || at > best)
            best = at;
    }
    const dc = p[1] - p[0];
    if (dc > 1e-9)
    {
        // The piece itself, moved outwards by r.
        const da = sign * (p[3] - p[2]);
        const t = (low + da / p[5] * r) / dc;
        if (t >= 0 && t <= 1)
        {
            const at = sign * p[2] + t * da + dc / p[5] * r;
            if (best == undefined || at > best)
                best = at;
        }
    }
    return best;
}

// How far "mover" can slide towards lower a, at most "most", before it comes within the gap of "still".
// Both are { profile, a, c } with the position of their low corners.
function nestSlide(mover is map, still is map, gap is number, most is number) returns number
{
    var best = most;
    const front = mover.profile.front;
    const back = still.profile.back;
    const widest = gap + front.pad + back.pad;
    // Points of the one against pieces of the other, then the other way round.
    for (var sign in [1, -1])
    {
        const points = (sign == 1 ? front : back).points;
        const pieces = (sign == 1 ? back : front).pieces;
        const dc = sign * (mover.c - still.c);
        const da = mover.a - still.a;
        const n = size(pieces);
        if (n == 0)
            continue;
        var first = 0;
        for (var v in points)
        {
            const c = v[0] + dc;
            const low = c - widest;
            const high = c + widest;
            // Pieces that end below this point's reach end below every later point's reach too.
            while (first < n && pieces[first][1] <= low)
                first += 1;
            if (first == n)
                break;
            const a = sign * v[1] + da;
            const limit = a - widest - best;
            for (var i = first; i < n; i += 1)
            {
                const p = pieces[i];
                if (p[0] >= high)
                    break;
                if (p[1] <= low || (sign == 1 ? p[6] : -p[7]) <= limit)
                    continue;       // beside it, or too far away to matter
                const at = nestReach(p, c, gap + v[2] + p[4] - 0.5, sign);
                if (at == undefined)
                    continue;
                const s = a - at;
                if (s >= -1 && s < best)
                    best = max(s, 0);
            }
            if (best < 1)
                return 0;
        }
    }
    return best;
}

// How far part i can slide towards lower x (axis 0) or y (axis 1) from where it is now.
function nestFree(state is map, i is number, axis is number) returns number
{
    const across = 1 - axis;
    const me = state.parts[i];
    var near = [];
    for (var j = 0; j < size(state.parts); j += 1)
    {
        const other = state.parts[j];
        if (j == i || other.sheet != me.sheet || other.at[axis] >= me.at[axis] + me.dims[axis])
            continue;
        const apart = state.gap + me.pad + other.pad;
        if (other.at[across] < me.at[across] + me.dims[across] + apart && me.at[across] < other.at[across] + other.dims[across] + apart)
            near = append(near, { "j" : j, "bare" : me.at[axis] - other.at[axis] - other.dims[axis] - apart });
    }
    // The closest first, as they tend to decide.
    near = sort(near, function(a, b) { return a.bare - b.bare; });
    var free = me.at[axis];
    const mover = { "profile" : state.profiles[me.key ~ "/" ~ me.turn ~ "/" ~ axis], "a" : me.at[axis], "c" : me.at[across] };
    for (var n in near)
    {
        if (free < 1 || n.bare >= free)
            break;
        const other = state.parts[n.j];
        free = nestSlide(mover, { "profile" : state.profiles[other.key ~ "/" ~ other.turn ~ "/" ~ axis],
                    "a" : other.at[axis], "c" : other.at[across] }, state.gap, free);
    }
    return floor(free);
}

// Slides the parts left and down until nothing moves.
function nestSettle(state is map) returns map
{
    for (var pass = 0; pass < 6; pass += 1)
    {
        var moved = 0;
        for (var axis in [0, 1])
        {
            const order = sort(nestCount(size(state.parts)), function(i, j)
                {
                    const d = state.parts[i].at[axis] - state.parts[j].at[axis];
                    return d == 0 ? i - j : d;
                });
            for (var i in order)
            {
                const step = nestFree(state, i, axis);
                state.parts[i].at[axis] -= step;
                moved = max(moved, step);
            }
        }
        if (moved < 100)
            break;
    }
    return state;
}

// Slides packed parts together by their outlines. Parts are { key, sheet, x, y, w, h (as lying), turn };
// outlines are looked up by key: { outline, flat }. Returns the parts with new x and y.
export function nestCloseGaps(parts is array, outlines is map, gap is number) returns array
{
    var state = { "parts" : [], "profiles" : {}, "gap" : gap };
    for (var part in parts)
    {
        for (var axis in [0, 1])
        {
            const k = part.key ~ "/" ~ part.turn ~ "/" ~ axis;
            if (state.profiles[k] == undefined)
                state.profiles[k] = nestProfile(outlines[part.key].outline, outlines[part.key].flat, part.turn, axis);
        }
        state.parts = append(state.parts, { "key" : part.key, "sheet" : part.sheet, "at" : [part.x, part.y], "dims" : [part.w, part.h],
                    "turn" : part.turn, "pad" : outlines[part.key].outline.pad });
    }
    state = nestSettle(state);
    var result = parts;
    for (var i = 0; i < size(parts); i += 1)
    {
        result[i].x = state.parts[i].at[0];
        result[i].y = state.parts[i].at[1];
    }
    return result;
}
