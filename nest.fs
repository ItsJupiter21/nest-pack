FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
nestIcon::import(path : "ae7bfaa7897927c11c2718a1", version : "17173920837879d38d4ef63a");     // doc/icon.svg
nestPicture::import(path : "c91254110138a48d58874231", version : "280a2209317c37ea969f8178");  // doc/description.png

// Nest: lays picked flat parts on sheets and keeps them there. Pressing the Nest button packs the
// parts' rectangles (editing logic) and stores the result in hidden parameters; regenerating only
// applies the stored placements, so a rebuild never rearranges a CAM setup. A part that no longer
// fits its stored slot is parked beside the sheets with a warning instead of overlapping another.
//
// Placements are whole micrometres: every stored value is an integer, so nothing is lost when Onshape
// saves the parameters. A placement puts a part's flat frame (x along its length, z up through the
// top face, origin at the low corner of its box) on sheet "sheet", turned by "angle" (millidegrees)
// and then moved to x, y from the sheet's lower left corner. Any angle works, for later use with
// outline nesting; the packer here only uses 0 and 90 degrees.

export enum NestGrain
{
    annotation { "Name" : "Along the sheet width" }
    WIDTH,
    annotation { "Name" : "Along the sheet height" }
    HEIGHT
}

export enum NestPick
{
    annotation { "Name" : "Pick parts" }
    PICK,
    annotation { "Name" : "All with the thickness" }
    THICKNESS
}

export enum NestRunner
{
    annotation { "Name" : "Local" }
    LOCAL,
    annotation { "Name" : "External" }
    EXTERNAL
}

