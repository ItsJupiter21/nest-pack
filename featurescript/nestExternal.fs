FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "bb611c2625b5d94d08d3a7e7"); // nestCommon.fs

// Nest: the External tab. The parts go out as text; a layout made elsewhere comes back.

// ---- the External tab: the parts go out as text, a layout made elsewhere comes back ----
//
// Export writes the parts as JSON for another layout tool; the layout it returns is pasted back as JSON
// and applied on every rebuild, with the same checks as Nest: a part that changed since the export,
// lies outside the margins or comes too close to another is parked with a warning. The format is in
// README.md ("External tab"). Each text box holds up to 100,000 characters (Onshape refuses a
// MaxLength of 1,000,000, and needs it written as a number, not a constant).

// ---- numbers as text ----

// A whole number's digits: FeatureScript writes large numbers as 1.2e+7.
export function nestWhole(n is number) returns string
{
    var a = abs(round(n));
    var text = "";
    while (a >= 10)
    {
        text = (a % 10) ~ text;
        a = floor(a / 10);
    }
    return (round(n) < 0 ? "-" : "") ~ a ~ text;
}

// A number with at most "digits" decimals (6 at most), as JSON text.
export function nestDecimal(value is number, digits is number) returns string
{
    const scale = 10 ^ digits;
    const n = round(value * scale);
    var f = abs(n) % scale;
    var d = digits;
    while (f != 0 && f % 10 == 0)
    {
        f = f / 10;
        d -= 1;
    }
    var decimals = f == 0 ? "" : "" ~ f;
    while (decimals != "" && length(decimals) < d)
        decimals = "0" ~ decimals;
    return (n < 0 ? "-" : "") ~ nestWhole(floor(abs(n) / scale)) ~ (decimals == "" ? "" : "." ~ decimals);
}

// Micrometres as millimetres.
export function nestMm(um is number) returns string
{
    return nestDecimal(um / 1000, 3);
}

// ---- a part's outline as it is: lines, arcs and splines ----
//
// Read from the faces lying flat at the part's bottom and top: one call per edge (two for a spline), far less
// than following every curve with points. Layout tools turn the exact edges into whatever polygons they need.

const NEST_NEAR = 5;        // micrometres: ends this close are one point

function nestNear(p is array, q is array) returns boolean
{
    return abs(p[0] - q[0]) <= NEST_NEAR && abs(p[1] - q[1]) <= NEST_NEAR;
}

// A point in the part's flat frame, seen from above, in micrometres.
function nestFlatPoint(flat is Transform, p is Vector) returns array
{
    const q = flat * p;
    return [q[0] / meter * 1e6, q[1] / meter * 1e6];
}

// A B-spline { degree, knots, points, weights, periodic } run the other way.
function nestReverseSpline(s is map) returns map
{
    const a = s.knots[0];
    const b = s.knots[size(s.knots) - 1];
    var r = s;
    r.knots = reverse(mapArray(s.knots, function(k) { return a + b - k; }));
    r.points = reverse(s.points);
    if (s.weights != undefined)
        r.weights = reverse(s.weights);
    return r;
}

// An edge lying flat, seen from above (micrometres): { points (five, from its start to its end), kind ("line", "arc" or
// "curve"), closed, spline (for a curve) }.
function nestFlatEdge(context is Context, edge is Query, flat is Transform, kind is string) returns map
{
    var points = [];
    for (var l in evEdgeTangentLines(context, { "edge" : edge, "parameters" : [0, 0.25, 0.5, 0.75, 1] }))
        points = append(points, nestFlatPoint(flat, l.origin));
    var result = { "points" : points, "kind" : kind, "closed" : nestNear(points[0], points[4]) };
    if (kind == "curve")
    {
        // The edge's own stretch of its curve, exact for splines and conics.
        const curve = evApproximateBSplineCurve(context, { "edge" : edge, "tolerance" : 1e-7 });
        var knots = [];
        for (var k in curve.knots)
            knots = append(knots, k);
        var spline = { "degree" : curve.degree, "knots" : knots, "points" : mapArray(curve.controlPoints, function(c) { return nestFlatPoint(flat, c); }),
            "periodic" : curve.isPeriodic == true };
        if (curve.isRational == true)
        {
            var weights = [];
            for (var w in curve.weights)
                weights = append(weights, w);
            spline.weights = weights;
        }
        if (!spline.periodic && !result.closed && !nestNear(spline.points[0], points[0]) && nestNear(spline.points[0], points[4]))
            spline = nestReverseSpline(spline);
        result.spline = spline;
    }
    return result;
}

function nestReverseEdge(e is map) returns map
{
    var r = e;
    r.points = reverse(e.points);
    if (e.spline != undefined)
        r.spline = nestReverseSpline(e.spline);
    return r;
}

// True when p lies inside the polygon (points [x, y]).
function nestInPolygon(p is array, polygon is array) returns boolean
{
    var inside = false;
    const n = size(polygon);
    for (var i = 0; i < n; i += 1)
    {
        const a = polygon[i];
        const b = polygon[(i + 1) % n];
        if ((a[1] > p[1]) != (b[1] > p[1]) && p[0] < a[0] + (p[1] - a[1]) * (b[0] - a[0]) / (b[1] - a[1]))
            inside = !inside;
    }
    return inside;
}

