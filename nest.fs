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
    for (var item in nestItems(context, definition).items)
    {
        const flat = nestFlat(context, item);
        if (flat.error != undefined)
            continue;       // the feature itself reports it
        for (var c = 0; c < item.copies; c += 1)
            rects = append(rects, { "index" : size(rects), "part" : item.part, "copy" : c, "w" : flat.w, "h" : flat.h,
                        "lock" : nestLock(item, definition.grain) });
    }
    const margin = settings.nestedMargin;
    const packed = nestPack(rects, settings.nestedWidth - 2 * margin, settings.nestedHeight - 2 * margin, settings.nestedDistance);
    var placements = [];
    for (var p in packed.placed)
        placements = append(placements, {
                    "placedPart" : p.part,
                    "copy" : p.copy,
                    "sheet" : p.sheet,
                    // A turned part swings to negative x, so it moves right by its own height.
                    "x" : margin + p.x + (p.turned ? p.h : 0),
                    "y" : margin + p.y,
                    "angle" : p.turned ? 90000 : 0,
                    "w" : p.w,
                    "h" : p.h,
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
            const names = mapArray(range(1, n), function(c) { return "c" ~ c; });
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
        var parkY = 0 * meter;
        var changed = 0;
        var tooBig = 0;
        var count = 0;
        const margin = nestUmUp(definition.margin);
        for (var part in parts)
            for (var c = 0; c < size(part.copies); c += 1)
            {
                const p = part.spots[c];
                var place = identityTransform();
                if (p != undefined)
                    place = nestTurn(vector(pitch * p.sheet + nestLength(p.x), nestLength(p.y)), p.angle / 1000);
                else
                {
                    // Parked left of the first sheet, clear of everything.
                    const w = nestLength(part.flat.w);
                    place = nestTurn(vector(-width * 0.1 - w, parkY), 0);
                    parkY += nestLength(part.flat.h + definition.nestedDistance);
                    parked = append(parked, part.copies[c]);
                    const spot = nestSpot([{ "x" : 0, "y" : 0, "w" : nestUm(definition.width) - 2 * margin, "h" : nestUm(definition.height) - 2 * margin }],
                        part.flat.w, part.flat.h, part.lock);
                    if (spot == undefined)
                        tooBig += 1;
                    else
                        changed += 1;
                }
                opTransform(context, id + ("place" ~ count), { "bodies" : part.copies[c], "transform" : base * place * part.flat.transform });
                setAttribute(context, { "entities" : part.copies[c], "name" : NEST_ATTRIBUTE, "attribute" : true });
                count += 1;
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
    }, { "pick" : NestPick.PICK, "thickness" : 6 * millimeter, "leaveOut" : qNothing(), "items" : [], "margin" : 10 * millimeter, "distance" : 7 * millimeter, "grain" : NestGrain.WIDTH,
         "corner" : qNothing(), "outlines" : true, "stock" : false, "nested" : false, "nestedWidth" : 0, "nestedHeight" : 0,
         "nestedMargin" : 0, "nestedDistance" : 0, "placements" : [] });
