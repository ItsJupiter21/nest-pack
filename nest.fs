FeatureScript 3132;
import(path : "onshape/std/common.fs", version : "3132.0");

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

const NEST_THICKNESS = { (meter) : [0.00001, 0.006, 5], (millimeter) : 6, (inch) : 0.25 } as LengthBoundSpec;
const NEST_SHEET_WIDTH = { (meter) : [0.001, 0.6, 50], (millimeter) : 600, (inch) : 24 } as LengthBoundSpec;
const NEST_SHEET_HEIGHT = { (meter) : [0.001, 0.4, 50], (millimeter) : 400, (inch) : 16 } as LengthBoundSpec;
const NEST_DISTANCE = { (meter) : [0, 0.007, 5], (millimeter) : 7, (inch) : 0.28 } as LengthBoundSpec;
const NEST_MARGIN = { (meter) : [0, 0.01, 5], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
const NEST_COPIES = { (unitless) : [1, 1, 500] } as IntegerBoundSpec;
const NEST_INT = { (unitless) : [-1e9, 0, 1e9] } as IntegerBoundSpec;

const NEST_TOLERANCE = 2;                 // micrometres
const NEST_SAME_THICKNESS = 10;           // micrometres
const NEST_SAG = 60;                      // micrometres a curve may bulge past its straight pieces
const NEST_REFILL = 1200;                 // how many positions to try in the space that opened up, about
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

// ---- closing gaps: sliding the packed parts together by their outlines ----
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
        var points = [];
        for (var l in evEdgeTangentLines(context, { "edge" : edge, "parameters" : parameters }))
        {
            const x = l.origin[0].value;
            const y = l.origin[1].value;
            const z = l.origin[2].value;
            points = append(points, [1e6 * (m[0][0] * x + m[0][1] * y + m[0][2] * z + x0), 1e6 * (m[1][0] * x + m[1][1] * y + m[1][2] * z + y0)]);
        }
        if (straight)
            return { "points" : points, "pad" : 0 };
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
            return { "points" : kept, "pad" : sag > 20 * NEST_SAG ? undefined : (sag < 0.01 ? 0 : 1.5 * sag) };
        n = min(256, max(n + 2, ceil(1.02 * n * sqrt(sag / NEST_SAG))));       // the bulge shrinks with n squared
    }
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

// The outline of a part: { pieces : [[x1, y1, x2, y2, pad]], pad, plain, loop }. "plain" marks a plain
// rectangle, "loop" pieces that are one counterclockwise loop.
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
    var seen = {};
    var pad = 0;
    for (var straight in [true, false])
        for (var edge in evaluateQuery(context, straight ? lines : qSubtraction(edges, lines)))
        {
            const found = nestEdgePoints(context, edge, flat.transform, straight);
            if (found.pad == undefined)
                return rectangle;
            for (var i = 0; i + 1 < size(found.points); i += 1)
            {
                const a = found.points[i];
                const b = found.points[i + 1];
                const ka = nestPointKey(a[0], a[1]);
                const kb = nestPointKey(b[0], b[1]);
                if (ka == kb)
                    continue;       // an upright edge
                // The same edge at the top and the bottom is kept once.
                if (seen[ka ~ ";" ~ kb] == true || seen[kb ~ ";" ~ ka] == true)
                    continue;
                seen[ka ~ ";" ~ kb] = true;
                pieces = append(pieces, [a[0], a[1], b[0], b[1], found.pad]);
            }
            pad = max(pad, found.pad);
        }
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
    return isPlain ? rectangle : { "pieces" : pieces, "pad" : pad, "plain" : false, "loop" : outer.loop };
}