// A loop of edges in order: { edges, polygon (four points per edge), area (signed: positive counterclockwise), bounds }.
function nestLoopOf(chain is array) returns map
{
    var polygon = [];
    for (var e in chain)
        for (var k = 0; k < 4; k += 1)
            polygon = append(polygon, e.points[k]);
    var area = 0;
    var bounds = { "x0" : 1e12, "y0" : 1e12, "x1" : -1e12, "y1" : -1e12 };
    for (var i = 0; i < size(polygon); i += 1)
    {
        const a = polygon[i];
        const b = polygon[(i + 1) % size(polygon)];
        area += 0.5 * (a[0] * b[1] - b[0] * a[1]);
        bounds = { "x0" : min(bounds.x0, a[0]), "y0" : min(bounds.y0, a[1]), "x1" : max(bounds.x1, a[0]), "y1" : max(bounds.y1, a[1]) };
    }
    return { "edges" : chain, "polygon" : polygon, "area" : area, "bounds" : bounds };
}

// The loops of the faces lying flat at the bottom (or the top) of a part, largest first, or undefined when there are no such
// faces or their edges do not close into loops.
// The planar faces lying flat at the bottom (or the top) of a part.
function nestLevelFaces(context is Context, body is Query, flat is map, bottom is boolean) returns array
{
    var faces = [];
    for (var face in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
    {
        const p = evPlane(context, { "face" : face });
        const nz = (flat.transform.linear * p.normal)[2];
        const z = (flat.transform * p.origin)[2] / meter * 1e6;
        if (bottom ? (nz < -1 + 1e-9 && abs(z) < NEST_SAME_THICKNESS) : (nz > 1 - 1e-9 && abs(z - flat.t) < NEST_SAME_THICKNESS))
            faces = append(faces, face);
    }
    return faces;
}

// True when the faces lying flat at the bottom (or the top) reach the part's box on all four sides, within NEST_NEAR: else
// something between them sticks out further (a side rounded across the thickness, a lip), and their outline is too small.
function nestLevelReaches(context is Context, body is Query, flat is map, bottom is boolean) returns boolean
{
    return nestFacesReach(context, nestLevelFaces(context, body, flat, bottom), flat);
}

// True when the faces reach the part's box on all four sides, within NEST_NEAR.
function nestFacesReach(context is Context, faces is array, flat is map) returns boolean
{
    if (size(faces) == 0)
        return false;
    const back = inverse(flat.transform);
    const cs = coordSystem(back * (vector(0, 0, 0) * meter), back.linear * vector(1, 0, 0), back.linear * vector(0, 0, 1));
    const bb = evBox3d(context, { "topology" : qUnion(faces), "cSys" : cs, "tight" : true });
    const lo = bb.minCorner / meter * 1e6;
    const hi = bb.maxCorner / meter * 1e6;
    return lo[0] <= NEST_NEAR && lo[1] <= NEST_NEAR && hi[0] >= flat.w - NEST_NEAR && hi[1] >= flat.h - NEST_NEAR;
}

function nestLevelLoops(context is Context, body is Query, flat is map, bottom is boolean)
{
    return nestFacesLoops(context, nestLevelFaces(context, body, flat, bottom), flat);
}

// The loops of edges around faces lying flat, largest first (as nestLoopOf), or undefined when one doesn't close.
function nestFacesLoops(context is Context, faces is array, flat is map)
{
    if (size(faces) == 0)
        return undefined;
    const edges = qAdjacent(qUnion(faces), AdjacencyType.EDGE, EntityType.EDGE);
    const lines = evaluateQuery(context, qGeometry(edges, GeometryType.LINE));
    const arcs = evaluateQuery(context, qUnion([qGeometry(edges, GeometryType.ARC), qGeometry(edges, GeometryType.CIRCLE)]));
    var all = [];
    for (var edge in evaluateQuery(context, edges))
        all = append(all, nestFlatEdge(context, edge, flat.transform, isIn(edge, lines) ? "line" : (isIn(edge, arcs) ? "arc" : "curve")));
    // Edges joined end to end. "at" holds the open edges' ends by point key: [edge, 0 for its start or 1 for its end].
    var at = {};
    for (var i = 0; i < size(all); i += 1)
        if (!all[i].closed)
            for (var end in [0, 1])
            {
                const p = all[i].points[4 * end];
                const k = round(p[0] / 5) ~ "," ~ round(p[1] / 5);
                at[k] = append(at[k] == undefined ? [] : at[k], [i, end]);
            }
    var used = makeArray(size(all), false);
    var loops = [];
    for (var i = 0; i < size(all); i += 1)
    {
        if (used[i])
            continue;
        used[i] = true;
        var chain = [all[i]];
        const start = all[i].points[0];
        var end = all[i].points[4];
        while (!all[i].closed && !nestNear(end, start))
        {
            var next = undefined;
            const kx = round(end[0] / 5);
            const ky = round(end[1] / 5);
            for (var dx in [0, -1, 1])
                for (var dy in [0, -1, 1])
                    for (var c in (at[(kx + dx) ~ "," ~ (ky + dy)] == undefined ? [] : at[(kx + dx) ~ "," ~ (ky + dy)]))
                        if (next == undefined && !used[c[0]] && nestNear(all[c[0]].points[4 * c[1]], end))
                            next = c;
            if (next == undefined)
                return undefined;       // an open end
            used[next[0]] = true;
            const e = next[1] == 0 ? all[next[0]] : nestReverseEdge(all[next[0]]);
            chain = append(chain, e);
            end = e.points[4];
        }
        loops = append(loops, nestLoopOf(chain));
    }
    return sort(loops, function(a, b) { return abs(b.area) - abs(a.area); });
}

// True when the first loop holds all the others.
function nestLevelValid(loops) returns boolean
{
    if (loops == undefined || size(loops) == 0)
        return false;
    var fine = undefined;
    for (var i = 1; i < size(loops); i += 1)
        if (!nestInPolygon(loops[i].polygon[0], loops[0].polygon))
        {
            // Four points an edge cut inside a long arc: a hole near a curved side can lie outside that polygon and still
            // be inside the part (Jupiter's hook plates, 2026-12-10). Asked again of the arcs followed closely.
            if (fine == undefined)
                fine = nestFinePolygon(loops[0]);
            if (!nestInPolygon(loops[i].polygon[0], fine))
                return false;
        }
    return true;
}

// A loop's polygon with its arcs followed to within NEST_NEAR (its other edges as in "polygon").
function nestFinePolygon(loop is map) returns array
{
    var polygon = [];
    for (var e in loop.edges)
    {
        const arc = e.kind == "arc" ? nestArcOf(e) : undefined;
        if (arc == undefined)
        {
            for (var k = 0; k < 4; k += 1)
                polygon = append(polygon, e.points[k]);
            continue;
        }
        const step = 2 * acos(max(-1, 1 - NEST_NEAR / arc.r)) / radian;
        const n = min(2000, max(4, ceil(abs(arc.sweep) / step)));
        for (var k = 0; k < n; k += 1)
        {
            const t = (arc.start + arc.sweep * k / n) * radian;
            polygon = append(polygon, [arc.cx + arc.r * cos(t), arc.cy + arc.r * sin(t)]);
        }
    }
    return polygon;
}

// An arc edge as { cx, cy, r, start, sweep } (micrometres, radians; sweep positive counterclockwise), from its sampled points,
// or undefined when they lie on a line.
function nestArcOf(e is map)
{
    const a = e.points[0];
    const b = e.points[e.closed ? 1 : 2];
    const c = e.points[e.closed ? 2 : 4];
    const bx = b[0] - a[0];
    const by = b[1] - a[1];
    const cx = c[0] - a[0];
    const cy = c[1] - a[1];
    const d = 2 * (bx * cy - by * cx);
    if (abs(d) < 1e-9 * (bx * bx + by * by + cx * cx + cy * cy))
        return undefined;
    const ux = (cy * (bx * bx + by * by) - by * (cx * cx + cy * cy)) / d;
    const uy = (bx * (cx * cx + cy * cy) - cx * (bx * bx + by * by)) / d;
    const centre = [a[0] + ux, a[1] + uy];
    const angle = function(p) { return atan2(p[1] - centre[1], p[0] - centre[0]) / radian; };
    const turn = function(x) { return x - floor(x / (2 * PI)) * 2 * PI; };
    const start = angle(a);
    var sweep = 0;
    if (e.closed)
        sweep = d > 0 ? 2 * PI : -2 * PI;
    else
    {
        const ccw = turn(angle(e.points[4]) - start);
        sweep = turn(angle(e.points[2]) - start) < ccw ? ccw : ccw - 2 * PI;
    }
    return { "cx" : centre[0], "cy" : centre[1], "r" : sqrt(ux * ux + uy * uy), "start" : start, "sweep" : sweep };
}

// True when two holes, one in the bottom and one in the top, are the same hole through the part.
function nestLoopsOverlap(a is map, b is map) returns boolean
{
    if (a.bounds.x0 > b.bounds.x1 || b.bounds.x0 > a.bounds.x1 || a.bounds.y0 > b.bounds.y1 || b.bounds.y0 > a.bounds.y1)
        return false;
    if (abs(a.bounds.x0 - b.bounds.x0) <= NEST_NEAR && abs(a.bounds.y0 - b.bounds.y0) <= NEST_NEAR && abs(a.bounds.x1 - b.bounds.x1) <= NEST_NEAR &&
        abs(a.bounds.y1 - b.bounds.y1) <= NEST_NEAR)
        return true;
    return nestInPolygon(a.polygon[0], b.polygon) || nestInPolygon(b.polygon[0], a.polygon);
}

// The bulge of the arc from a through m, its middle, to b: tan(sweep / 4), positive counterclockwise.
function nestBulge(a is array, m is array, b is array) returns number
{
    const dx = b[0] - a[0];
    const dy = b[1] - a[1];
    const chord = sqrt(dx * dx + dy * dy);
    const left = (dx * (m[1] - a[1]) - dy * (m[0] - a[0])) / chord;     // how far m lies left of the chord
    return -2 * left / chord;
}

// A loop as entries [x, y, edge] (micrometres): each starts a piece that runs to the next entry's point, or back to its own
// for a loop of one piece. edge is 0 for a straight piece, a bulge for an arc, or a B-spline map. Counterclockwise or not.
function nestEntries(loop is map, counterclockwise is boolean) returns array
{
    var chain = loop.edges;
    if ((loop.area > 0) != counterclockwise)
        chain = mapArray(reverse(chain), function(e) { return nestReverseEdge(e); });
    var entries = [];
    for (var e in chain)
    {
        const p = e.points;
        if (e.kind == "line")
            entries = append(entries, [p[0][0], p[0][1], 0]);
        else if (e.kind == "arc" && e.closed)
            entries = concatenateArrays([entries, [[p[0][0], p[0][1], nestBulge(p[0], p[1], p[2])], [p[2][0], p[2][1], nestBulge(p[2], p[3], p[4])]]]);
        else if (e.kind == "arc")
            entries = append(entries, [p[0][0], p[0][1], nestBulge(p[0], p[2], p[4])]);
        else
            entries = append(entries, [p[0][0], p[0][1], e.spline]);
    }
    return entries;
}

// A part's outline seen from above, exactly: { outer, holes, exact }, as entries (nestEntries), the outer loop
// counterclockwise and every hole through the part clockwise. The larger of the bottom's and the top's outlines is the
// outline, when it holds the other; otherwise, or for a part without such faces, it is the part's rectangle.
// cutId: an id to cut a copy of the part with (in a feature's body: Sheet layout), or undefined (in editing logic: Export).
export function nestShape(context is Context, body is Query, flat is map, cutId) returns map
{
    const rectangle = { "outer" : [[0, 0, 0], [flat.w, 0, 0], [flat.w, flat.h, 0], [0, flat.h, 0]], "holes" : [], "exact" : false };
    const levels = [nestLevelLoops(context, body, flat, true), nestLevelLoops(context, body, flat, false)];
    const valid = [nestLevelValid(levels[0]), nestLevelValid(levels[1])];
    if (!valid[0] && !valid[1])
        return rectangle;
    var at = valid[0] ? 0 : 1;
    if (valid[0] && valid[1])
    {
        at = abs(levels[1][0].area) > abs(levels[0][0].area) ? 1 : 0;
        const big = levels[at][0].bounds;
        const small = levels[1 - at][0].bounds;
        if (small.x0 < big.x0 - NEST_NEAR || small.y0 < big.y0 - NEST_NEAR || small.x1 > big.x1 + NEST_NEAR || small.y1 > big.y1 + NEST_NEAR)
            return rectangle;
    }
    // A side that sticks out between the bottom and the top (a side whose top and bottom edges are rounded over: Jupiter's
    // 53-01-08, 2026-12-10, 1/16" fillets) is in neither outline: the outline is the part's cut at half its thickness, or
    // its rectangle when that cut doesn't reach every side of the part either (a lip nearer one face) or can't be made.
    if (!nestLevelReaches(context, body, flat, at == 0))
    {
        const cut = cutId is Id ? nestCutShape(context, cutId, body, flat) : undefined;
        return cut == undefined ? rectangle : cut;
    }
    const loops = levels[at];
    const other = valid[1 - at] ? levels[1 - at] : [];
    var holes = [];
    for (var i = 1; i < size(loops); i += 1)
    {
        // A hole goes through when the other side has one there too; the narrower of the two is what is free.
        var hole = undefined;
        for (var j = 1; j < size(other) && hole == undefined; j += 1)
            if (nestLoopsOverlap(loops[i], other[j]))
                hole = abs(other[j].area) < abs(loops[i].area) ? other[j] : loops[i];
        // None there: the other side may be stepped or in pieces (Jupiter's 61-01-08, 2026-12-10: every hole was dropped), or
        // the hole may come out where the part is thinner. It goes through when nothing of the part lies straight above it.
        if (hole == undefined && nestHoleThrough(context, body, flat, loops[i]))
            hole = loops[i];
        if (hole != undefined)
            holes = append(holes, nestEntries(hole, false));
    }
    return { "outer" : nestEntries(loops[0], true), "holes" : holes, "exact" : true };
}

// The part's outline where a copy of it is cut at half its thickness, with every hole there that goes all the way through:
// { outer, holes, exact }, or undefined when the cut doesn't reach every side of the part's box. The copy goes again.
function nestCutShape(context is Context, id is Id, body is Query, flat is map)
{
    const back = inverse(flat.transform);
    const up = back.linear * vector(0, 0, 1);
    const made = qUnion([qCreatedBy(id + "copy", EntityType.BODY), qCreatedBy(id + "split", EntityType.BODY), qCreatedBy(id + "plane", EntityType.BODY)]);
    var shape = undefined;
    try silent
    {
        opPattern(context, id + "copy", { "entities" : body, "transforms" : [identityTransform()], "instanceNames" : ["cut"] });
        opPlane(context, id + "plane", { "plane" : plane(back * (vector(0, 0, flat.t / 2) / 1e6 * meter), up) });
        opSplitPart(context, id + "split", { "targets" : qCreatedBy(id + "copy", EntityType.BODY), "tool" : qCreatedBy(id + "plane", EntityType.FACE) });
        var faces = [];
        const pieces = qUnion([qCreatedBy(id + "copy", EntityType.BODY), qCreatedBy(id + "split", EntityType.BODY)]);
        for (var face in evaluateQuery(context, qGeometry(qOwnedByBody(pieces, EntityType.FACE), GeometryType.PLANE)))
        {
            const p = evPlane(context, { "face" : face });
            if ((flat.transform.linear * p.normal)[2] > 1 - 1e-9 && abs((flat.transform * p.origin)[2] / meter * 1e6 - flat.t / 2) < NEST_SAME_THICKNESS)
                faces = append(faces, face);
        }
        const loops = nestFacesLoops(context, faces, flat);
        if (nestLevelValid(loops) && nestFacesReach(context, faces, flat))
        {
            var holes = [];
            for (var i = 1; i < size(loops); i += 1)
                if (nestHoleThrough(context, body, flat, loops[i]))
                    holes = append(holes, nestEntries(loops[i], false));
            shape = { "outer" : nestEntries(loops[0], true), "holes" : holes, "exact" : true };
        }
    }
    try silent
    {
        opDeleteBodies(context, id + "gone", { "entities" : made });
    }
    return shape;
}

// True when a vertical line just inside a hole's loop misses the part: the hole goes all the way through.
function nestHoleThrough(context is Context, body is Query, flat is map, loop is map) returns boolean
{
    const poly = loop.polygon;
    const back = inverse(flat.transform);
    const up = back.linear * vector(0, 0, 1);
    for (var i = 0; i < size(poly); i += 1)
    {
        const a = poly[i];
        const b = poly[(i + 1) % size(poly)];
        const d = [b[0] - a[0], b[1] - a[1]];
        const len = sqrt(d[0] * d[0] + d[1] * d[1]);
        if (len < 4 * NEST_NEAR)
            continue;
        // 20 µm in from the middle of one side, on whichever side is the hole's
        const step = min(20, len / 4) / len;
        for (var sign in [1, -1])
        {
            const p = [(a[0] + b[0]) / 2 - sign * d[1] * step, (a[1] + b[1]) / 2 + sign * d[0] * step];
            if (nestInPolygon(p, poly))
            {
                const at = back * (vector(p[0], p[1], 0) / 1e6 * meter);
                return evDistance(context, { "side0" : body, "side1" : line(at, up) }).distance > 1e-7 * meter;
            }
        }
    }
    return false;
}

// True when the part is the same either side up, so a layout may turn it over: no top face was picked, and every face lies
// flat at its bottom or top or stands upright.
export function nestUpAny(context is Context, item is map, body is Query, flat is map) returns boolean
{
    if (!isQueryEmpty(context, item.topFace))
        return false;
    const faces = qOwnedByBody(body, EntityType.FACE);
    // (the sides standing straight up pass, found in one query: planes square to the sheet, upright cylinders, faces extruded
    // straight up. Only the rest is measured face by face, a few on a plate rather than every pocket wall: 43 ms a part was
    // most of a Sheet layout's reading of its layout, 2026-12-11)
    const up = inverse(flat.transform).linear * vector(0, 0, 1);
    const rest = qSubtraction(faces, qFacesParallelToDirection(faces, up));
    const planes = qGeometry(rest, GeometryType.PLANE);
    for (var face in evaluateQuery(context, planes))
    {
        const p = evPlane(context, { "face" : face });
        const nz = (flat.transform.linear * p.normal)[2];
        const z = (flat.transform * p.origin)[2] / meter * 1e6;
        if (abs(nz) > 1 - 1e-9 ? (abs(z) > NEST_SAME_THICKNESS && abs(z - flat.t) > NEST_SAME_THICKNESS) : abs(nz) > 1e-6)
            return false;
    }
    var parameters = [];
    for (var u in [0.1, 0.5, 0.9])
        for (var v in [0.1, 0.5, 0.9])
            parameters = append(parameters, vector(u, v));
    for (var face in evaluateQuery(context, qSubtraction(rest, planes)))
        for (var tangent in evFaceTangentPlanes(context, { "face" : face, "parameters" : parameters }))
            if (abs((flat.transform.linear * tangent.normal)[2]) > 1e-6)
                return false;
    return true;
}

// ---- the text ----

function nestSplineText(s is map) returns string
{
    var points = "";
    for (var p in s.points)
        points = points ~ (points == "" ? "" : ",") ~ nestMm(p[0]) ~ "," ~ nestMm(p[1]);
    // The curve's own stretch of knots (from knot "degree" to the degree-th from the end) becomes 0 to 1: the same curve,
    // and six decimals are enough. A periodic spline's helper knots then lie outside 0 to 1.
    const a = s.knots[s.degree];
    const b = s.knots[size(s.knots) - 1 - s.degree];
    var knots = "";
    for (var k in s.knots)
        knots = knots ~ (knots == "" ? "" : ",") ~ nestDecimal((k - a) / (b - a), 6);
    var weights = "";
    for (var w in (s.weights == undefined ? [] : s.weights))
        weights = weights ~ (weights == "" ? "" : ",") ~ nestDecimal(w, 6);
    return "{\"degree\":" ~ s.degree ~ ",\"knots\":[" ~ knots ~ "],\"points\":[" ~ points ~ "]" ~ (weights == "" ? "" : ",\"weights\":[" ~ weights ~ "]") ~
        (s.periodic ? ",\"periodic\":true" : "") ~ "}";
}

// Entries as flat x, y, edge values.
function nestEntriesText(entries is array) returns string
{
    var text = "";
    for (var e in entries)
        text = text ~ (text == "" ? "" : ",") ~ nestMm(e[0]) ~ "," ~ nestMm(e[1]) ~ "," ~ (e[2] is number ? nestDecimal(e[2], 6) : nestSplineText(e[2]));
    return "[" ~ text ~ "]";
}

/**
 * What a part is now, as its layout check holds it (README.md, "The check"): { area, numbers, check }. The numbers: its box
 * (micrometres), its footprint (hundredths of mm2), and the footprint's edges: how many, how long (micrometres), how far
 * their middle sits from the box's middle (micrometres, either way) and how they spread about it (thousandths of mm3: xx,
 * yy, xy). Moving a hole moves the edges' middle and spread, where the area stays. Two calls a part, where reading the
 * outline takes one an edge: Sheet layout measures this on every rebuild, the outline only when it exports.
 */
export function nestMeasure(context is Context, body is Query, flat is map) returns map
{
    const um = 1e-6 * meter;
    const faces = nestFootprintFaces(context, body, flat);
    var area = 0 * meter ^ 2;
    for (var face in faces)
        area += evArea(context, { "entities" : face });
    var numbers = [flat.w, flat.h, round(area / millimeter ^ 2 * 100)];
    const edges = size(faces) == 0 ? [] : evaluateQuery(context, qAdjacent(qUnion(faces), AdjacencyType.EDGE, EntityType.EDGE));
    if (size(edges) > 0)
    {
        // About the box's middle, in the part's flat frame: turning the part half a turn in its box changes none of these.
        const back = inverse(flat.transform);
        const middle = coordSystem(back * (vector(flat.w / 2, flat.h / 2, 0) * um), back.linear * vector(1, 0, 0), back.linear * vector(0, 0, 1));
        const m = evApproximateMassProperties(context, { "entities" : qUnion(edges), "density" : 1 * kilogram / meter, "referenceFrame" : middle });
        const spread = m.inertia.value;
        numbers = concatenateArrays([numbers, [size(edges), m.length / um, abs(m.centroid[0] / um), abs(m.centroid[1] / um),
                        spread[0][0] * 1e12, spread[1][1] * 1e12, spread[0][1] * 1e12]]);
    }
    numbers = mapArray(numbers, function(n) { return round(n); });
    var check = "";
    for (var n in numbers)
        check = check ~ (check == "" ? "" : ",") ~ nestWhole(n);
    return { "area" : numbers[2], "numbers" : numbers, "check" : check };
}

// nestMeasure for each part.
export function nestMeasures(context is Context, parts is array) returns array
{
    return mapArray(parts, function(part) { return nestMeasure(context, part.body, part.flat); });
}

/**
 * Whether a part is still what its check says: { same, full }. before: nestReadCheck's numbers; now: nestMeasure's.
 * same: nothing compared differs beyond rounding (moving or turning the part upstream is no change). full: the footprint's
 * edges were compared too; a check made before them has only the box and the footprint.
 */
function nestCheckSame(before is array, now is array) returns map
{
    if (!nestSameSize(before[0], before[1], before[2], { "w" : now[0], "h" : now[1] }, now[2]))
        return { "same" : false, "full" : false };
    if (size(before) < 10 || size(now) < 10)
        return { "same" : true, "full" : false };
    // A square part may lie a quarter turn round in its box: x and y swap, xy changes sign.
    const square = abs(now[0] - now[1]) <= NEST_TOLERANCE;
    const pair = function(a, b) { return square ? [min(abs(a), abs(b)), max(abs(a), abs(b))] : [a, b]; };
    const near = function(a, b, tolerance) { return abs(a - b) <= tolerance; };
    const middle = 5 + 1e-6 * max(now[0], now[1]);
    const spread = max(1, 1e-5 * max(abs(now[7]), abs(now[8])));
    const was = [pair(before[5], before[6]), pair(before[7], before[8])];
    const now2 = [pair(now[5], now[6]), pair(now[7], now[8])];
    const same = before[3] == now[3] && near(before[4], now[4], max(5, 1e-6 * now[4])) &&
        near(was[0][0], now2[0][0], middle) && near(was[0][1], now2[0][1], middle) &&
        near(was[1][0], now2[1][0], spread) && near(was[1][1], now2[1][1], spread) &&
        near(square ? abs(before[9]) : before[9], square ? abs(now[9]) : now[9], spread);
    return { "same" : same, "full" : true };
}

// True when a part's box (micrometres) and footprint (hundredths of mm2) are what they were, within rounding: moving or
// turning the source part upstream must not count as a change. An area of 0 or undefined is not compared.
function nestSameSize(w, h, area, flat is map, now is number) returns boolean
{
    return w is number && h is number && abs(w - flat.w) <= NEST_TOLERANCE && abs(h - flat.h) <= NEST_TOLERANCE &&
        (area == undefined || area == 0 || abs(area - now) <= max(2, area * 1e-6));
}

// A check from a layout, as numbers: 10 (nestMeasure), or 3 (box and footprint, from before the edges); else undefined.
function nestReadCheck(check)
{
    if (!(check is string) || !match(check, "-?[0-9]+(,-?[0-9]+)*").hasMatch)
        return undefined;
    const numbers = mapArray(splitByRegexp(check, ","), function(n) { return stringToNumber(n); });
    return size(numbers) == 10 || size(numbers) == 3 ? numbers : undefined;
}

/**
 * The parts and the settings as JSON for a layout tool, format "nest-layout 3" (README.md): { text, checks, areas }.
 * parts: { item, body, flat, lock } each, as from nestParts; ids: what each is called; measures: nestMeasures of the parts.
 * Settings go out as set: the tool keeps the distance and the margin itself.
 */
export function nestExportText(context is Context, definition is map, parts is array, ids is array, measures is array, cutId) returns map
{
    var text = "";
    var checks = [];
    var areas = [];
    for (var i = 0; i < size(parts); i += 1)
    {
        const part = parts[i];
        const shape = nestShape(context, part.body, part.flat, cutId is Id ? cutId + ("cut" ~ i) : undefined);
        const angles = nestAllowedAngles(part.lock);
        areas = append(areas, measures[i].area);
        checks = append(checks, measures[i].check);
        var holes = "";
        for (var hole in shape.holes)
            holes = holes ~ (holes == "" ? "" : ",") ~ nestEntriesText(hole);
        text = text ~ (i == 0 ? "" : ",") ~ "{\"id\":\"" ~ ids[i] ~ "\",\"copies\":" ~ part.item.copies ~ ",\"w\":" ~ nestMm(part.flat.w) ~
            ",\"h\":" ~ nestMm(part.flat.h) ~ ",\"t\":" ~ nestMm(part.flat.t) ~
            ",\"up\":\"" ~ (nestUpAny(context, part.item, part.body, part.flat) ? "any" : "fixed") ~ "\"" ~
            (angles == undefined ? "" : ",\"angles\":[" ~ angles[0] ~ "," ~ angles[1] ~ "]") ~ ",\"check\":\"" ~ checks[i] ~ "\"" ~
            ",\"outline\":" ~ nestEntriesText(shape.outer) ~ (holes == "" ? "" : ",\"holes\":[" ~ holes ~ "]") ~ "}";
    }
    const settings = "{\"sheet\":{\"width\":" ~ nestMm(nestUm(definition.width)) ~ ",\"height\":" ~ nestMm(nestUm(definition.height)) ~
        ",\"margin\":" ~ nestMm(nestUm(definition.margin)) ~ "},\"distance\":" ~ nestMm(nestUm(definition.distance)) ~
        ",\"grain\":\"" ~ (definition.grain == NestGrain.HEIGHT ? "height" : "width") ~ "\"}";
    return { "text" : "{\"format\":\"nest-layout 3\",\"units\":\"mm\",\"settings\":" ~ settings ~ ",\"parts\":[" ~ text ~ "]}",
            "checks" : checks, "areas" : areas };
}

// The name each part goes by in the exported text and the layout: its own name, made unique. Only for
// Export (editing logic): Onshape refuses getProperty while a feature rebuilds.
function nestIds(context is Context, parts is array) returns array
{
    var ids = [];
    var used = {};
    for (var part in parts)
    {
        var name = getProperty(context, { "entity" : part.body, "propertyType" : PropertyType.NAME });
        name = name is string && name != "" ? name : "Part";
        name = replace(replace(name, "\"", "'"), "[\\\\\\x00-\\x1f]", "/");
        var id = name;
        for (var n = 2; used[id] != undefined; n += 1)
            id = name ~ " (" ~ n ~ ")";
        used[id] = true;
        ids = append(ids, id);
    }
    return ids;
}

// The angles (degrees) a part may lie at: undefined for any.
function nestAllowedAngles(lock is number)
{
    return lock == 0 ? undefined : (lock == 1 ? [0, 180] : [90, 270]);
}

// The area a part stands on (hundredths of mm2): its faces lying flat on the bottom. It changes with the
// outline and with holes through the part, not with pockets.
function nestFootprint(context is Context, body is Query, flat is map) returns number
{
    var area = 0 * meter ^ 2;
    for (var face in nestFootprintFaces(context, body, flat))
        area += evArea(context, { "entities" : face });
    return round(area / millimeter ^ 2 * 100);
}

// The faces a part stands on: lying flat on the bottom.
function nestFootprintFaces(context is Context, body is Query, flat is map) returns array
{
    var faces = [];
    for (var face in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
    {
        const p = evPlane(context, { "face" : face });
        const normal = flat.transform.linear * p.normal;
        if (normal[2] < -1 + 1e-9 && abs((flat.transform * p.origin)[2] / meter) < 1e-5)
            faces = append(faces, face);
    }
    return faces;
}

// The parts as JSON for a layout tool, and their sizes as exported: { text, sizes }.
export function nestExport(context is Context, definition is map) returns map
{
    var parts = [];
    for (var item in nestItems(context, definition).items)
    {
        // As the part lies in its Part Studio (Sheet layout does the same): the layout tool turns it.
        const flat = nestFlat(context, mergeMaps(item, { "asDrawn" : true }));
        if (flat.error == undefined)
            parts = append(parts, { "item" : item, "body" : evaluateQuery(context, item.part)[0], "flat" : flat, "lock" : nestLock(item, definition.grain) });
    }
    const ids = nestIds(context, parts);
    const exported = nestExportText(context, definition, parts, ids, nestMeasures(context, parts), undefined);
    var sizes = [];
    for (var i = 0; i < size(parts); i += 1)
        sizes = append(sizes, { "exportedId" : ids[i], "exportedPart" : parts[i].body, "exportedW" : parts[i].flat.w, "exportedH" : parts[i].flat.h,
                    "exportedArea" : exported.areas[i], "exportedAsDrawn" : true });
    return { "text" : exported.text, "sizes" : sizes };
}

/**
 * Fills "Exported parts" when Export is pressed.
 */
export function nestExternalEditLogic(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean,
    specifiedParameters is map, hiddenQueries is Query, clickedButton is string) returns map
{
    if (clickedButton != "exportParts")
        return definition;
    const exported = nestExport(context, definition);
    // The box holds 100,000 characters: a longer export leaves it empty, and the feature says so (Sheet layout has no limit).
    definition.forTool = length(exported.text) <= 100000 ? exported.text : "";
    definition.exported = exported.sizes;
    return definition;
}

function nestNumber(value, what is string) returns number
{
    if (!(value is number) || abs(value) > 1e9)
        throw regenError("In the layout, " ~ what ~ " needs to be a number.", ["layout"]);
    return value;
}

// The layout's JSON: its list of placements, and the settings it was made for when it says.
export function nestParseLayout(text is string) returns map
{
    var data = undefined;
    try silent
    {
        data = parseJson(text);
    }
    if (data == undefined)
        throw regenError("The layout is not valid JSON. Paste the layout tool's whole answer.", ["layout"]);
    const list = data is array ? data : (data is map ? data.placements : undefined);
    if (!(list is array))
        throw regenError("The layout needs a \"placements\" list.", ["layout"]);
    return { "placements" : list, "settings" : data is map ? data.settings : undefined };
}

// True when the layout says it was made for other settings than the dialog's.
function nestOtherSettings(definition is map, settings) returns boolean
{
    if (!(settings is map))
        return false;
    const near = function(value, length) { return value is number && abs(value * 1000 - nestUm(length)) <= NEST_TOLERANCE; };
    const sheet = settings.sheet is map ? settings.sheet : {};
    return !(near(sheet.width, definition.width) && near(sheet.height, definition.height) && near(sheet.margin, definition.margin) &&
            near(settings.distance, definition.distance));
}

/**
 * A parsed layout (nestParseLayout) as placements for nestPlace: { placements, changed, otherSettings, fits }. ids: what each
 * part is called. measures: nestMeasures of the parts, or undefined to skip the checks; a placement whose "check" is
 * missing or differs (nestCheckSame) is left out and its id listed in "changed". "fits": the layout places every copy
 * of every part, each still what its full check says, on these settings: nothing to lay out again. Throws for a layout
 * that cannot be read.
 */
export function nestLayoutPlacements(context is Context, definition is map, layout is map, parts is array, ids is array, measures) returns map
{
    var index = {};
    for (var i = 0; i < size(parts); i += 1)
        index[ids[i]] = i;
    var used = {};
    var next = makeArray(size(parts), 0);
    var placements = [];
    var changed = [];
    var full = true;
    for (var e in layout.placements)
    {
        if (!(e is map) || !(e.id is string))
            throw regenError("Every placement in the layout needs an \"id\".", ["layout"]);
        const i = index[e.id];
        if (i == undefined)
            throw regenError("The layout places \"" ~ e.id ~ "\", which is not one of the parts. Export again.", ["layout"]);
        const part = parts[i];
        var copy = e.copy;
        if (copy == undefined)
        {
            while (used[e.id ~ "/" ~ next[i]] == true)
                next[i] += 1;
            copy = next[i];
        }
        if (!(copy is number) || copy < 0 || copy != round(copy) || copy >= part.item.copies)
            throw regenError("The layout places copy " ~ copy ~ " of \"" ~ e.id ~ "\", which has " ~ part.item.copies ~
                        (part.item.copies == 1 ? " copy" : " copies") ~ ", numbered from 0.", ["layout"]);
        if (used[e.id ~ "/" ~ copy] == true)
            throw regenError("The layout places copy " ~ copy ~ " of \"" ~ e.id ~ "\" twice.", ["layout"]);
        used[e.id ~ "/" ~ copy] = true;
        if (measures != undefined)
        {
            const before = nestReadCheck(e.check);
            const same = before == undefined ? { "same" : false, "full" : false } : nestCheckSame(before, measures[i].numbers);
            full = full && same.full;
            if (!same.same)
            {
                if (!isIn(e.id, changed))
                    changed = append(changed, e.id);
                continue;
            }
        }
        const sheet = e.sheet == undefined ? 0 : nestNumber(e.sheet, "\"sheet\"");
        if (sheet < 0 || sheet != round(sheet))
            throw regenError("In the layout, \"sheet\" counts from 0.", ["layout"]);
        const x = nestNumber(e.x, "\"x\"");
        const y = nestNumber(e.y, "\"y\"");
        const angle = e.angle == undefined ? 0 : nestNumber(e.angle, "\"angle\"");
        const allowed = nestAllowedAngles(part.lock);
        if (allowed != undefined)
        {
            const a = angle - 180 * floor(angle / 180 + 1e-9);
            if (abs(a - allowed[0]) > 1e-6 && abs(a - allowed[0] - 180) > 1e-6)
                throw regenError("\"" ~ e.id ~ "\" keeps its grain, so it may only lie at " ~ allowed[0] ~ " or " ~ allowed[1] ~ " degrees.", ["layout"]);
        }
        if (e.flip != undefined && !(e.flip is boolean))
            throw regenError("In the layout, \"flip\" is true or false.", ["layout"]);
        if (e.flip == true && !nestUpAny(context, part.item, part.body, part.flat))
            throw regenError("\"" ~ e.id ~ "\" has a side that has to face up, so it cannot be turned over.", ["layout"], part.body);
        placements = append(placements, { "placedPart" : part.body, "copy" : copy, "sheet" : sheet, "x" : x * 1000, "y" : y * 1000,
                    "angle" : angle * 1000, "w" : part.flat.w, "h" : part.flat.h, "lock" : part.lock, "flip" : e.flip == true });
    }
    const otherSettings = nestOtherSettings(definition, layout.settings);
    var every = true;
    for (var i = 0; i < size(parts); i += 1)
        for (var k = 0; k < parts[i].item.copies; k += 1)
            every = every && used[ids[i] ~ "/" ~ k] == true;
    return { "placements" : placements, "changed" : changed, "otherSettings" : otherSettings,
            "fits" : measures != undefined && full && every && size(changed) == 0 && !otherSettings };
}

// The pasted layout as placements for nestPlace (Nest's External tab). Parts changed since Export are an error.
export function nestReadLayout(context is Context, definition is map, parts is array) returns array
{
    const layout = nestParseLayout(definition.layout);
    // An export made before Nest sent parts as they lie turned each part to its box of least area: its layout was made for other frames, and a
    // part turned half a turn keeps its size, so the size check below would not always catch it.
    for (var e in definition.exported)
        if (e.exportedAsDrawn != true)
            throw regenError("Nest now exports parts as they lie in the Part Studio. Export and lay out again.", ["layout"]);
    // Which part each id stands for. Export stored the parts with their ids: Onshape does not let a
    // feature read part names while it rebuilds.
    var ids = makeArray(size(parts), undefined);
    var exported = makeArray(size(parts), undefined);
    for (var e in definition.exported)
    {
        const found = e.exportedPart == undefined ? [] : evaluateQuery(context, e.exportedPart);
        for (var i = 0; i < size(parts); i += 1)
            if (size(found) > 0 && found[0] == parts[i].body && ids[i] == undefined)
            {
                ids[i] = e.exportedId;
                exported[i] = e;
            }
    }
    // Parts new or changed since the export: the layout was made for other shapes.
    var changed = [];
    var names = "";
    for (var i = 0; i < size(parts); i += 1)
    {
        const before = exported[i];
        if (before == undefined || !nestSameSize(before.exportedW, before.exportedH, before.exportedArea, parts[i].flat,
                    before.exportedArea == undefined || before.exportedArea == 0 ? 0 : nestFootprint(context, parts[i].body, parts[i].flat)))
        {
            changed = append(changed, parts[i].body);
            if (ids[i] != undefined)
                names = names ~ (names == "" ? "" : ", ") ~ "\"" ~ ids[i] ~ "\"";
        }
    }
    if (size(changed) > 0)
        throw regenError((size(changed) == 1 ? "A part is" : size(changed) ~ " parts are") ~ " new or changed since Export" ~ (names == "" ? "" : ": " ~ names) ~
                    ". Export and lay out again.", ["layout"], qUnion(changed));
    const placed = nestLayoutPlacements(context, definition, layout, parts, ids, undefined);
    if (placed.otherSettings)
        throw regenError("The layout was made for another sheet or distance. Export and lay out again.", ["layout"]);
    return placed.placements;
}
