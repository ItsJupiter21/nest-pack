FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");

// Nest's shared parts: the enums and bounds, units, how a part lies flat, and the settings.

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

export const NEST_THICKNESS = { (meter) : [0.00001, 0.006, 5], (millimeter) : 6, (inch) : 0.25 } as LengthBoundSpec;
// The defaults fit the CNC router: 1000 mm of travel along X and 600 mm along Y.
export const NEST_SHEET_WIDTH = { (meter) : [0.001, 1, 50], (millimeter) : 1000, (inch) : 39 } as LengthBoundSpec;
export const NEST_SHEET_HEIGHT = { (meter) : [0.001, 0.6, 50], (millimeter) : 600, (inch) : 23.5 } as LengthBoundSpec;
export const NEST_DISTANCE = { (meter) : [0, 0.01, 5], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
export const NEST_MARGIN = { (meter) : [0, 0.01, 5], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;
export const NEST_COPIES = { (unitless) : [1, 1, 500] } as IntegerBoundSpec;
export const NEST_INT = { (unitless) : [-1e9, 0, 1e9] } as IntegerBoundSpec;

export const NEST_TOLERANCE = 2;                 // micrometres
export const NEST_SAME_THICKNESS = 10;           // micrometres
export const NEST_SAG = 60;                      // micrometres a curve may bulge past its straight pieces
export const NEST_TRIES = 400;                   // how many parts to place while searching for the best layout of a sheet, about
export const NEST_TOOL_LINK = "https://itsjupiter21.github.io/nest-pack/#nest";        // the layout tool made for the External tab
export const NEST_VARIABLE = "nestNextY";        // where the next Nest feature's sheets start
export const NEST_ATTRIBUTE = "nestPlaced";
export const NEST_SHEET_ATTRIBUTE = "nestSheet";
export const NEST_SHEET_COLOR = color(0.8, 0.65, 0.45, 0.2);      // see-through, so the parts show inside the sheet

// ---- units ----

export function nestUm(value is ValueWithUnits) returns number
{
    return round(value / meter * 1e6);
}

// Rounded up, ignoring rounding noise: a stored size is never smaller than the part.
export function nestUmUp(value is ValueWithUnits) returns number
{
    return ceil(value / meter * 1e6 - 0.01);
}

export function nestLength(um is number) returns ValueWithUnits
{
    return um * 1e-6 * meter;
}

// [0, 1, ... n - 1], always whole numbers (std's range is not exactly whole for every length).
export function nestCount(n is number) returns array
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
// A part's thickness (micrometres) with the up direction and the box it was measured in: { t, up, bounds }, or undefined.
// (Sheet layout's frame is that box: nestFlat takes up and bounds from here rather than measuring the part again.)
function nestThickness(context is Context, body is Query, topFace is Query)
{
    const up = nestUp(context, body, topFace);
    if (up == undefined)
        return undefined;
    const cs = coordSystem(vector(0, 0, 0) * meter, nestReference(up), up);
    const bb = evBox3d(context, { "topology" : body, "cSys" : cs, "tight" : true });
    return { "t" : nestUm(bb.maxCorner[2] - bb.minCorner[2]), "up" : up, "bounds" : bb };
}

// The parts to nest: { items, found }. Picking by thickness adds every other solid of that thickness to
// the listed ones, except left out parts, sheets and parts another Nest has placed. "found" counts the
// thicknesses that were seen (micrometres), for the error message.
export function nestItems(context is Context, definition is map) returns map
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
        const measured = nestThickness(context, body, qNothing());
        if (measured == undefined)
            continue;
        const t = measured.t;
        found[t] = (found[t] == undefined ? 0 : found[t]) + 1;
        if (abs(t - nestUm(definition.thickness)) <= NEST_SAME_THICKNESS)
            items = append(items, { "part" : body, "copies" : 1, "topFace" : qNothing(), "keepGrain" : false, "grainEdge" : qNothing(),
                        "up" : measured.up, "bounds" : measured.bounds });
    }
    return { "items" : items, "found" : found };
}

// How a part lies flat: { transform, w, h, t } with whole-micrometre sizes, or { error }.
// The result depends on the part's shape only, not on how it lies in the world or the order of its edges.
// One exception: a part whose two sides are equally large (a plain plate) is turned over when its source
// is; picking a top face prevents that.
export function nestFlat(context is Context, item is map) returns map
{
    const body = item.part;
    // (a part picked by its thickness was measured already: nestItems)
    const up = item.up != undefined ? item.up : nestUp(context, body, item.topFace);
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
    else if (item.asDrawn == true)
        return nestFlatAt(context, body, up, x, y, 0, item.bounds);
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

// The part as it lies in its Part Studio, turned `angle` degrees: for a layout tool that packs outlines and turns the parts
// itself (Sheet layout). The box of least area only helps a packer of boxes (Nest's own): for outlines it can turn a plate
// so that it fits the sheet only on the slant (a turret plate drawn square on came out at 39°: 633 × 609 for 800 × 496).
function nestFlatAt(context is Context, body is Query, up is Vector, x is Vector, y is Vector, angle is number, bounds) returns map
{
    const cs = coordSystem(vector(0, 0, 0) * meter, x * cos(angle * degree) + y * sin(angle * degree), up);
    // (bounds: the part's box in this frame, measured already at angle 0)
    const bb = bounds != undefined && angle == 0 ? bounds : evBox3d(context, { "topology" : body, "cSys" : cs, "tight" : true });
    const d = (bb.maxCorner - bb.minCorner) / meter;
    return { "transform" : transform(-bb.minCorner) * fromWorld(cs), "w" : nestUmUp(d[0] * meter), "h" : nestUmUp(d[1] * meter), "t" : nestUm(d[2] * meter) };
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
export function nestSlot(p is map) returns map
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

// Turns a part lying flat over about its frame's y axis and keeps it in its box: x becomes w - x, z becomes t - z. Seen
// from above, its outline is mirrored about the line x = w / 2.
export function nestTurnOver(flat is map) returns Transform
{
    return transform(vector(nestLength(flat.w), 0 * meter, nestLength(flat.t))) *
        rotationAround(line(vector(0, 0, 0) * meter, vector(0, 1, 0)), 180 * degree);
}

// Turn about the origin by an angle in degrees, then move.
export function nestTurn(move is Vector, angle is number) returns Transform
{
    return transform(vector(move[0], move[1], 0 * meter)) *
        rotationAround(line(vector(0, 0, 0) * meter, vector(0, 0, 1)), angle * degree);
}

// 0: free to turn; 1 and 2: the grain must run along the sheet's width or height.
export function nestLock(item is map, grain is NestGrain) returns number
{
    if (!item.keepGrain)
        return 0;
    return grain == NestGrain.WIDTH ? 1 : 2;
}

// The settings a layout depends on, in micrometres.
export function nestSettings(definition is map) returns map
{
    return {
            "nestedWidth" : nestUm(definition.width),
            "nestedHeight" : nestUm(definition.height),
            "nestedMargin" : nestUmUp(definition.margin),
            "nestedDistance" : nestUmUp(definition.distance)
        };
}

// ---- parameters shared by the Local and External tabs, and Sheet layout ----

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