const NEST_THICKNESS = { (meter) : [0.00001, 0.006, 5], (millimeter) : 6, (inch) : 0.25 } as LengthBoundSpec;
// The defaults fit the CNC router: 1000 mm of travel along X and 600 mm along Y.
const NEST_SHEET_WIDTH = { (meter) : [0.001, 1, 50], (millimeter) : 1000, (inch) : 39 } as LengthBoundSpec;
const NEST_SHEET_HEIGHT = { (meter) : [0.001, 0.6, 50], (millimeter) : 600, (inch) : 23.5 } as LengthBoundSpec;
const NEST_DISTANCE = { (meter) : [0, 0.01, 5], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const NEST_MARGIN = { (meter) : [0, 0.01, 5], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const NEST_COPIES = { (unitless) : [1, 1, 500] } as IntegerBoundSpec;
const NEST_INT = { (unitless) : [-1e9, 0, 1e9] } as IntegerBoundSpec;

const NEST_TOLERANCE = 2;                 // micrometres
const NEST_SAME_THICKNESS = 10;           // micrometres
const NEST_SAG = 60;                      // micrometres a curve may bulge past its straight pieces
const NEST_TRIES = 400;                   // how many parts to place while searching for the best layout of a sheet, about
const NEST_TOOL_LINK = "https://itsjupiter21.github.io/4481-cnc-web/#nest";     // the layout tool made for the External tab
const NEST_VARIABLE = "nestNextY";        // where the next Nest feature's sheets start
const NEST_ATTRIBUTE = "nestPlaced";
const NEST_SHEET_ATTRIBUTE = "nestSheet";
const NEST_SHEET_COLOR = color(0.8, 0.65, 0.45, 0.2);      // see-through, so the parts show inside the sheet

// ---- units ----

function nestUm(value is ValueWithUnits) returns number
{
    return round(value / meter * 1e6);
}

// Rounded up, ignoring rounding noise: a stored size is never smaller than the part.
function nestUmUp(value is ValueWithUnits) returns number
{
    return ceil(value / meter * 1e6 - 0.01);
}

function nestLength(um is number) returns ValueWithUnits
{
    return um * 1e-6 * meter;
}

// [0, 1, ... n - 1], always whole numbers (std's range is not exactly whole for every length).
function nestCount(n is number) returns array
{
    var all = makeArray(n);
    for (var i = 0; i < n; i += 1)
        all[i] = i;
    return all;
}

// ---- laying a part flat ----

// The x axis angles are measured from: world X in the plane, or world Y when X is its normal.
function nestReference(up is Vector) returns Vector
{
    const x = abs(up[0]) < 0.9 ? vector(1, 0, 0) : vector(0, 1, 0);
    return normalize(x - up * dot(x, up));
}

// True when a comes before b: the direction pointing further down (then -Y, -X) wins.
function nestLower(a is Vector, b is Vector) returns boolean
{
    for (var i in [2, 1, 0])
        if (abs(a[i] - b[i]) > 1e-6)
            return a[i] < b[i];
    return false;
}

// The direction that ends up on top, or undefined for a part without planar faces. Without a picked
// top face the largest planar face goes down, so pockets face up; equal ones are told apart by direction.
function nestUp(context is Context, body is Query, topFace is Query)
{
    const faces = qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE);
    const picked = evaluateQuery(context, qIntersection([topFace, faces]));
    if (size(picked) > 0)
        return evPlane(context, { "face" : picked[0] }).normal;
    var best = undefined;
    var bestArea = 0 * meter ^ 2;
    for (var face in evaluateQuery(context, faces))
    {
        const area = evArea(context, { "entities" : face });
        if (area < bestArea * (1 - 1e-6))
            continue;
        const normal = evPlane(context, { "face" : face }).normal;
        if (best == undefined || area > bestArea * (1 + 1e-6) || nestLower(normal, best))
            best = normal;
        bestArea = max(area, bestArea);
    }
    return best == undefined ? undefined : -best;
}

function nestAngle(direction is Vector, x is Vector, y is Vector, period is number) returns number
{
    var a = atan2(dot(direction, y), dot(direction, x)) / degree;
    a -= floor(a / period) * period;
    return a > period - 1e-6 || a < 1e-6 ? 0 : a;
}

// Candidate angles (degrees): the straight edges of the faces facing straight up or down.
function nestAngles(context is Context, body is Query, up is Vector, x is Vector, y is Vector) returns array
{
    var faces = [];
    for (var face in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
        if (abs(dot(evPlane(context, { "face" : face }).normal, up)) > 1 - 1e-9)
            faces = append(faces, face);
    const edges = qGeometry(qAdjacent(qUnion(faces), AdjacencyType.EDGE, EntityType.EDGE), GeometryType.LINE);
    var angles = [];
    for (var edge in evaluateQuery(context, edges))
    {
        const a = nestAngle(evAxis(context, { "axis" : edge }).direction, x, y, 90);
        var known = false;
        for (var b in angles)
            known = known || abs(a - b) < 1e-4;
        if (!known)
            angles = append(angles, a);
    }
    if (size(angles) == 0)
        for (var a = 0; a < 90; a += 5)
            angles = append(angles, a);
    return sort(angles, function(a, b) { return a - b; });
}

// The grain direction of a part: its picked edge, flattened. Undefined when it has none.
function nestGrainDirection(context is Context, item is map, up is Vector)
{
    if (isQueryEmpty(context, item.grainEdge))
        return undefined;
    const d = evAxis(context, { "axis" : item.grainEdge }).direction;
    const flat = d - up * dot(d, up);
    return norm(flat) < 1e-3 ? undefined : normalize(flat);
}

// The thickness of a part lying flat, in micrometres, or undefined for one without planar faces.
function nestThickness(context is Context, body is Query, topFace is Query)
{
    const up = nestUp(context, body, topFace);
    if (up == undefined)
        return undefined;
    const cs = coordSystem(vector(0, 0, 0) * meter, nestReference(up), up);
    const bb = evBox3d(context, { "topology" : body, "cSys" : cs, "tight" : true });
    return nestUm(bb.maxCorner[2] - bb.minCorner[2]);
}

// The parts to nest: { items, found }. Picking by thickness adds every other solid of that thickness to
// the listed ones, except left out parts, sheets and parts another Nest has placed. "found" counts the
// thicknesses that were seen (micrometres), for the error message.
function nestItems(context is Context, definition is map) returns map
{
    var items = [];
    for (var item in definition.items)
        if (!isQueryEmpty(context, item.part))
            items = append(items, item);
    var found = {};
    if (definition.pick != NestPick.THICKNESS)
        return { "items" : items, "found" : found };
    const listed = qUnion(mapArray(items, function(item) { return item.part; }));
    const others = qSubtraction(qAllModifiableSolidBodies(), qUnion([listed, definition.leaveOut,
                    qHasAttribute(NEST_ATTRIBUTE), qHasAttribute(NEST_SHEET_ATTRIBUTE)]));
    for (var body in evaluateQuery(context, others))
    {
        const t = nestThickness(context, body, qNothing());
        if (t == undefined)
            continue;
        found[t] = (found[t] == undefined ? 0 : found[t]) + 1;
        if (abs(t - nestUm(definition.thickness)) <= NEST_SAME_THICKNESS)
            items = append(items, { "part" : body, "copies" : 1, "topFace" : qNothing(), "keepGrain" : false, "grainEdge" : qNothing() });
    }
    return { "items" : items, "found" : found };
}

// How a part lies flat: { transform, w, h, t } with whole-micrometre sizes, or { error }.
// The result depends on the part's shape only, not on how it lies in the world or the order of its edges.
// One exception: a part whose two sides are equally large (a plain plate) is turned over when its source
// is; picking a top face prevents that.
function nestFlat(context is Context, item is map) returns map
{
    const body = item.part;
    const up = nestUp(context, body, item.topFace);
    if (up == undefined)
        return { "error" : "has no flat face" };
    const x = nestReference(up);
    const y = cross(up, x);
    var angles = [];
    if (item.keepGrain)
    {
        const grain = nestGrainDirection(context, item, up);
        if (grain == undefined)
            return { "error" : "needs a grain edge that lies flat" };
        angles = [nestAngle(grain, x, y, 180)];
    }
    else
        angles = nestAngles(context, body, up, x, y);

    // Candidates are compared by what they look like (area, length, where the mass sits), not by their
    // angle in the world: turning a part in its own Part Studio must not turn its nested copy.
    const centre = evApproximateCentroid(context, { "entities" : body });
    var best = undefined;
    for (var a in angles)
    {
        const cs = coordSystem(vector(0, 0, 0) * meter, x * cos(a * degree) + y * sin(a * degree), up);
        const bb = evBox3d(context, { "topology" : body, "cSys" : cs, "tight" : true });
        const d = (bb.maxCorner - bb.minCorner) / meter;
        const flat = transform(-bb.minCorner) * fromWorld(cs);
        var turns = [0, 180];
        if (!item.keepGrain)
        {
            const square = abs(d[0] - d[1]) < 1e-6 * NEST_TOLERANCE;
            turns = square ? [0, 90, 180, 270] : (d[0] > d[1] ? [0, 180] : [90, 270]);
        }
        for (var turn in turns)
        {
            const side = turn == 90 || turn == 270;
            const w = side ? d[1] : d[0];
            const h = side ? d[0] : d[1];
            // After the turn, move the box's low corner back to the origin.
            const mx = turn == 90 ? d[1] : (turn == 180 ? d[0] : 0);
            const my = turn == 180 ? d[1] : (turn == 270 ? d[0] : 0);
            const turned = nestTurn(vector(mx, my) * meter, turn) * flat;
            const c = (turned * centre) / meter;
            const key = [w * h, -w, c[0], c[1]];
            const tolerance = [1e-6 * w * h, 1e-5 * w, 1e-3 * w, 1e-3 * w];
            if (best == undefined || nestBefore(key, best.key, tolerance))
                best = { "key" : key, "transform" : turned, "w" : w, "h" : h, "t" : d[2] };
        }
    }
    return { "transform" : best.transform, "w" : nestUmUp(best.w * meter), "h" : nestUmUp(best.h * meter), "t" : nestUm(best.t * meter) };
}

// True when a comes first: the first entry that differs by more than its tolerance decides.
function nestBefore(a is array, b is array, tolerance is array) returns boolean
{
    for (var i = 0; i < size(a); i += 1)
        if (abs(a[i] - b[i]) > tolerance[i])
            return a[i] < b[i];
    return false;
}

// The rectangle a placement takes on its sheet (micrometres).
function nestSlot(p is map) returns map
{
    const c = cos(p.angle / 1000 * degree);
    const s = sin(p.angle / 1000 * degree);
    return {
            "sheet" : p.sheet,
            "x" : p.x + min(0, p.w * c) + min(0, -p.h * s),
            "y" : p.y + min(0, p.w * s) + min(0, p.h * c),
            "w" : abs(p.w * c) + abs(p.h * s),
            "h" : abs(p.w * s) + abs(p.h * c)
        };
}

// Turn about the origin by an angle in degrees, then move.
function nestTurn(move is Vector, angle is number) returns Transform
{
    return transform(vector(move[0], move[1], 0 * meter)) *
        rotationAround(line(vector(0, 0, 0) * meter, vector(0, 0, 1)), angle * degree);
}

// 0: free to turn; 1 and 2: the grain must run along the sheet's width or height.
function nestLock(item is map, grain is NestGrain) returns number
{
    if (!item.keepGrain)
        return 0;
    return grain == NestGrain.WIDTH ? 1 : 2;
}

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
function nestSpot(free is array, w is number, h is number, lock is number)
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

function nestPointKey(x is number, y is number) returns string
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
function nestOutline(context is Context, body is Query, flat is map) returns map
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
function nestGroups(pieces is array) returns array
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
function nestWalk(pieces is array) returns array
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
function nestFlip(p is array) returns array
{
    return size(p) > 5 ? [p[2], p[3], p[0], p[1], p[4], p[5]] : [p[2], p[3], p[0], p[1], p[4]];
}

// True when the group lies inside the loop: none of its pieces touches a piece of the loop, and its first point
// is inside. (Not by the group's box: beside a slanted side, a hole's box can reach past the side.)
function nestGroupInside(g is map, members is array, loop is array) returns boolean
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
function nestTurned(pieces is array, flat is map, turn is number) returns array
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
function nestBetter(a is map, b is map, width is number, height is number) returns boolean
{
    if (a.missing != b.missing)
        return a.missing < b.missing;
    const ea = nestEnd(a.placed, width, height);
    const eb = nestEnd(b.placed, width, height);
    return ea.sheets == eb.sheets ? ea.strip > eb.strip : ea.sheets < eb.sheets;
}

// ---- the button ----

// The settings a layout depends on, in micrometres.
function nestSettings(definition is map) returns map
{
    return {
            "nestedWidth" : nestUm(definition.width),
            "nestedHeight" : nestUm(definition.height),
            "nestedMargin" : nestUmUp(definition.margin),
            "nestedDistance" : nestUmUp(definition.distance)
        };
}

// A rectangle packing with w and h as the parts lie, and their quarter turns.
function nestLying(packed is map) returns map
{
    return { "missing" : packed.missing, "placed" : mapArray(packed.placed, function(p)
            {
                return mergeMaps(p, { "w" : p.turned ? p.h : p.w, "h" : p.turned ? p.w : p.h, "turn" : p.turned ? 1 : 0 });
            }) };
}

/**
 * Packs the parts when the Nest button is pressed, or when the distance, the way parts are picked or the
 * thickness of a nested feature is changed in its dialog. Anything else leaves the stored layout alone.
 */
export function nestEditLogic(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean,
    specifiedParameters is map, hiddenQueries is Query, clickedButton is string) returns map
{
    var result = nestTabEditLogic(context, id, oldDefinition, definition, isCreating, specifiedParameters, hiddenQueries, clickedButton);
    result.toolLink = nestToolLink(result.forTool);     // also puts it back if changed by hand
    return result;
}

// The layout tool's link, carrying the exported parts after the "#nest=" so the page opens with them (a browser
// does not send what follows "#" to the server). Only "%", "#" and spaces are encoded; the page decodes it with
// decodeURIComponent. Empty, like Exported parts, until Export, and when it would not fit the box.
function nestToolLink(forTool) returns string
{
    if (!(forTool is string) || forTool == "")
        return "";
    const link = NEST_TOOL_LINK ~ "=" ~ replace(replace(replace(forTool, "%", "%25"), "#", "%23"), " ", "%20");
    return length(link) <= 100000 ? link : "";
}

function nestTabEditLogic(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean,
    specifiedParameters is map, hiddenQueries is Query, clickedButton is string) returns map
{
    if (definition.runner == NestRunner.EXTERNAL)
        return nestExternalEditLogic(context, id, oldDefinition, definition, isCreating, specifiedParameters, hiddenQueries, clickedButton);
    const newDistance = definition.nested && oldDefinition.distance != undefined && definition.distance != undefined &&
        nestUmUp(oldDefinition.distance) != nestUmUp(definition.distance);
    const newPick = definition.nested && oldDefinition.pick != undefined && (oldDefinition.pick != definition.pick ||
            (definition.pick == NestPick.THICKNESS && oldDefinition.thickness != undefined && definition.thickness != undefined &&
                nestUm(oldDefinition.thickness) != nestUm(definition.thickness)));
    if (clickedButton != "nest" && !newDistance && !newPick)
        return definition;
    const settings = nestSettings(definition);
    var rects = [];
    var outlines = {};
    var key = 0;
    var gap = settings.nestedDistance;
    var plain = true;
    for (var item in nestItems(context, definition).items)
    {
        const flat = nestFlat(context, item);
        if (flat.error != undefined)
            continue;       // the feature itself reports it
        key += 1;
        if (definition.byOutline)
        {
            outlines[key] = { "flat" : flat, "outline" : nestOutline(context, item.part, flat) };
            plain = plain && outlines[key].outline.plain;
            // Room for the curves' pads. The slide stops within 0.5 micrometre, so it aims for one more.
            gap = max(gap, settings.nestedDistance + 1 + ceil(2 * outlines[key].outline.pad));
        }
        for (var c = 0; c < item.copies; c += 1)
            rects = append(rects, { "index" : size(rects), "key" : key, "part" : item.part, "copy" : c, "w" : flat.w, "h" : flat.h,
                        "lock" : nestLock(item, definition.grain) });
    }
    const slide = definition.byOutline && !plain;
    const margin = settings.nestedMargin;
    const width = settings.nestedWidth - 2 * margin;
    const height = settings.nestedHeight - 2 * margin;
    const distance = settings.nestedDistance;
    var best = nestLying(nestPack(rects, width, height, distance));
    if (slide)
    {
        // By rectangles with a little extra room, and by outline, both slid
        // together. The plain packing stays when neither is better: the extra room can cost length in a layout
        // that fits exactly.
        for (var layout in [nestLying(nestPack(rects, width, height, gap)), nestPackOutlines(rects, outlines, width, height, gap)])
        {
            layout.placed = nestCloseGaps(layout.placed, outlines, distance + 1);
            if (nestBetter(layout, best, width, height))
                best = layout;
        }
    }
    var placements = [];
    for (var p in best.placed)
        placements = append(placements, {
                    "placedPart" : p.part,
                    "copy" : p.copy,
                    "sheet" : p.sheet,
                    // Turning swings a part away from the corner, so it moves back by its size.
                    "x" : margin + p.x + (p.turn == 1 || p.turn == 2 ? p.w : 0),
                    "y" : margin + p.y + (p.turn >= 2 ? p.h : 0),
                    "angle" : p.turn * 90000,
                    "w" : p.turn % 2 == 0 ? p.w : p.h,
                    "h" : p.turn % 2 == 0 ? p.h : p.w,
                    "lock" : p.lock
                });
    definition.placements = placements;
    definition.nested = true;
    return mergeMaps(definition, settings);
}

// ---- parameters shared by the Local and External tabs ----

export predicate nestPartsPredicate(definition is map)
{
    annotation { "Name" : "Choose parts by", "Default" : NestPick.THICKNESS, "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE, UIHint.SHOW_LABEL] }
    definition.pick is NestPick;

    if (definition.pick == NestPick.THICKNESS)
    {
        annotation { "Name" : "Thickness", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "Every solid of this thickness is nested once. List a part below only to give it copies, a top face or a grain." }
        isLength(definition.thickness, NEST_THICKNESS);

        annotation { "Name" : "Leave out", "Filter" : EntityType.BODY && BodyType.SOLID }
        definition.leaveOut is Query;
    }

    annotation { "Name" : "Parts", "Item name" : "part", "Driven query" : "part", "Item label template" : "#part (#copies)",
                "UIHint" : [UIHint.COLLAPSE_ARRAY_ITEMS] }
    definition.items is array;
    for (var item in definition.items)
    {
        annotation { "Name" : "Part", "Filter" : EntityType.BODY && BodyType.SOLID && ModifiableEntityOnly.YES, "MaxNumberOfPicks" : 1 }
        item.part is Query;

        annotation { "Name" : "Copies", "Description" : "How many of this part in total." }
        isInteger(item.copies, NEST_COPIES);

        annotation { "Name" : "Top face", "Description" : "The face that ends up on top. Default: the largest face goes down, so pockets face up.", "Filter" : EntityType.FACE && GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
        item.topFace is Query;

        annotation { "Name" : "Keep grain direction" }
        item.keepGrain is boolean;

        if (item.keepGrain)
        {
            annotation { "Name" : "Edge along the grain", "Filter" : EntityType.EDGE && GeometryType.LINE, "MaxNumberOfPicks" : 1 }
            item.grainEdge is Query;
        }
    }
}

export predicate nestSheetPredicate(definition is map)
{
    annotation { "Group Name" : "Sheet", "Collapsed By Default" : true }
    {
        annotation { "Name" : "Width", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.width, NEST_SHEET_WIDTH);

        annotation { "Name" : "Height", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.height, NEST_SHEET_HEIGHT);

        annotation { "Name" : "Edge margin", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "Space kept free along the sheet's edges." }
        isLength(definition.margin, NEST_MARGIN);

        annotation { "Name" : "Grain", "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE, UIHint.SHOW_LABEL],
                    "Description" : "Which way the sheet's grain runs. Only parts set to keep their grain follow it." }
        definition.grain is NestGrain;

        annotation { "Name" : "Corner", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1,
                    "Description" : "A mate connector for the first sheet's lower left corner. Default: the Part Studio origin, or above the last Nest." }
        definition.corner is Query;

        annotation { "Name" : "Outlines", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "Draws each sheet's outline." }
        definition.outlines is boolean;

        annotation { "Name" : "Solids", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "Makes each sheet a solid, for use as stock in CAM." }
        definition.stock is boolean;
    }
}

// ---- placing stored placements (both tabs) ----

// Every picked part, how it lies flat, and room for where its copies go. Throws for bad picks.
function nestParts(context is Context, definition is map) returns array
{
    var parts = [];
    var bodies = [];
    const all = nestItems(context, definition);
    for (var item in all.items)
    {
        const body = evaluateQuery(context, item.part)[0];
        if (isIn(body, bodies))
            throw regenError("A part is listed twice. Use Copies instead.", ["items"], body);
        const flat = nestFlat(context, item);
        if (flat.error != undefined)
            throw regenError("The highlighted part " ~ flat.error ~ ".", ["items"], body);
        if (definition.pick == NestPick.THICKNESS && abs(flat.t - nestUm(definition.thickness)) > NEST_SAME_THICKNESS)
            throw regenError("The highlighted part in the list is " ~ flat.t / 1000 ~ " mm thick, not " ~
                        nestUm(definition.thickness) / 1000 ~ " mm.", ["items"], body);
        if (definition.pick == NestPick.PICK && size(parts) > 0 && abs(flat.t - parts[0].flat.t) > NEST_SAME_THICKNESS)
            throw regenError("All parts in one Nest need the same thickness: the highlighted part is " ~ flat.t / 1000 ~
                        " mm, the first is " ~ parts[0].flat.t / 1000 ~ " mm. Use one Nest per thickness.", ["items"], body);
        bodies = append(bodies, body);
        parts = append(parts, { "item" : item, "body" : body, "flat" : flat, "lock" : nestLock(item, definition.grain),
                    "spots" : makeArray(item.copies, undefined) });
    }
    if (size(parts) == 0 && definition.pick == NestPick.THICKNESS)
    {
        var seen = "";
        for (var t, n in all.found)
            seen = seen ~ (seen == "" ? " Found: " : ", ") ~ t / 1000 ~ " mm (" ~ n ~ ")";
        throw regenError("No parts are " ~ nestUm(definition.thickness) / 1000 ~ " mm thick." ~ seen ~ (seen == "" ? "" : "."), ["thickness"]);
    }
    if (size(parts) == 0)
        throw regenError("Select the parts to lay out.", ["items"]);
    return parts;
}

// True when a placed part reaches past the sheet's margins. Quarter turns are checked by their slot; other
// angles by the part itself, since its turned rectangle reaches further than the part.
function nestOffSheet(context is Context, definition is map, body is Query, slot is map, angle is number, sheet is Transform) returns boolean
{
    const room = definition.nestedMargin;
    var edges = slot;
    if (abs(angle / 90000 - round(angle / 90000)) > 1e-9)
    {
        const bb = evBox3d(context, { "topology" : body, "cSys" : sheet * coordSystem(vector(0, 0, 0) * meter, vector(1, 0, 0), vector(0, 0, 1)), "tight" : true });
        edges = { "x" : nestUm(bb.minCorner[0]), "y" : nestUm(bb.minCorner[1]), "w" : nestUm(bb.maxCorner[0] - bb.minCorner[0]), "h" : nestUm(bb.maxCorner[1] - bb.minCorner[1]) };
    }
    return edges.x < room - NEST_TOLERANCE || edges.y < room - NEST_TOLERANCE || edges.x + edges.w > definition.nestedWidth - room + NEST_TOLERANCE ||
        edges.y + edges.h > definition.nestedHeight - room + NEST_TOLERANCE;
}

// Moves the parts to their placements: definition holds the sheet (nested* values), the placements and the
// display settings. A part without a usable placement is parked left of the sheets with a warning that
// ends with "again".
function nestPlace(context is Context, id is Id, definition is map, parts is array, again is string, strict is boolean)
{
    var sheets = 0;
    for (var p in definition.placements)
    {
        const found = evaluateQuery(context, p.placedPart);
        for (var i = 0; i < size(parts); i += 1)
            if (size(found) > 0 && found[0] == parts[i].body && p.copy < parts[i].item.copies)
            {
                // Only a part still no bigger than its slot, and turned the same way, may use it.
                if (parts[i].flat.w <= p.w + NEST_TOLERANCE && parts[i].flat.h <= p.h + NEST_TOLERANCE && parts[i].lock == p.lock)
                {
                    parts[i].spots[p.copy] = p;
                    sheets = max(sheets, p.sheet + 1);
                }
            }
    }

    // Copies, all made before anything moves.
    for (var i = 0; i < size(parts); i += 1)
    {
        parts[i].copies = [parts[i].body];
        const n = parts[i].item.copies - 1;
        if (n < 1)
            continue;
        const names = mapArray(nestCount(n), function(c) { return "c" ~ (c + 1); });
        opPattern(context, id + ("copies" ~ i), { "entities" : parts[i].body, "transforms" : makeArray(n, identityTransform()), "instanceNames" : names });
        for (var name in names)
            parts[i].copies = append(parts[i].copies, qPatternInstances(id + ("copies" ~ i), name, EntityType.BODY));
    }

    const width = nestLength(definition.nestedWidth);
    const height = nestLength(definition.nestedHeight);
    const pitch = width * 1.1;
    var base = identityTransform();
    if (isQueryEmpty(context, definition.corner))
    {
        const y = getVariable(context, NEST_VARIABLE, 0 * meter);
        base = transform(vector(0 * meter, y, 0 * meter));
        setVariable(context, NEST_VARIABLE, y + height * 1.1);
    }
    else
        base = toWorld(evMateConnector(context, { "mateConnector" : definition.corner }));

    var parked = [];
    var waiting = [];       // to be parked
    var kept = [];
    var parkY = 0 * meter;
    var changed = 0;
    var tooBig = 0;
    var outside = 0;
    var close = 0;
    var count = 0;
    const margin = nestUmUp(definition.margin);
    const gap = definition.nestedDistance;
    for (var part in parts)
        for (var c = 0; c < size(part.copies); c += 1)
        {
            const body = part.copies[c];
            const p = part.spots[c];
            count += 1;
            setAttribute(context, { "entities" : body, "name" : NEST_ATTRIBUTE, "attribute" : true });
            if (p == undefined)
            {
                waiting = append(waiting, { "part" : part, "body" : body, "now" : identityTransform() });
                continue;
            }
            const now = base * nestTurn(vector(pitch * p.sheet + nestLength(p.x), nestLength(p.y)), p.angle / 1000) * part.flat.transform;
            opTransform(context, id + ("place" ~ count), { "bodies" : body, "transform" : now });
            // Parts whose rectangles are too close interlock by their outlines. A part may have changed
            // within its slot, so those are measured.
            var slot = nestSlot(p);
            if (nestOffSheet(context, definition, body, slot, p.angle, base * transform(vector(pitch * p.sheet, 0 * meter, 0 * meter))))
            {
                waiting = append(waiting, { "part" : part, "body" : body, "now" : now, "outside" : true });
                continue;
            }
            var clash = false;
            for (var other in kept)
            {
                if (other.slot.sheet == slot.sheet && slot.x < other.slot.x + other.slot.w + gap - NEST_TOLERANCE &&
                    other.slot.x < slot.x + slot.w + gap - NEST_TOLERANCE && slot.y < other.slot.y + other.slot.h + gap - NEST_TOLERANCE &&
                    other.slot.y < slot.y + slot.h + gap - NEST_TOLERANCE &&
                    nestUm(evDistance(context, { "side0" : body, "side1" : other.body }).distance) < gap - NEST_TOLERANCE)
                {
                    clash = true;
                    break;
                }
            }
            if (clash)
                waiting = append(waiting, { "part" : part, "body" : body, "now" : now, "clash" : true });
            else
                kept = append(kept, { "slot" : slot, "body" : body });
        }
    // A layout from elsewhere that breaks the rules is an error: nothing moves until it is fixed.
    if (strict)
    {
        var bad = [];
        var close = 0;
        var outside = 0;
        for (var w in waiting)
        {
            if (w.clash == true)
                close += 1;
            if (w.outside == true)
                outside += 1;
            if (w.clash == true || w.outside == true)
                bad = append(bad, w.body);
        }
        if (size(bad) > 0)
            throw regenError((close == 0 ? "" : close ~ (close == 1 ? " part is" : " parts are") ~ " closer than the distance to another. ") ~
                        (outside == 0 ? "" : outside ~ (outside == 1 ? " part lies" : " parts lie") ~ " outside the sheet margins. ") ~
                        "Fix the layout.", ["layout"], qUnion(bad));
    }
    // Parked left of the first sheet, clear of everything.
    for (var i = 0; i < size(waiting); i += 1)
    {
        const flat = waiting[i].part.flat;
        const place = base * nestTurn(vector(-width * 0.1 - nestLength(flat.w), parkY), 0) * flat.transform;
        parkY += nestLength(flat.h + gap);
        parked = append(parked, waiting[i].body);
        const spot = nestSpot([{ "x" : 0, "y" : 0, "w" : nestUm(definition.width) - 2 * margin, "h" : nestUm(definition.height) - 2 * margin }],
            flat.w, flat.h, waiting[i].part.lock);
        if (spot == undefined)
            tooBig += 1;
        else if (waiting[i].outside == true)
            outside += 1;
        else if (waiting[i].clash == true)
            close += 1;
        else
            changed += 1;
        opTransform(context, id + ("park" ~ i), { "bodies" : waiting[i].body, "transform" : place * inverse(waiting[i].now) });
    }

    const thickness = nestLength(parts[0].flat.t);
    for (var s = 0; s < sheets; s += 1)
    {
        const x = pitch * s;
        if (definition.outlines)
        {
            const sheetPlane = base * plane(vector(x, 0 * meter, 0 * meter), vector(0, 0, 1), vector(1, 0, 0));
            const sketch = newSketchOnPlane(context, id + ("outline" ~ s), { "sketchPlane" : sheetPlane });
            skRectangle(sketch, "sheet", { "firstCorner" : vector(0, 0) * meter, "secondCorner" : vector(width, height) });
            skSolve(sketch);
            // Names the sketch's bodies. The sketch's own entry stays "Sketch N": Onshape gives FeatureScript no
            // way to name it (forum, August 2025).
            try silent
            {
                setProperty(context, { "entities" : qCreatedBy(id + ("outline" ~ s), EntityType.BODY), "propertyType" : PropertyType.NAME,
                            "value" : "Sheet Outline" ~ (sheets > 1 ? " " ~ (s + 1) : "") });
            }
        }
        if (definition.stock)
        {
            fCuboid(context, id + ("stock" ~ s), { "corner1" : vector(x, 0 * meter, 0 * meter), "corner2" : vector(x + width, height, thickness) });
            const solid = qCreatedBy(id + ("stock" ~ s), EntityType.BODY);
            setAttribute(context, { "entities" : solid, "name" : NEST_SHEET_ATTRIBUTE, "attribute" : true });
            setProperty(context, { "entities" : solid, "propertyType" : PropertyType.NAME, "value" : "Sheet " ~ (s + 1) });
            setProperty(context, { "entities" : solid, "propertyType" : PropertyType.APPEARANCE, "value" : NEST_SHEET_COLOR });
            opTransform(context, id + ("stockPlace" ~ s), { "bodies" : solid, "transform" : base });
        }
    }

    var problems = "";
    if (tooBig > 0)
        problems = problems ~ tooBig ~ (tooBig == 1 ? " part does" : " parts do") ~ " not fit on a sheet. ";
    if (changed > 0)
        problems = problems ~ changed ~ (changed == 1 ? " part is" : " parts are") ~ (strict ? " not in the layout. " : " new or changed. " ~ again ~ " ");
    if (close > 0)
        problems = problems ~ close ~ (close == 1 ? " part is" : " parts are") ~ " closer than the distance to another. " ~ again ~ " ";
    if (outside > 0)
        problems = problems ~ outside ~ (outside == 1 ? " part lies" : " parts lie") ~ " outside the sheet margins. ";
    if (size(parked) > 0)
        problems = problems ~ "Parked left of the sheets. ";
    const settings = nestSettings(definition);
    if (settings.nestedDistance != definition.nestedDistance)
        problems = problems ~ "The parts are " ~ definition.nestedDistance / 1000 ~ " mm apart, but the distance is now " ~
            settings.nestedDistance / 1000 ~ " mm. " ~ again ~ " ";
    if (settings.nestedWidth != definition.nestedWidth || settings.nestedHeight != definition.nestedHeight ||
        settings.nestedMargin != definition.nestedMargin)
        problems = problems ~ "The sheet size or margin changed. " ~ again ~ " ";
    if (problems != "")
    {
        if (size(parked) > 0)
            setErrorEntities(context, id, { "entities" : qUnion(parked) });
        reportFeatureWarning(context, id, problems);
    }
    else
        reportFeatureInfo(context, id, count ~ (count == 1 ? " part on " : " parts on ") ~ sheets ~ (sheets == 1 ? " sheet." : " sheets."));
}

// ---- the feature ----

annotation { "Feature Type Name" : "Nest", "Icon" : nestIcon::BLOB_DATA, "Description Image" : nestPicture::BLOB_DATA,
        "Feature Type Description" : "Lays flat parts on sheets for cutting. Pick parts, set the sheet and press <b>Nest</b>. " ~
        "The layout stays as it is until Nest is pressed again, so rebuilding does not disturb CAM. " ~
        "On the <b>External</b> tab, <b>Export</b> the parts to another layout tool and paste its layout back. " ~
        "A layout tool made for it: https://itsjupiter21.github.io/4481-cnc-web/#nest",
        "Editing Logic Function" : "nestEditLogic" }
export const nest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Layout by", "UIHint" : [UIHint.HORIZONTAL_ENUM, UIHint.REMEMBER_PREVIOUS_VALUE],
                    "Description" : "Local: this feature nests the parts. External: another layout tool does, through Export and Layout." }
        definition.runner is NestRunner;

        nestPartsPredicate(definition);

        annotation { "Name" : "Distance between parts", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "The smallest gap left between parts, usually the tool diameter plus a little. It does not apply at the sheet's edge, which has its own margin. Local: changing it here nests again. External: the exported distance adds a little room for curves." }
        isLength(definition.distance, NEST_DISTANCE);

        if (definition.runner == NestRunner.LOCAL)
        {
            annotation { "Name" : "Fit by outline", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                        "Description" : "Fits parts together by their real outlines, so one can lie in another's hollow. Slower. Off, every part counts as a rectangle. Applies when Nest is pressed." }
            definition.byOutline is boolean;
        }

        nestSheetPredicate(definition);

        if (definition.runner == NestRunner.LOCAL)
        {
            annotation { "Name" : "Nest" }
            isButton(definition.nest);
        }
        else
        {
            annotation { "Name" : "Export" }
            isButton(definition.exportParts);

            annotation { "Name" : "Exported parts", "MaxLength" : 100000,
                        "Description" : "Filled by Export. Copy it into the layout tool." }
            definition.forTool is string;

            annotation { "Name" : "Link", "MaxLength" : 100000,
                        "Description" : "Filled by Export. Paste it into a browser: our layout tool opens with the exported parts." }
            definition.toolLink is string;

            annotation { "Name" : "Layout", "MaxLength" : 100000,
                        "Description" : "Paste the layout tool's answer here." }
            definition.layout is string;
        }

        annotation { "Name" : "Exported", "Item name" : "part", "UIHint" : UIHint.ALWAYS_HIDDEN }
        definition.exported is array;
        for (var e in definition.exported)
        {
            annotation { "Name" : "Id", "UIHint" : UIHint.ALWAYS_HIDDEN }
            e.exportedId is string;
            annotation { "Name" : "Part", "Filter" : EntityType.BODY, "UIHint" : UIHint.ALWAYS_HIDDEN }
            e.exportedPart is Query;
            annotation { "Name" : "W", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedW, NEST_INT);
            annotation { "Name" : "H", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedH, NEST_INT);
            annotation { "Name" : "Area", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedArea, NEST_INT);
        }

        // The stored layout.
        annotation { "Name" : "Nested", "UIHint" : UIHint.ALWAYS_HIDDEN }
        definition.nested is boolean;
        annotation { "Name" : "Nested width", "UIHint" : UIHint.ALWAYS_HIDDEN }
        isInteger(definition.nestedWidth, NEST_INT);
        annotation { "Name" : "Nested height", "UIHint" : UIHint.ALWAYS_HIDDEN }
        isInteger(definition.nestedHeight, NEST_INT);
        annotation { "Name" : "Nested margin", "UIHint" : UIHint.ALWAYS_HIDDEN }
        isInteger(definition.nestedMargin, NEST_INT);
        annotation { "Name" : "Nested distance", "UIHint" : UIHint.ALWAYS_HIDDEN }
        isInteger(definition.nestedDistance, NEST_INT);

        annotation { "Name" : "Placements", "Item name" : "placement", "UIHint" : UIHint.ALWAYS_HIDDEN }
        definition.placements is array;
        for (var p in definition.placements)
        {
            annotation { "Name" : "Part", "Filter" : EntityType.BODY, "UIHint" : UIHint.ALWAYS_HIDDEN }
            p.placedPart is Query;
            annotation { "Name" : "Copy", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.copy, NEST_INT);
            annotation { "Name" : "Sheet", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.sheet, NEST_INT);
            annotation { "Name" : "X", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.x, NEST_INT);
            annotation { "Name" : "Y", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.y, NEST_INT);
            annotation { "Name" : "Angle", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.angle, NEST_INT);
            annotation { "Name" : "W", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.w, NEST_INT);
            annotation { "Name" : "H", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.h, NEST_INT);
            annotation { "Name" : "Lock", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(p.lock, NEST_INT);
        }
    }
    {
        const parts = nestParts(context, definition);
        if (definition.runner == NestRunner.EXTERNAL)
        {
            if (definition.layout == "")
            {
                reportFeatureInfo(context, id, definition.forTool == "" ? "Press Export, paste the Link into a browser (or copy the exported parts into another tool), and paste the layout below." :
                        "Paste the Link into a browser (or copy the exported parts into another tool) and paste the layout below.");
                return;
            }
            if (size(definition.exported) == 0)
                throw regenError("Press Export first: the layout needs the exported parts.", ["forTool"]);
            var placed = mergeMaps(definition, nestSettings(definition));
            placed.placements = nestReadLayout(context, definition, parts);
            nestPlace(context, id, placed, parts, "Export and lay out again.", true);
            return;
        }

        if (!definition.nested)
        {
            reportFeatureInfo(context, id, "Press Nest to lay out " ~ size(parts) ~ (size(parts) == 1 ? " part." : " different parts."));
            return;
        }

        nestPlace(context, id, definition, parts, "Press Nest again.", false);
    }, { "pick" : NestPick.PICK, "thickness" : 6 * millimeter, "leaveOut" : qNothing(), "items" : [], "byOutline" : true, "margin" : 10 * millimeter, "distance" : 7 * millimeter, "grain" : NestGrain.WIDTH,
         "corner" : qNothing(), "outlines" : true, "stock" : false, "nested" : false, "nestedWidth" : 0, "nestedHeight" : 0,
         "nestedMargin" : 0, "nestedDistance" : 0, "placements" : [], "runner" : NestRunner.LOCAL, "toolLink" : "", "forTool" : "", "layout" : "", "exported" : [] });

// ---- the External tab: the parts go out as text, a layout made elsewhere comes back ----
//
// Export writes the parts as JSON for another layout tool; the layout it returns is pasted back as JSON
// and applied on every rebuild, with the same checks as Nest: a part that changed since the export,
// lies outside the margins or comes too close to another is parked with a warning. The format is in
// README.md ("External tab"). Each text box holds up to 100,000 characters (Onshape refuses a
// MaxLength of 1,000,000, and needs it written as a number, not a constant).

// Micrometres as millimetres with at most two decimals.
function nestMm(um is number) returns string
{
    const n = round(um / 10);
    const a = abs(n);
    const f = a % 100;
    const decimals = f == 0 ? "" : (f % 10 == 0 ? "." ~ (f / 10) : (f < 10 ? ".0" ~ f : "." ~ f));
    return (n < 0 ? "-" : "") ~ floor(a / 100) ~ decimals;
}

// A bulge with at most six decimals.
function nestBulgeText(b is number) returns string
{
    const n = round(b * 1e6);
    var f = abs(n) % 1000000;
    var digits = 6;
    while (f != 0 && f % 10 == 0)
    {
        f = f / 10;
        digits -= 1;
    }
    var decimals = f == 0 ? "" : "" ~ f;
    for (var k = 1; f != 0 && k < digits; k += 1)
        if (f < 10 ^ k)
            decimals = "0" ~ decimals;
    return (n < 0 ? "-" : "") ~ floor(abs(n) / 1000000) ~ (decimals == "" ? "" : "." ~ decimals);
}

// Points [x, y, bulge] as flat x, y, bulge numbers.
function nestJsonPoints(points is array) returns string
{
    var text = "";
    for (var p in points)
        text = text ~ (text == "" ? "" : ",") ~ nestMm(p[0]) ~ "," ~ nestMm(p[1]) ~ "," ~ nestBulgeText(p[2]);
    return "[" ~ text ~ "]";
}

// Points along the piece from a to b with bulge b (micrometres), ends included: k + 1 points.
function nestArcPoints(a is array, b is array, bulge is number, k is number) returns array
{
    if (bulge == 0)
        return [a, b];
    const theta = 4 * atan(bulge) / radian;
    const dx = b[0] - a[0];
    const dy = b[1] - a[1];
    const h = 0.5 * cos(0.5 * theta * radian) / sin(0.5 * theta * radian);    // centre's distance left of the middle, per chord length
    const cx = 0.5 * (a[0] + b[0]) - h * dy;
    const cy = 0.5 * (a[1] + b[1]) + h * dx;
    const r = sqrt((a[0] - cx) ^ 2 + (a[1] - cy) ^ 2);
    const start = atan2(a[1] - cy, a[0] - cx) / radian;
    var points = [];
    for (var i = 0; i <= k; i += 1)
    {
        const t = (start + theta * i / k) * radian;
        points = append(points, [cx + r * cos(t), cy + r * sin(t)]);
    }
    return points;
}

// A part's outline as loops of points [x, y, bulge] (micrometres): { outer, holes }. The outer loop runs
// counterclockwise, holes clockwise. Only holes through the whole part are kept, never pockets. An outline
// that is not one simple loop is its rectangle.
function nestLoops(outline is map, flat is map) returns map
{
    const rectangle = { "outer" : [[0, 0, 0], [flat.w, 0, 0], [flat.w, flat.h, 0], [0, flat.h, 0]], "holes" : [] };
    if (outline.all == undefined || size(outline.all) == 0)
        return rectangle;
    const pieces = outline.all;
    const groups = nestGroups(pieces);
    var outer = 0;
    for (var i = 1; i < size(groups); i += 1)
        if ((groups[i].x1 - groups[i].x0) * (groups[i].y1 - groups[i].y0) > (groups[outer].x1 - groups[outer].x0) * (groups[outer].y1 - groups[outer].y0))
            outer = i;
    if (!groups[outer].simple)
        return rectangle;
    const loop = nestWalk(mapArray(groups[outer].members, function(m) { return pieces[m]; }));
    var holes = [];
    for (var i = 0; i < size(groups); i += 1)
    {
        if (i == outer)
            continue;
        if (!nestGroupInside(groups[i], mapArray(groups[i].members, function(m) { return pieces[m]; }), loop))
            return rectangle;       // a piece outside the outer loop: not one outline
        var through = groups[i].simple;
        for (var m in groups[i].members)
            through = through && outline.levels[m] == 3;
        if (!through)
            continue;
        holes = append(holes, nestRing(nestWalk(mapArray(groups[i].members, function(m) { return pieces[m]; })), false, outline.centers));
    }
    return { "outer" : nestRing(loop, true, outline.centers), "holes" : holes };
}

// A walked loop as points [x, y, bulge], counterclockwise or clockwise: each point starts a straight piece
// (bulge 0) or an arc to the next point. Chords of one flat arc become one arc of at most half a turn; bulge is
// tan(angle / 4), positive counterclockwise. (nestWalk turns each piece around for a clockwise loop but keeps
// their order, so then the pieces are put in the other order first.)
function nestRing(walked is array, counterclockwise is boolean, centers is array) returns array
{
    var chain = walked;
    if (size(chain) > 1 && nestPointKey(chain[0][2], chain[0][3]) != nestPointKey(chain[1][0], chain[1][1]))
        chain = reverse(chain);
    var area = 0;
    for (var p in chain)
        area += p[0] * p[3] - p[2] * p[1];
    if ((area > 0) != counterclockwise)
        chain = mapArray(reverse(chain), function(q) { return nestFlip(q); });
    const count = size(chain);
    const arcOf = function(p) { return size(p) > 5 ? p[5] : -1; };
    // Start where an arc begins or at a straight piece, so no arc is cut in two by the start.
    var first = 0;
    for (var k = 0; k < count; k += 1)
        if (arcOf(chain[k]) < 0 || arcOf(chain[k]) != arcOf(chain[(k + count - 1) % count]))
        {
            first = k;
            break;
        }
    var points = [];
    var arc = -1;
    var sweep = 0;
    var start = undefined;
    for (var n = 0; n <= count; n += 1)
    {
        const p = n < count ? chain[(first + n) % count] : undefined;
        const a = p == undefined ? -1 : arcOf(p);
        var turn = 0;
        if (a >= 0)
        {
            const c = centers[a];
            const ux = p[0] - c[0];
            const uy = p[1] - c[1];
            const vx = p[2] - c[0];
            const vy = p[3] - c[1];
            turn = atan2(ux * vy - uy * vx, ux * vx + uy * vy) / radian;
        }
        // Ends snapped together (nestSnap, 5 micrometres) can make a half circle measure a little more.
        if (start != undefined && (a != arc || abs(sweep + turn) > PI + 0.01))
        {
            points = append(points, [start[0], start[1], tan(0.25 * clamp(sweep, -PI, PI) * radian)]);
            start = undefined;
        }
        if (p == undefined)
            break;
        if (a < 0)
        {
            points = append(points, [p[0], p[1], 0]);
            continue;
        }
        if (start == undefined)
        {
            start = [p[0], p[1]];
            arc = a;
            sweep = 0;
        }
        sweep += turn;
    }
    return points;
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
    for (var face in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
    {
        const p = evPlane(context, { "face" : face });
        const normal = flat.transform.linear * p.normal;
        if (normal[2] < -1 + 1e-9 && abs((flat.transform * p.origin)[2] / meter) < 1e-5)
            area += evArea(context, { "entities" : face });
    }
    return round(area / millimeter ^ 2 * 100);
}

// The parts as JSON for a layout tool, and their sizes as exported: { text, sizes }.
export function nestExport(context is Context, definition is map) returns map
{
    var parts = [];
    for (var item in nestItems(context, definition).items)
    {
        const flat = nestFlat(context, item);
        if (flat.error == undefined)
            parts = append(parts, { "item" : item, "body" : evaluateQuery(context, item.part)[0], "flat" : flat, "lock" : nestLock(item, definition.grain) });
    }
    const ids = nestIds(context, parts);
    const settings = nestSettings(definition);
    // Holes too small for the smallest part are left out: nothing can go in them.
    var smallest = 1e12;
    for (var part in parts)
        smallest = min(smallest, min(part.flat.w, part.flat.h));
    var pad = 0;
    var texts = [];
    var sizes = [];
    for (var i = 0; i < size(parts); i += 1)
    {
        const part = parts[i];
        const outline = nestOutline(context, part.body, part.flat);
        pad = max(pad, outline.curvePad == undefined ? outline.pad : outline.curvePad);
        const loops = nestLoops(outline, part.flat);
        const angles = nestAllowedAngles(part.lock);
        var holes = "";
        for (var hole in loops.holes)
        {
            var x0 = 1e12;
            var y0 = 1e12;
            var x1 = -1e12;
            var y1 = -1e12;
            var along = [];
            for (var k = 0; k < size(hole); k += 1)
                along = concatenateArrays([along, nestArcPoints(hole[k], hole[(k + 1) % size(hole)], hole[k][2], 16)]);
            for (var q in along)
            {
                x0 = min(x0, q[0]);
                y0 = min(y0, q[1]);
                x1 = max(x1, q[0]);
                y1 = max(y1, q[1]);
            }
            if (min(x1 - x0, y1 - y0) >= smallest + 2 * settings.nestedDistance)
                holes = holes ~ (holes == "" ? "" : ",") ~ nestJsonPoints(hole);
        }
        texts = append(texts, "{\"id\":\"" ~ ids[i] ~ "\",\"copies\":" ~ part.item.copies ~ ",\"w\":" ~ nestMm(part.flat.w) ~ ",\"h\":" ~ nestMm(part.flat.h) ~
                    (angles == undefined ? "" : ",\"angles\":[" ~ angles[0] ~ "," ~ angles[1] ~ "]") ~
                    ",\"outline\":" ~ nestJsonPoints(loops.outer) ~ (holes == "" ? "" : ",\"holes\":[" ~ holes ~ "]") ~ "}");
        sizes = append(sizes, { "exportedId" : ids[i], "exportedPart" : part.body, "exportedW" : part.flat.w, "exportedH" : part.flat.h,
                    "exportedArea" : nestFootprint(context, part.body, part.flat) });
    }
    // The distance the tool keeps: the real one, plus room for curves other than flat arcs, drawn as straight pieces, and for
    // rounding the points to 0.01 mm.
    const distance = 10 * ceil((settings.nestedDistance + ceil(2 * pad) + 20) / 10);
    var text = "{\"format\":\"nest-layout 2\",\"units\":\"mm\",\"sheet\":{\"width\":" ~ nestMm(settings.nestedWidth) ~ ",\"height\":" ~
        nestMm(settings.nestedHeight) ~ ",\"margin\":" ~ nestMm(settings.nestedMargin) ~ "},\"distance\":" ~ nestMm(distance) ~ ",\"parts\":[";
    for (var i = 0; i < size(texts); i += 1)
        text = text ~ (i == 0 ? "" : ",") ~ texts[i];
    return { "text" : text ~ "]}", "sizes" : sizes };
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
    definition.forTool = exported.text;
    definition.exported = exported.sizes;
    return definition;
}

function nestNumber(value, what is string) returns number
{
    if (!(value is number) || abs(value) > 1e9)
        throw regenError("In the layout, " ~ what ~ " needs to be a number.", ["layout"]);
    return value;
}

// The pasted layout as placements for nestPlace. Parts changed since the export get none, so they are parked.
export function nestReadLayout(context is Context, definition is map, parts is array) returns array
{
    var data = undefined;
    try silent
    {
        data = parseJson(definition.layout);
    }
    if (data == undefined)
        throw regenError("The layout is not valid JSON. Paste the layout tool's whole answer.", ["layout"]);
    const list = data is array ? data : (data is map ? data.placements : undefined);
    if (!(list is array))
        throw regenError("The layout needs a \"placements\" list.", ["layout"]);
    // Which part each id stands for. Export stored the parts with their ids: Onshape does not let a
    // feature read part names while it rebuilds.
    var ids = makeArray(size(parts), undefined);
    var exported = makeArray(size(parts), undefined);
    var index = {};
    for (var e in definition.exported)
    {
        const found = e.exportedPart == undefined ? [] : evaluateQuery(context, e.exportedPart);
        for (var i = 0; i < size(parts); i += 1)
            if (size(found) > 0 && found[0] == parts[i].body && ids[i] == undefined)
            {
                ids[i] = e.exportedId;
                exported[i] = e;
                index[e.exportedId] = i;
            }
    }
    // Parts new or changed since the export: the layout was made for other shapes.
    var changed = [];
    var names = "";
    for (var i = 0; i < size(parts); i += 1)
    {
        const before = exported[i];
        if (before == undefined || abs(before.exportedW - parts[i].flat.w) > NEST_TOLERANCE || abs(before.exportedH - parts[i].flat.h) > NEST_TOLERANCE ||
            (before.exportedArea != undefined && before.exportedArea != 0 &&
                abs(before.exportedArea - nestFootprint(context, parts[i].body, parts[i].flat)) > max(2, before.exportedArea * 1e-6)))
        {
            changed = append(changed, parts[i].body);
            if (ids[i] != undefined)
                names = names ~ (names == "" ? "" : ", ") ~ "\"" ~ ids[i] ~ "\"";
        }
    }
    if (size(changed) > 0)
        throw regenError((size(changed) == 1 ? "A part is" : size(changed) ~ " parts are") ~ " new or changed since Export" ~ (names == "" ? "" : ": " ~ names) ~
                    ". Export and lay out again.", ["layout"], qUnion(changed));
    var used = {};
    var next = makeArray(size(parts), 0);
    var placements = [];
    for (var e in list)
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
        placements = append(placements, { "placedPart" : part.body, "copy" : copy, "sheet" : sheet, "x" : x * 1000, "y" : y * 1000,
                    "angle" : angle * 1000, "w" : part.flat.w, "h" : part.flat.h, "lock" : part.lock });
    }
    return placements;
}