// Leaves out holes and pockets: groups of joined pieces that lie inside the outermost group, when that
// is a simple loop. Returns { pieces, loop }.
function nestOuter(pieces is array) returns map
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
    var outer = 0;
    for (var i = 1; i < size(groups); i += 1)
        if ((groups[i].x1 - groups[i].x0) * (groups[i].y1 - groups[i].y0) > (groups[outer].x1 - groups[outer].x0) * (groups[outer].y1 - groups[outer].y0))
            outer = i;
    if (!groups[outer].simple)
        return { "pieces" : pieces, "loop" : false };
    const loop = nestWalk(mapArray(groups[outer].members, function(m) { return pieces[m]; }));
    var kept = loop;
    for (var i = 0; i < size(groups); i += 1)
        if (i != outer && !nestGroupInside(groups[i], loop))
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
            p = [p[2], p[3], p[0], p[1], p[4]];
    }
    return area > 0 ? walk : mapArray(walk, function(q) { return [q[2], q[3], q[0], q[1], q[4]]; });
}

// True when no piece of the loop comes near the group's box and the box lies inside the loop.
function nestGroupInside(g is map, loop is array) returns boolean
{
    const x0 = g.x0 - NEST_SAG * 2;
    const x1 = g.x1 + NEST_SAG * 2;
    const y0 = g.y0 - NEST_SAG * 2;
    const y1 = g.y1 + NEST_SAG * 2;
    var inside = false;
    for (var p in loop)
    {
        if (max(p[0], p[2]) >= x0 && min(p[0], p[2]) <= x1 && max(p[1], p[3]) >= y0 && min(p[1], p[3]) <= y1)
        {
            const dx = p[2] - p[0];
            const dy = p[3] - p[1];
            var low = 1e30;
            var high = -1e30;
            for (var c in [[x0, y0], [x1, y0], [x0, y1], [x1, y1]])
            {
                const side = dx * (c[1] - p[1]) - dy * (c[0] - p[0]);
                low = min(low, side);
                high = max(high, side);
            }
            if (low <= 0 && high >= 0)
                return false;
        }
        if ((p[1] > y0) != (p[3] > y0) && x0 < p[0] + (y0 - p[1]) / (p[3] - p[1]) * (p[2] - p[0]))
            inside = !inside;
    }
    return inside;
}

// An outline prepared for sliding along one axis, for a part turned by 0 or 90 degrees. In pieces and
// points "a" runs along the slide and "c" across it: pieces [cLow, cHigh, aLow, aHigh, pad, length, highest
// a, lowest a] sorted by cLow, points [c, a, pad] sorted by c. Only the side that can touch is kept: facing
// down the slide for the part that moves ("front"), up for the one that stays ("back").
function nestProfile(outline is map, flat is map, turned is boolean, axis is number) returns map
{
    var sides = [];
    for (var front in [true, false])
    {
        var pieces = [];
        var known = {};
        var points = [];
        for (var p in outline.pieces)
        {
            const u = turned ? [flat.h - p[1], p[0], flat.h - p[3], p[2]] : p;
            const a1 = axis == 0 ? u[0] : u[1];
            const c1 = axis == 0 ? u[1] : u[0];
            const a2 = axis == 0 ? u[2] : u[3];
            const c2 = axis == 0 ? u[3] : u[2];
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
    const mover = { "profile" : state.profiles[me.key ~ "/" ~ me.turned ~ "/" ~ axis], "a" : me.at[axis], "c" : me.at[across] };
    for (var n in near)
    {
        if (free < 1 || n.bare >= free)
            break;
        const other = state.parts[n.j];
        free = nestSlide(mover, { "profile" : state.profiles[other.key ~ "/" ~ other.turned ~ "/" ~ axis],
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

// Part i moved to where it reaches least far right on a sheet, coming in from the right at the heights where
// it lines up with the parts there. Undefined when that is not below "limit".
function nestRefill(state is map, i is number, sheet is number, limit is number)
{
    const start = state.parts[i];
    var best = undefined;
    state.parts[i].sheet = sheet;
    for (var turned in [false, true])
    {
        if ((start.lock == 1 && turned) || (start.lock == 2 && !turned))
            continue;
        const dims = turned == start.turned ? start.dims : [start.dims[1], start.dims[0]];
        if (dims[0] >= limit || dims[0] > state.width || dims[1] > state.height)
            continue;
        state.parts[i].dims = dims;
        state.parts[i].turned = turned;
        var heights = {};
        heights[0] = true;
        heights[state.height - dims[1]] = true;
        for (var j = 0; j < size(state.parts); j += 1)
        {
            const other = state.parts[j];
            if (j == i || other.sheet != sheet)
                continue;
            const apart = ceil(state.gap + start.pad + other.pad);
            for (var y in [other.at[1] + other.dims[1] + apart, other.at[1] - dims[1] - apart])
                if (y >= 0 && y + dims[1] <= state.height)
                    heights[y] = true;
        }
        for (var y, known in heights)
        {
            // Clear of everything on the sheet, then left, down and left.
            state.parts[i].at = [2 * (state.width + start.dims[0] + start.dims[1] + state.gap), y];
            state.parts[i].at[0] -= nestFree(state, i, 0);
            if (state.parts[i].at[0] + dims[0] > min(limit - 100, state.width) + dims[0])
                continue;       // sliding down cannot help enough
            state.parts[i].at[1] -= nestFree(state, i, 1);
            state.parts[i].at[0] -= nestFree(state, i, 0);
            const reach = state.parts[i].at[0] + dims[0];
            if (reach <= state.width && reach < limit - 100 && (best == undefined || reach < best.at[0] + best.dims[0]))
                best = state.parts[i];
        }
    }
    return best;
}

function nestReachOf(part is map) returns number
{
    return part.at[0] + part.dims[0];
}

// Slides packed parts together by their outlines, then moves parts into the space that opened up: off the
// last sheet if they fit on an earlier one, and away from the last sheet's right end. Parts are { key,
// sheet, x, y, w, h (as lying), turned, lock }; outlines are looked up by key: { outline, flat }. Returns
// the parts with new sheet, x, y, w, h and turned.
export function nestCloseGaps(parts is array, outlines is map, width is number, height is number, gap is number) returns array
{
    var state = { "parts" : [], "profiles" : {}, "gap" : gap, "width" : width, "height" : height };
    for (var part in parts)
    {
        for (var turned in [false, true])
            for (var axis in [0, 1])
            {
                const k = part.key ~ "/" ~ turned ~ "/" ~ axis;
                if (state.profiles[k] == undefined)
                    state.profiles[k] = nestProfile(outlines[part.key].outline, outlines[part.key].flat, turned, axis);
            }
        state.parts = append(state.parts, { "key" : part.key, "sheet" : part.sheet, "at" : [part.x, part.y], "dims" : [part.w, part.h],
                    "turned" : part.turned, "lock" : part.lock, "pad" : outlines[part.key].outline.pad });
    }
    state = nestSettle(state);

    var last = 0;
    for (var part in state.parts)
        last = max(last, part.sheet);
    var count = [];     // parts per sheet
    for (var s = 0; s <= last; s += 1)
        count = append(count, size(filter(state.parts, function(part) { return part.sheet == s; })));
    var tries = NEST_REFILL;
    // Off the last sheet, the biggest parts first (the order they were packed in).
    var open = true;
    while (open && last > 0)
    {
        for (var i = 0; i < size(state.parts); i += 1)
            for (var s = 0; s < last && state.parts[i].sheet == last && tries > 0; s += 1)
            {
                tries -= 4 * count[s];
                const spot = nestRefill(state, i, s, width + 101);
                if (spot != undefined)
                    state.parts[i] = spot;
            }
        open = false;
        for (var part in state.parts)
            open = open || part.sheet == last;
        open = !open;       // an emptied sheet: try the one before
        if (open)
            last -= 1;
    }
    // Away from the right end.
    for (var n = 0; n < size(state.parts) && tries > 0; n += 1)
    {
        tries -= 4 * count[last];
        var far = undefined;
        for (var i = 0; i < size(state.parts); i += 1)
            if (state.parts[i].sheet == last && (far == undefined || nestReachOf(state.parts[i]) > nestReachOf(state.parts[far])))
                far = i;
        const spot = nestRefill(state, far, last, nestReachOf(state.parts[far]));
        if (spot == undefined)
            break;
        state.parts[far] = spot;
    }
    state = nestSettle(state);

    var result = parts;
    for (var i = 0; i < size(parts); i += 1)
    {
        const part = state.parts[i];
        result[i] = mergeMaps(parts[i], { "sheet" : part.sheet, "x" : part.at[0], "y" : part.at[1], "w" : part.dims[0], "h" : part.dims[1], "turned" : part.turned });
    }
    return result;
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

// The packed parts, with w and h as they lie.
function nestLying(packed is map) returns array
{
    return mapArray(packed.placed, function(p)
        {
            return mergeMaps(p, { "w" : p.turned ? p.h : p.w, "h" : p.turned ? p.w : p.h });
        });
}

// How many sheets a layout takes and how far it reaches on the last one.
function nestEnd(lying is array) returns map
{
    var sheets = 0;
    var x = 0;
    for (var p in lying)
    {
        if (p.sheet + 1 > sheets)
            x = 0;
        sheets = max(sheets, p.sheet + 1);
        if (p.sheet + 1 == sheets)
            x = max(x, p.x + p.w);
    }
    return { "sheets" : sheets, "x" : x };
}

/**
 * Packs the parts when the Nest button is pressed, or when the distance, the way parts are picked or the
 * thickness of a nested feature is changed in its dialog. Anything else leaves the stored layout alone.
 */
export function nestEditLogic(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean,
    specifiedParameters is map, hiddenQueries is Query, clickedButton is string) returns map
{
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
        if (definition.closeGaps)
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
    const slide = definition.closeGaps && !plain;
    const margin = settings.nestedMargin;
    const width = settings.nestedWidth - 2 * margin;
    const height = settings.nestedHeight - 2 * margin;
    const distance = settings.nestedDistance;
    const packed = nestPack(rects, width, height, distance);
    var lying = nestLying(packed);
    if (slide)
    {
        // The little extra room can cost length or a sheet in a layout that fits exactly; then that stays.
        const roomy = nestPack(rects, width, height, gap);
        const closed = nestCloseGaps(nestLying(roomy), outlines, width, height, distance + 1);
        const before = nestEnd(lying);
        const after = nestEnd(closed);
        if (roomy.missing == packed.missing && (after.sheets < before.sheets || (after.sheets == before.sheets && after.x <= before.x)))
            lying = closed;
    }
    var placements = [];
    for (var p in lying)
        placements = append(placements, {
                    "placedPart" : p.part,
                    "copy" : p.copy,
                    "sheet" : p.sheet,
                    // A turned part swings to negative x, so it moves right by its own height.
                    "x" : margin + p.x + (p.turned ? p.w : 0),
                    "y" : margin + p.y,
                    "angle" : p.turned ? 90000 : 0,
                    "w" : p.turned ? p.h : p.w,
                    "h" : p.turned ? p.w : p.h,
                    "lock" : p.lock
                });
    definition.placements = placements;
    definition.nested = true;
    return mergeMaps(definition, settings);
}

// ---- the feature ----

annotation { "Feature Type Name" : "Nest",
        "Feature Type Description" : "Lays flat parts on sheets for cutting. Pick parts, set the sheet and press <b>Nest</b>. " ~
        "The layout stays as it is until Nest is pressed again, so rebuilding does not disturb CAM.",
        "Editing Logic Function" : "nestEditLogic" }
export const nest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Choose parts by", "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE, UIHint.SHOW_LABEL] }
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

            annotation { "Name" : "Copies (total)" }
            isInteger(item.copies, NEST_COPIES);

            annotation { "Name" : "Top face (default: largest face down)", "Filter" : EntityType.FACE && GeometryType.PLANE, "MaxNumberOfPicks" : 1 }
            item.topFace is Query;

            annotation { "Name" : "Keep grain direction" }
            item.keepGrain is boolean;

            if (item.keepGrain)
            {
                annotation { "Name" : "Edge along the grain", "Filter" : EntityType.EDGE && GeometryType.LINE, "MaxNumberOfPicks" : 1 }
                item.grainEdge is Query;
            }
        }

        annotation { "Name" : "Distance between parts", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "The smallest gap left between parts, usually the tool diameter plus a little. Changing it here nests again. It does not apply at the sheet's edge, which has its own margin." }
        isLength(definition.distance, NEST_DISTANCE);

        annotation { "Name" : "Close gaps (slower)", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "After packing, moves the parts together until their real outlines are the distance apart. Applies when Nest is pressed." }
        definition.closeGaps is boolean;

        annotation { "Name" : "Sheet width", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.width, NEST_SHEET_WIDTH);

        annotation { "Name" : "Sheet height", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.height, NEST_SHEET_HEIGHT);

        annotation { "Name" : "Sheet edge margin", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.margin, NEST_MARGIN);

        annotation { "Name" : "Sheet grain", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.grain is NestGrain;

        annotation { "Name" : "Sheet corner (default: part studio origin, or above the last Nest)", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
        definition.corner is Query;

        annotation { "Name" : "Sheet outlines", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.outlines is boolean;

        annotation { "Name" : "Sheet solids (for CAM stock)", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.stock is boolean;

        annotation { "Name" : "Nest" }
        isButton(definition.nest);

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
        // Every picked part, how it lies flat, and where its copies go.
        var parts = [];
        var bodies = [];
        const all = nestItems(context, definition);
        for (var item in all.items)
        {
            const body = evaluateQuery(context, item.part)[0];
            if (isIn(body, bodies))
                throw regenError("A part is listed twice. Use Copies instead.", ["items"], body);
            if (getAttribute(context, { "entity" : body, "name" : NEST_ATTRIBUTE }) != undefined)
                throw regenError("A part is already placed by another Nest feature.", ["items"], body);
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
        if (!definition.nested)
        {
            reportFeatureInfo(context, id, "Press Nest to lay out " ~ size(parts) ~ (size(parts) == 1 ? " part." : " different parts."));
            return;
        }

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
                    waiting = append(waiting, { "part" : part, "body" : body, "now" : now });
                else
                    kept = append(kept, { "slot" : slot, "body" : body });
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
                // Naming a sketch body is not documented, so a refusal only leaves the default name.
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
            problems = problems ~ changed ~ (changed == 1 ? " part is" : " parts are") ~ " new or changed. Press Nest again. ";
        if (size(parked) > 0)
            problems = problems ~ "Parked left of the sheets. ";
        const settings = nestSettings(definition);
        if (settings.nestedDistance != definition.nestedDistance)
            problems = problems ~ "The parts are " ~ definition.nestedDistance / 1000 ~ " mm apart, but the distance is now " ~
                settings.nestedDistance / 1000 ~ " mm. Press Nest again. ";
        if (settings.nestedWidth != definition.nestedWidth || settings.nestedHeight != definition.nestedHeight ||
            settings.nestedMargin != definition.nestedMargin)
            problems = problems ~ "The sheet size or margin changed. Press Nest again. ";
        if (problems != "")
        {
            if (size(parked) > 0)
                setErrorEntities(context, id, { "entities" : qUnion(parked) });
            reportFeatureWarning(context, id, problems);
        }
        else
            reportFeatureInfo(context, id, count ~ (count == 1 ? " part on " : " parts on ") ~ sheets ~ (sheets == 1 ? " sheet." : " sheets."));
    }, { "pick" : NestPick.PICK, "thickness" : 6 * millimeter, "leaveOut" : qNothing(), "items" : [], "closeGaps" : true, "margin" : 10 * millimeter, "distance" : 7 * millimeter, "grain" : NestGrain.WIDTH,
         "corner" : qNothing(), "outlines" : true, "stock" : false, "nested" : false, "nestedWidth" : 0, "nestedHeight" : 0,
         "nestedMargin" : 0, "nestedDistance" : 0, "placements" : [] });
