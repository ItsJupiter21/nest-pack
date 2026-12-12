FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "../nest.fs", version : "local");
import(path : "../sheetLayout.fs", version : "local");

// Local checks of the Nest feature (fsrun; see ../README.md). main() returns the laid-out model.

const MM = millimeter;

function check(ok is boolean, what is string)
{
    if (!ok)
        throw "FAILED: " ~ what;
    println("ok: " ~ what);
}

// A prism of the polygon (mm) with height t, then holes cut from the top: [x1, y1, x2, y2, depth].
function prism(context is Context, id is Id, points is array, t is number, cuts is array, move is Transform) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    skPolyline(sk, "p", { "points" : mapArray(append(points, points[0]), function(p) { return vector(p[0], p[1]) * MM; }) });
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk"), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : t * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qUnion(evaluateQuery(context, qCreatedBy(id + "ex", EntityType.BODY)));
    for (var i = 0; i < size(cuts); i += 1)
    {
        const c = cuts[i];
        fCuboid(context, id + ("cut" ~ i), { "corner1" : vector(c[0], c[1], t - c[4]) * MM, "corner2" : vector(c[2], c[3], t + 1) * MM });
        opBoolean(context, id + ("sub" ~ i), { "tools" : qCreatedBy(id + ("cut" ~ i), EntityType.BODY), "targets" : body, "operationType" : BooleanOperationType.SUBTRACTION });
    }
    opTransform(context, id + "move", { "bodies" : body, "transform" : move });
    return body;
}

function rect(w is number, h is number) returns array
{
    return [[0, 0], [w, 0], [w, h], [0, h]];
}

function item(part is Query, copies is number) returns map
{
    return { "part" : part, "copies" : copies, "topFace" : qNothing(), "keepGrain" : false, "grainEdge" : qNothing() };
}

function base(items is array) returns map
{
    return { "pick" : NestPick.PICK, "thickness" : 6 * MM, "leaveOut" : qNothing(), "items" : items, "byOutline" : false, "width" : 600 * MM, "height" : 400 * MM, "margin" : 10 * MM, "distance" : 7 * MM,
            "grain" : NestGrain.WIDTH, "corner" : qNothing(), "outlines" : true, "stock" : false, "nested" : false,
            "nestedWidth" : 0, "nestedHeight" : 0, "nestedMargin" : 0, "nestedDistance" : 0, "placements" : [] };
}

function press(context is Context, definition is map) returns map
{
    return nestEditLogic(context, newId() + "edit", definition, definition, false, {}, qNothing(), "nest");
}

function placed(context is Context) returns array
{
    return evaluateQuery(context, qHasAttribute("nestPlaced"));
}

function boxOf(context is Context, body is Query) returns Box3d
{
    return evBox3d(context, { "topology" : body, "tight" : true });
}

// Every placed part flat on z = 0, inside a sheet's margins, and at least the gap from the others.
function checkLayout(context is Context, definition is map, yBase is number, expected is number, what is string)
{
    const all = placed(context);
    var boxes = [];
    for (var b in all)
    {
        const bb = boxOf(context, b);
        const x0 = bb.minCorner[0] / MM;
        const x1 = bb.maxCorner[0] / MM;
        if (x0 < 0 || bb.minCorner[1] / MM < yBase)
            continue;           // parked, or another Nest's sheets
        if (bb.minCorner[1] / MM > yBase + definition.height / MM)
            continue;
        const sheet = floor(x0 / (definition.width / MM * 1.1));
        const left = sheet * definition.width / MM * 1.1;
        check(abs(bb.minCorner[2] / MM) < 1e-4, what ~ ": lies on z = 0");
        check(x0 > left + 10 - 2e-3 && x1 < left + definition.width / MM - 10 + 2e-3, what ~ ": inside the sheet in x");
        check(bb.minCorner[1] / MM > yBase + 10 - 2e-3 && bb.maxCorner[1] / MM < yBase + definition.height / MM - 10 + 2e-3, what ~ ": inside the sheet in y");
        boxes = append(boxes, bb);
    }
    for (var i = 0; i < size(boxes); i += 1)
        for (var j = 0; j < i; j += 1)
        {
            const a = boxes[i];
            const b = boxes[j];
            const dx = max(a.minCorner[0] - b.maxCorner[0], b.minCorner[0] - a.maxCorner[0]) / MM;
            const dy = max(a.minCorner[1] - b.maxCorner[1], b.minCorner[1] - a.maxCorner[1]) / MM;
            if (max(dx, dy) < 7 - 5e-3)
                throw "FAILED: " ~ what ~ ": gap " ~ max(dx, dy);
        }
    check(size(boxes) == expected, what ~ ": " ~ size(boxes) ~ " boxes on sheets, gaps hold");
}

function shortEdge(context is Context, body is Query) returns Query
{
    for (var e in evaluateQuery(context, qOwnedByBody(body, EntityType.EDGE)))
        if (abs(evAxis(context, { "axis" : e }).direction[1]) > 0.999)
            return e;
    throw "no edge";
}

function scene(context is Context) returns array
{
    const tilt = rotationAround(line(vector(3, 5, 7) * MM, normalize(vector(1, 2, 3))), 41 * degree);
    return [
            prism(context, newId() + "plate", rect(250, 120), 12, [], identityTransform()),
            prism(context, newId() + "ell", [[0, 0], [180, 0], [180, 40], [40, 40], [40, 150], [0, 150]], 12, [], tilt),
            prism(context, newId() + "ring", rect(160, 160), 12, [[30, 30, 130, 130, 20]], transform(vector(0, 0, 300) * MM)),
            prism(context, newId() + "pocket", rect(140, 90), 12, [[20, 20, 120, 70, 5]], tilt * transform(vector(0, 400, 0) * MM)),
            prism(context, newId() + "tri", [[0, 0], [90, 0], [20, 70]], 12, [], rotationAround(line(vector(0, 0, 0) * MM, vector(1, 0, 0)), 90 * degree))];
}

export function main()
{
    const context = newContext();
    const parts = scene(context);
    var definition = base([item(parts[0], 2), item(parts[1], 1), item(parts[2], 3), item(parts[3], 2), item(parts[4], 4)]);

    // Before the button nothing moves.
    const before = boxOf(context, parts[1]).minCorner;
    nest(context, newId() + "idle", definition);
    check(tolerantEquals(before, boxOf(context, parts[1]).minCorner), "nothing moves before Nest is pressed");

    definition = press(context, definition);
    check(definition.nested && size(definition.placements) == 12, "12 parts placed by the button");
    definition.stock = true;
    nest(context, newId() + "nest", definition);
    check(size(placed(context)) == 12, "copies made");
    checkLayout(context, definition, 0, 12, "first nest");

    const solid = qCreatedBy(newId() + "nest" + "stock0", EntityType.BODY);
    check(getProperty(context, { "entity" : solid, "propertyType" : PropertyType.APPEARANCE }).alpha < 0.5, "sheet is see-through");
    check(getProperty(context, { "entity" : solid, "propertyType" : PropertyType.NAME }) == "Sheet 1", "sheet is named");

    // The pocket faces up: its floor and the rim around it both look up, only the base looks down.
    var ups = 0;
    var downs = 0;
    for (var f in evaluateQuery(context, qGeometry(qOwnedByBody(parts[3], EntityType.FACE), GeometryType.PLANE)))
    {
        const z = evPlane(context, { "face" : f }).normal[2];
        ups += z > 0.999 ? 1 : 0;
        downs += z < -0.999 ? 1 : 0;
    }
    check(ups == 2 && downs == 1, "pocket faces up");

    // Picking the pocket's rim side as the top gives the same; picking the base turns it over.
    const c2 = newContext();
    const q = prism(c2, newId() + "pocket", rect(140, 90), 12, [[20, 20, 120, 70, 5]], identityTransform());
    var d2 = base([item(q, 1)]);
    for (var f in evaluateQuery(c2, qOwnedByBody(q, EntityType.FACE)))
        if (evPlane(c2, { "face" : f }).normal[2] < -0.999)
            d2.items[0].topFace = f;
    nest(c2, newId() + "n", press(c2, d2));
    ups = 0;
    for (var f in evaluateQuery(c2, qOwnedByBody(q, EntityType.FACE)))
        ups += evPlane(c2, { "face" : f }).normal[2] > 0.999 ? 1 : 0;
    check(ups == 1, "a picked top face ends up on top");
    return context;
}

// A source part that is turned or moved must not turn or move its nested copy. Run with --entry turned.
export function turned()
{
    var context = newContext();
    const shapes = {
            "ell" : [[0, 0], [180, 0], [180, 40], [40, 40], [40, 150], [0, 150]],
            "square ell" : [[0, 0], [150, 0], [150, 40], [40, 40], [40, 150], [0, 150]],
            "triangle" : [[0, 0], [90, 0], [20, 70]],
            "isosceles" : [[0, 0], [100, 0], [50, 80]],
            "tee" : [[0, 0], [120, 0], [120, 30], [75, 30], [75, 100], [45, 100], [45, 30], [0, 30]] };
    const zAxis = line(vector(0, 0, 0) * MM, vector(0, 0, 1));
    for (var name, points in shapes)
    {
        var first = undefined;
        for (var angle in [0, 90, 180, 217, 270, 331])
        {
            context = newContext();
            const part = prism(context, newId() + "p", points, 12, [], transform(vector(31, -77, 13) * MM) * rotationAround(zAxis, angle * degree));
            nest(context, newId() + "n", press(context, base([item(part, 1)])));
            const bb = boxOf(context, part);
            const now = [bb.minCorner, bb.maxCorner, evApproximateCentroid(context, { "entities" : part })];
            if (first == undefined)
                first = now;
            for (var i = 0; i < 3; i += 1)
                check(norm(now[i] - first[i]) < 0.02 * MM, name ~ " turned by " ~ angle ~ ": check " ~ i);
        }
    }
    return context;
}

// The distance between parts, measured between the solids. Run with --entry distances.
export function distances()
{
    var context = newContext();
    for (var mm in [0, 0.1, 1, 3.175, 6.35, 7, 12.345678, 25, 60])
    {
        context = newContext();
        const parts = scene(context);
        var d = base([item(parts[0], 2), item(parts[1], 2), item(parts[2], 2), item(parts[3], 3), item(parts[4], 5)]);
        d.distance = mm * MM;
        d = press(context, d);
        check(size(d.placements) == 14, "distance " ~ mm ~ ": all placed");
        nest(context, newId() + "n", d);
        const all = placed(context);
        check(size(all) == 14, "distance " ~ mm ~ ": all there");
        var least = 1e9;
        for (var i = 0; i < size(all); i += 1)
            for (var j = 0; j < i; j += 1)
                least = min(least, evDistance(context, { "side0" : all[i], "side1" : all[j] }).distance / MM);
        check(least > mm - 1e-3, "distance " ~ mm ~ ": never closer (" ~ roundToPrecision(least, 4) ~ ")");
        // Axis-aligned rectangles pack tight, so some pair is exactly that far apart.
        check(least < mm + 5e-3, "distance " ~ mm ~ ": not wasted either");
    }

    // No distance is kept at the sheet edge: two parts of 95 and a distance of 10 fill 200 exactly.
    const edge = [{ "index" : 0, "w" : 95000, "h" : 50000, "lock" : 0 }, { "index" : 1, "w" : 95000, "h" : 50000, "lock" : 0 }];
    check(nestPack(edge, 200000, 50000, 10000).sheets == 1, "distance only counts between parts");
    check(nestPack(edge, 200000, 50000, 10001).sheets == 2, "one micrometre more needs a second sheet");

    // Changing the distance: in the dialog it nests again, anything else does not; from outside it warns.
    context = newContext();
    const plate = prism(context, newId() + "p", rect(100, 60), 12, [], identityTransform());
    const old = press(context, base([item(plate, 4)]));
    var d = old;
    d.distance = 20 * MM;
    const again = nestEditLogic(context, newId() + "e", old, d, false, {}, qNothing(), "");
    check(again.nestedDistance == 20000 && again.placements != old.placements, "a new distance in the dialog nests again");
    var other = old;
    other.width = 500 * MM;
    check(nestEditLogic(context, newId() + "e", old, other, false, {}, qNothing(), "").placements == old.placements, "another field does not");
    check(nestEditLogic(context, newId() + "e", {}, old, true, {}, qNothing(), "").placements == old.placements, "opening the dialog does not");
    nest(context, newId() + "n", d);        // the distance changed through a variable, so the stored layout is used
    check(getFeatureWarning(context, newId() + "n") != undefined, "a distance changed from outside warns");
    return context;
}

// A second test set, run with --entry changes.
export function changes()
{
    var definition = {};
    // Same layout, but a part has grown, one has shrunk and a new one is picked.
    {
        const context = newContext();
        const parts = scene(context);
        definition = press(context, base([item(parts[0], 2), item(parts[1], 1), item(parts[2], 3)]));
    }
    const context = newContext();
    const grown = prism(context, newId() + "plate", rect(251, 120), 12, [], identityTransform());
    const same = prism(context, newId() + "ell", [[0, 0], [180, 0], [180, 40], [40, 40], [40, 150], [0, 150]], 12, [], identityTransform());
    const smaller = prism(context, newId() + "ring", rect(150, 150), 12, [[30, 30, 120, 120, 20]], identityTransform());
    const extra = prism(context, newId() + "extra", rect(50, 50), 12, [], identityTransform());
    for (var i = 0; i < size(definition.placements); i += 1)
    {
        const key = definition.placements[i].h;
        definition.placements[i].placedPart = key == 120000 ? grown : (key == 160000 ? smaller : same);
    }
    definition.items = [item(smaller, 3), item(grown, 2), item(same, 1), item(extra, 1)];
    nest(context, newId() + "nest", definition);
    checkLayout(context, definition, 0, 4, "after a change");
    const w = boxOf(context, grown).maxCorner[0];
    check(w < 0 * MM, "a grown part is parked");
    check(boxOf(context, extra).maxCorner[0] < 0 * MM, "a new part is parked");
    check(boxOf(context, smaller).minCorner[0] > 0 * MM, "a smaller part keeps its slot");

    // Order independence, grain and errors.
    const c2 = newContext();
    const a = prism(c2, newId() + "a", rect(200, 60), 5, [], identityTransform());
    const b = prism(c2, newId() + "b", rect(100, 60), 5, [], identityTransform());
    var d = base([item(a, 3), item(b, 2)]);
    d.items[0].keepGrain = true;
    d.items[0].grainEdge = shortEdge(c2, a);
    d.grain = NestGrain.WIDTH;
    d = press(c2, d);
    nest(c2, newId() + "n", d);
    const bb = boxOf(c2, a);
    check(abs((bb.maxCorner[0] - bb.minCorner[0]) / MM - 60) < 1e-3, "grain edge runs along the sheet width");
    checkLayout(c2, d, 0, 5, "grain");
    // With the grain the other way the same part turns; on a sheet it only fits turned, it stays off.
    const pieces = [{ "index" : 0, "w" : 60, "h" : 200, "lock" : 1 }];
    check(nestPack(pieces, 100, 250, 0).placed[0].turned == false, "grain along the width: not turned");
    check(nestPack(pieces, 250, 100, 0).missing == 1, "grain along the width: never turned to fit");
    check(nestPack([mergeMaps(pieces[0], { "lock" : 2 })], 250, 100, 0).placed[0].turned, "grain along the height: turned");
    check(nestPack([mergeMaps(pieces[0], { "lock" : 2 })], 100, 250, 0).missing == 1, "grain along the height: never left unturned");

    const c3 = newContext();
    const e = prism(c3, newId() + "e", rect(200, 60), 5, [], identityTransform());
    const f = prism(c3, newId() + "f", rect(100, 60), 6, [], identityTransform());
    var failed = false;
    try silent
    {
        nest(c3, newId() + "n", press(c3, base([item(e, 1), item(f, 1)])));
    }
    catch
    {
        failed = true;
    }
    check(failed || featureHasError(c3, newId() + "n"), "different thicknesses are refused");

    // Two Nests stack; a too-big part is parked; many sheets do not clash.
    const c4 = newContext();
    const g = prism(c4, newId() + "g", rect(500, 300), 5, [], identityTransform());
    const big = prism(c4, newId() + "big", rect(900, 300), 5, [], identityTransform());
    var d4 = press(c4, base([item(g, 14), item(big, 1)]));
    check(size(d4.placements) == 14 && d4.placements[13].sheet == 13, "14 sheets, big part left out");
    nest(c4, newId() + "n", d4);
    check(!featureHasError(c4, newId() + "n") && boxOf(c4, big).maxCorner[0] < 0 * MM, "a too-big part is parked");
    const h = prism(c4, newId() + "h", rect(80, 40), 3, [], identityTransform());
    var d5 = press(c4, base([item(h, 5)]));
    nest(c4, newId() + "n2", d5);
    check(boxOf(c4, h).minCorner[1] / MM > 440, "the second Nest starts above the first");
    checkLayout(c4, d5, 440, 5, "second nest");
    return c4;
}

// Choosing all parts of one thickness. Run with --entry thickness.
export function thickness()
{
    const context = newContext();
    const tilt = rotationAround(line(vector(3, 5, 7) * MM, normalize(vector(1, 2, 3))), 41 * degree);
    const a = prism(context, newId() + "a", rect(200, 60), 6, [], identityTransform());
    const b = prism(context, newId() + "b", rect(100, 60), 6, [[20, 20, 50, 50, 10]], tilt);
    const c = prism(context, newId() + "c", rect(100, 60), 5, [], transform(vector(0, 0, 100) * MM));
    const slim = prism(context, newId() + "slim", rect(60, 6), 50, [], transform(vector(0, 0, 200) * MM));   // 6 thick, standing on its edge
    const e = prism(context, newId() + "e", rect(80, 80), 6.005, [], transform(vector(0, 0, 400) * MM));
    const out = prism(context, newId() + "out", rect(70, 70), 6, [], transform(vector(0, 0, 500) * MM));
    fCylinder(context, newId() + "cyl", { "bottomCenter" : vector(0, 0, 600) * MM, "topCenter" : vector(0, 0, 640) * MM, "radius" : 3 * MM });
    opSphere(context, newId() + "ball", { "center" : vector(0, 0, 700) * MM, "radius" : 3 * MM });
    const where = function(body) { return boxOf(context, body).minCorner; };
    const cBefore = where(c);

    var d = base([item(b, 3)]);
    d.pick = NestPick.THICKNESS;
    d.leaveOut = out;
    d = press(context, d);
    check(size(d.placements) == 6, "thickness: 4 parts, one of them 3 times (" ~ size(d.placements) ~ ")");
    d.stock = true;
    nest(context, newId() + "n", d);
    check(size(placed(context)) == 6, "thickness: 6 placed");
    checkLayout(context, d, 0, 6, "thickness");
    check(tolerantEquals(cBefore, where(c)), "thickness: another thickness is left alone");
    check(size(evaluateQuery(context, qIntersection([qHasAttribute("nestPlaced"), out]))) == 0, "thickness: a left out part is left alone");

    // A second Nest of the same thickness must not take the first one's parts or its sheet solid.
    const aNow = where(a);
    const f = prism(context, newId() + "f", rect(30, 30), 6, [], transform(vector(0, 0, 900) * MM));
    var d2 = base([]);
    d2.pick = NestPick.THICKNESS;
    d2.leaveOut = out;
    d2 = press(context, d2);
    check(size(d2.placements) == 1, "thickness: a second Nest only takes the new part");
    nest(context, newId() + "n2", d2);
    check(tolerantEquals(aNow, where(a)) && where(f)[1] > 400 * MM, "thickness: the first Nest's parts stay");

    check(size(evaluateQuery(context, qIntersection([qHasAttribute("nestPlaced"), qHasAttribute("nestSheet")]))) == 0, "thickness: a sheet solid is not a part");

    // A part added after nesting is parked until Nest is pressed.
    const c3 = newContext();
    const a3 = prism(c3, newId() + "a", rect(200, 60), 6, [], identityTransform());
    var d3 = base([]);
    d3.pick = NestPick.THICKNESS;
    d3 = press(c3, d3);
    const late = prism(c3, newId() + "late", rect(50, 50), 6, [], identityTransform());
    nest(c3, newId() + "n", d3);
    check(boxOf(c3, late).maxCorner[0] < 0 * MM && boxOf(c3, a3).minCorner[0] > 0 * MM, "thickness: a new part is parked");
    check(getFeatureWarning(c3, newId() + "n") != undefined, "thickness: and it warns");

    // Changing the mode or the thickness in the dialog nests again; nothing else does.
    const c4 = newContext();
    const a4 = prism(c4, newId() + "a", rect(200, 60), 6, [], identityTransform());
    prism(c4, newId() + "b", rect(100, 60), 6, [], transform(vector(0, 0, 50) * MM));
    prism(c4, newId() + "c", rect(100, 60), 3, [], transform(vector(0, 0, 90) * MM));
    const picked = press(c4, base([item(a4, 1)]));
    var byThickness = picked;
    byThickness.pick = NestPick.THICKNESS;
    const second = nestEditLogic(c4, newId() + "e", picked, byThickness, false, {}, qNothing(), "");
    check(size(picked.placements) == 1 && size(second.placements) == 2, "thickness: switching the mode nests again");
    var thin = second;
    thin.items = [];
    thin.thickness = 3 * MM;
    check(size(nestEditLogic(c4, newId() + "e", second, thin, false, {}, qNothing(), "").placements) == 1, "thickness: a new thickness nests again");
    check(nestEditLogic(c4, newId() + "e", thin, thin, false, {}, qNothing(), "").placements == thin.placements, "thickness: no change, no nesting");
    thin.thickness = 4 * MM;
    nest(c4, newId() + "none", thin);
    check(featureHasError(c4, newId() + "none"), "thickness: none found is an error");
    println(getFeatureError(c4, newId() + "none"));
    return context;
}

// Every pair of placed parts on a sheet is at least the distance apart; returns the smallest distance (mm).
function leastDistance(context is Context, d is map, what is string) returns number
{
    const all = placed(context);
    var least = 1e9;
    for (var i = 0; i < size(all); i += 1)
    {
        const bb = boxOf(context, all[i]);
        const x = bb.minCorner[0] / MM;
        const left = floor(x / (d.width / MM * 1.1)) * d.width / MM * 1.1;
        const m = d.margin / MM - 2e-3;
        if (x < left + m || bb.maxCorner[0] / MM > left + d.width / MM - m || bb.minCorner[1] / MM < m || bb.maxCorner[1] / MM > d.height / MM - m)
            throw "FAILED: " ~ what ~ ": off the sheet";
        for (var j = 0; j < i; j += 1)
            least = min(least, evDistance(context, { "side0" : all[i], "side1" : all[j] }).distance / MM);
    }
    check(least > d.distance / MM - 1e-6, what ~ ": never closer (" ~ roundToPrecision(least, 4) ~ ")");
    return least;
}

// How far right the placed parts reach (mm).
function reach(context is Context) returns number
{
    var x = 0;
    for (var b in placed(context))
        x = max(x, boxOf(context, b).maxCorner[0] / MM);
    return x;
}

// The sheets used, and the biggest strip left on the last one (0 to 1 of the space inside the margins).
function leftOver(d is map) returns array
{
    var sheets = 0;
    var x = 0;
    var y = 0;
    for (var p in d.placements)
    {
        const q = p.angle / 90000;
        if (p.sheet + 1 > sheets)
        {
            sheets = p.sheet + 1;
            x = 0;
            y = 0;
        }
        if (p.sheet + 1 == sheets)
        {
            x = max(x, p.x + (q == 0 ? p.w : (q == 3 ? p.h : 0)));
            y = max(y, p.y + (q == 0 ? p.h : (q == 1 ? p.w : 0)));
        }
    }
    const m = d.margin / MM * 1000;
    const w = d.width / MM * 1000;
    const h = d.height / MM * 1000;
    return [sheets, max((w - m - x) / (w - 2 * m), (h - m - y) / (h - 2 * m))];
}

// Holes of radius r (mm) through the part, at [x, y] points.
function drill(context is Context, id is Id, body is Query, r is number, points is array)
{
    for (var i = 0; i < size(points); i += 1)
    {
        fCylinder(context, id + ("c" ~ i), { "bottomCenter" : vector(points[i][0], points[i][1], -100) * MM, "topCenter" : vector(points[i][0], points[i][1], 100) * MM, "radius" : r * MM });
        opBoolean(context, id + ("b" ~ i), { "tools" : qCreatedBy(id + ("c" ~ i), EntityType.BODY), "targets" : body, "operationType" : BooleanOperationType.SUBTRACTION });
    }
}

function disc(context is Context, id is Id, r is number, t is number) returns Query
{
    fCylinder(context, id, { "bottomCenter" : vector(0, 0, 0) * MM, "topCenter" : vector(0, 0, t) * MM, "radius" : r * MM });
    return qUnion(evaluateQuery(context, qCreatedBy(id, EntityType.BODY)));
}

// Sliding parts together by their outlines. Run with --entry gaps.
export function gaps()
{
    // Bars, a wide plate under them and a tee: its nose must come up to the bars, over the plate.
    var context = newContext();
    var off = 0;
    for (var close in [false, true])
    {
        context = newContext();
        const bar = prism(context, newId() + "bar", rect(150, 40), 12, [], identityTransform());
        const plate = prism(context, newId() + "plate", rect(230, 150), 12, [], identityTransform());
        const tee = prism(context, newId() + "tee", [[100, 0], [140, 0], [140, 360], [100, 360], [100, 320], [0, 300], [0, 240], [100, 220]], 12, [], identityTransform());
        var d = base([item(bar, 4), item(plate, 1), item(tee, 1)]);
        d.byOutline = close;
        d = press(context, d);
        nest(context, newId() + "n", d);
        check(size(placed(context)) == 6 && getFeatureWarning(context, newId() + "n") == undefined, "bars and tee: all placed");
        leastDistance(context, d, "bars and tee");
        if (!close)
            off = leftOver(d)[1];
        else
            off = leftOver(d)[1] - off;
    }
    println("reach " ~ off);
    check(off > 0.05, "bars and tee: the gap closes");

    // Many shapes at many distances: never closer, and the slide does use the outlines.
    for (var mm in [0, 0.1, 1, 3.175, 6.35, 7, 12.345678, 25, 60])
    {
        var reaches = [];
        for (var close in [false, true])
        {
            context = newContext();
            const parts = scene(context);
            const wheel = disc(context, newId() + "round", 45, 12);
            drill(context, newId() + "dr", wheel, 4, [[10, 10], [-20, 5]]);
            var d = base([item(parts[1], 2), item(parts[4], 4), item(wheel, 5), item(parts[3], 1)]);
            d.distance = mm * MM;
            d.byOutline = close;
            d = press(context, d);
            check(size(d.placements) == 12, "gaps at " ~ mm ~ ": all placed");
            nest(context, newId() + "n", d);
            check(getFeatureWarning(context, newId() + "n") == undefined, "gaps at " ~ mm ~ ": no warning");
            const least = leastDistance(context, d, "gaps at " ~ mm);
            check(least < mm + 0.2, "gaps at " ~ mm ~ ": not wasted");
            reaches = append(reaches, leftOver(d));
            for (var p in d.placements)
                if (p.x != floor(p.x) || p.y != floor(p.y))
                    throw "FAILED: not whole micrometres";
        }
        println("distance " ~ mm ~ ": sheets " ~ reaches[0][0] ~ " -> " ~ reaches[1][0] ~ ", left over " ~ reaches[0][1] ~ " -> " ~ reaches[1][1]);
        check(reaches[1][0] < reaches[0][0] || (reaches[1][0] == reaches[0][0] && reaches[1][1] >= reaches[0][1] - 1e-9), "gaps at " ~ mm ~ ": not worse than before");
    }
    return context;
}

// How long the button takes on a full job: 30 shaped parts with holes. Run with --entry speed.
export function speed()
{
    const context = newContext();
    var items = [];
    for (var i = 0; i < 10; i += 1)
    {
        const k = 60 + 9 * i;
        const tee = prism(context, newId() + ("tee" ~ i), [[40, 0], [40 + k, 0], [40 + k, 30], [70, 40], [70, 90 + i], [0, 90 + i], [0, 60], [40, 50]], 12, [], identityTransform());
        drill(context, newId() + ("hole" ~ i), tee, 3, [[50, 10], [55, 70], [30, 75]]);
        const wheel = disc(context, newId() + ("wheel" ~ i), 25 + 4 * i, 12);
        drill(context, newId() + ("bore" ~ i), wheel, 5, [[0, 0], [15, 0]]);
        items = concatenateArrays([items, [item(tee, 2), item(wheel, 1)]]);
    }
    var d = base(items);
    d.byOutline = true;
    d = press(context, d);
    check(size(d.placements) == 30, "speed: all placed");
    nest(context, newId() + "n", d);
    leastDistance(context, d, "speed");
    check(getFeatureWarning(context, newId() + "n") == undefined, "speed: no warning");
    println("reach " ~ leftOver(d)[0] ~ " sheets, left over " ~ leftOver(d)[1]);
    return context;
}

// Special shapes while closing gaps. Run with --entry shapes.
export function shapes()
{
    const ell = [[0, 0], [380, 0], [380, 100], [100, 100], [100, 380], [0, 380]];
    // By rectangles these need two sheets, by outlines the squares fit in the ell's hollow.
    var context = newContext();
    var a = prism(context, newId() + "a", ell, 12, [], identityTransform());
    var b = prism(context, newId() + "b", rect(250, 250), 12, [], identityTransform());
    var d = base([item(a, 1), item(b, 1)]);
    check(press(context, d).placements[1].sheet == 1, "shapes: two sheets by rectangles");
    d.byOutline = true;
    d = press(context, d);
    const interlocked = d;
    nest(context, newId() + "n", d);
    check(d.placements[0].sheet == 0 && d.placements[1].sheet == 0, "shapes: one sheet by outlines");
    leastDistance(context, d, "shapes: in the hollow");

    // The hollow is filled in later, in a box of the same size: the part that no longer fits is parked.
    context = newContext();
    a = prism(context, newId() + "a", rect(380, 380), 12, [], identityTransform());
    b = prism(context, newId() + "b", rect(250, 250), 12, [], identityTransform());
    d = interlocked;
    d.items = [item(a, 1), item(b, 1)];
    d.placements[0].placedPart = a;
    d.placements[1].placedPart = b;
    nest(context, newId() + "n", d);
    check(getFeatureWarning(context, newId() + "n") != undefined, "shapes: a filled hollow warns");
    check(evDistance(context, { "side0" : a, "side1" : b }).distance > 7 * MM - 0.001 * MM, "shapes: a filled hollow parks a part");
    check(abs(boxOf(context, b).minCorner[2]) < 1e-6 * meter, "shapes: the parked part lies flat");

    // Parts that fit exactly still do: 4 ells of 138.25 with 9 between them fill 580.
    context = newContext();
    a = prism(context, newId() + "a", [[0, 0], [138.25, 0], [138.25, 50], [50, 50], [50, 380], [0, 380]], 12, [], identityTransform());
    d = base([item(a, 4)]);
    d.distance = 9 * MM;
    d.byOutline = true;
    d = press(context, d);
    check(size(d.placements) == 4 && d.placements[3].sheet == 0, "shapes: an exact fit stays on one sheet");
    nest(context, newId() + "n", d);
    leastDistance(context, d, "shapes: exact fit");

    // Parts that fill the sheet to the last micrometre, by outline.
    context = newContext();
    a = prism(context, newId() + "a", [[0, 0], [580, 0], [580, 100], [300, 380], [0, 380]], 12, [], identityTransform());
    d = base([item(a, 1)]);
    d.byOutline = true;
    d = press(context, d);
    check(size(d.placements) == 1, "shapes: a part as big as the sheet");
    const pieces = { "pieces" : [[0, 0, 580000, 0, 0], [580000, 0, 580000, 100000, 0], [580000, 100000, 0, 380000, 0], [0, 380000, 0, 0, 0]],
            "pad" : 0, "plain" : false, "loop" : true };
    const full = nestPackOutlines([{ "index" : 0, "key" : 1, "w" : 580000, "h" : 380000, "lock" : 0 }],
        { 1 : { "outline" : pieces, "flat" : { "w" : 580000, "h" : 380000 } } }, 580000, 380000, 7000);
    check(full.missing == 0 && full.placed[0].x == 0 && full.placed[0].y == 0, "shapes: a part as big as the sheet, by outline");

    // A part pushed past one thing must not land on another, in a strip that was free before.
    for (var taken in [[[[90, 200]], [[0, 100]]], [[[0, 100]], [[90, 200]]]])
    {
        const strips = [[[0, 50]], [[0, 50]]];
        const seat = nestSeat(taken, { "w" : 50, "h" : 2, "step" : 1, "strips" : strips, "grown" : { "strips" : strips, "extra" : 0 } }, 1000, 2, 1, { "x" : 1, "y" : 0, "w" : 1, "h" : 1 }, undefined);
        check(seat.x == 200, "shapes: pushed past both");
    }

    // The grain by outline: free parts turn, locked ones never do.
    const arm = { 1 : { "outline" : { "pieces" : [[0, 0, 300000, 0, 0], [300000, 0, 0, 50000, 0], [0, 50000, 0, 0, 0]], "pad" : 0, "plain" : false, "loop" : true },
                "flat" : { "w" : 300000, "h" : 50000 } } };
    for (var lock in [1, 2])
        {
            var many = [];
            for (var i = 0; i < 5; i += 1)
                many = append(many, { "index" : i, "key" : 1, "w" : 300000, "h" : 50000, "lock" : lock });
            const result = nestPackOutlines(many, arm, 320000, 330000, 7000);
            check(result.missing == 0, "shapes: grain " ~ lock ~ ": all placed");
            for (var q in result.placed)
                if (q.turn % 2 != lock - 1 || q.lock != lock || q.w != (lock == 1 ? 300000 : 50000))
                    throw "FAILED: shapes: grain " ~ lock ~ " not kept by outline";
        }

    // A closed ring is not entered, however much room there is inside.
    context = newContext();
    a = prism(context, newId() + "a", rect(360, 360), 12, [[20, 20, 340, 340, 20]], identityTransform());
    b = prism(context, newId() + "b", [[0, 0], [150, 0], [150, 20], [20, 20], [20, 150], [0, 150]], 12, [], identityTransform());
    d = base([item(a, 1), item(b, 2)]);
    d.byOutline = true;
    d = press(context, d);
    nest(context, newId() + "n", d);
    leastDistance(context, d, "shapes: ring");

    // Grain stays while parts slide and refill.
    context = newContext();
    a = prism(context, newId() + "a", ell, 12, [], identityTransform());
    b = prism(context, newId() + "b", rect(270, 40), 12, [], identityTransform());
    d = base([item(a, 1), item(b, 4)]);
    d.items[1].keepGrain = true;
    d.items[1].grainEdge = shortEdge(context, b);
    d.byOutline = true;
    d = press(context, d);
    nest(context, newId() + "n", d);
    for (var p in d.placements)
        if (p.lock == 1 && p.angle != 0)
            throw "FAILED: shapes: grain turned";
    const bb = boxOf(context, b);
    check((bb.maxCorner[0] - bb.minCorner[0]) < 41 * MM, "shapes: the grain stays");
    leastDistance(context, d, "shapes: grain");

    // Something reaches into the hollow that the ell's own edges do not show: a round finger, then a
    // disc above it on a neck. Small squares must stay clear of both.
    for (var kind in ["finger", "overhang"])
    {
        context = newContext();
        a = prism(context, newId() + "a", ell, kind == "finger" ? 12 : 6, [], identityTransform());
        if (kind == "finger")
            fCylinder(context, newId() + "f", { "bottomCenter" : vector(50, 200, 6) * MM, "topCenter" : vector(330, 200, 6) * MM, "radius" : 6 * MM });
        else
        {
            fCylinder(context, newId() + "f", { "bottomCenter" : vector(60, 60, 8) * MM, "topCenter" : vector(60, 60, 12) * MM, "radius" : 90 * MM });
            fCylinder(context, newId() + "neck", { "bottomCenter" : vector(60, 60, 5) * MM, "topCenter" : vector(60, 60, 9) * MM, "radius" : 15 * MM });
        }
        opBoolean(context, newId() + "u", { "tools" : qUnion([a, qCreatedBy(newId() + "neck", EntityType.BODY), qCreatedBy(newId() + "f", EntityType.BODY)]), "operationType" : BooleanOperationType.UNION });
        b = prism(context, newId() + "b", rect(50, 50), 12, [], identityTransform());
        d = base([item(a, 1), item(b, 25)]);
        d.height = 450 * MM;
        d.byOutline = true;
        d = press(context, d);
        nest(context, newId() + "n", d);
        check(getFeatureWarning(context, newId() + "n") == undefined, "shapes: " ~ kind ~ ": no warning");
        leastDistance(context, d, "shapes: " ~ kind);
    }

    // Sides that are not plain: chamfered and filleted edges, a head wider than its foot, a hole from the
    // side, a disc with a round rim.
    context = newContext();
    var items = [];
    for (var kind in ["chamfer", "fillet", "head", "side hole", "round rim", "wedge"])
    {
        var q = qNothing();
        if (kind == "round rim")
        {
            q = disc(context, newId() + "rim", 40, 12);
            opFillet(context, newId() + "rimf", { "entities" : qOwnedByBody(q, EntityType.EDGE), "radius" : 5.9 * MM });
        }
        else
            q = prism(context, newId() + ("q" ~ kind), kind == "wedge" ? [[0, 0], [160, 0], [0, 90]] : [[0, 0], [120, 0], [120, 30], [45, 30], [30, 110], [0, 110]], kind == "head" ? 6 : 12, [], identityTransform());
        var up = qNothing();
        for (var f in evaluateQuery(context, qGeometry(qOwnedByBody(q, EntityType.FACE), GeometryType.PLANE)))
            if (evPlane(context, { "face" : f }).normal[2] > 0.999)
                up = f;
        if (kind == "chamfer")
            opChamfer(context, newId() + "ch", { "entities" : qAdjacent(up, AdjacencyType.EDGE, EntityType.EDGE), "chamferType" : ChamferType.EQUAL_OFFSETS, "width" : 3 * MM });
        if (kind == "fillet")
            opFillet(context, newId() + "fi", { "entities" : qAdjacent(up, AdjacencyType.EDGE, EntityType.EDGE), "radius" : 3 * MM });
        if (kind == "head")
        {
            fCylinder(context, newId() + "hc", { "bottomCenter" : vector(40, 35, 6) * MM, "topCenter" : vector(40, 35, 12) * MM, "radius" : 44 * MM });
            opBoolean(context, newId() + "hb", { "tools" : qUnion([q, qCreatedBy(newId() + "hc", EntityType.BODY)]), "operationType" : BooleanOperationType.UNION });
        }
        if (kind == "side hole")
        {
            fCylinder(context, newId() + "sc", { "bottomCenter" : vector(-10, 10, 6) * MM, "topCenter" : vector(40, 10, 6) * MM, "radius" : 2 * MM });
            opBoolean(context, newId() + "sb", { "tools" : qCreatedBy(newId() + "sc", EntityType.BODY), "targets" : q, "operationType" : BooleanOperationType.SUBTRACTION });
        }
        items = append(items, item(q, 2));
    }
    d = base(items);
    d.byOutline = true;
    d = press(context, d);
    check(size(d.placements) == 12, "shapes: sides: all placed");
    nest(context, newId() + "n", d);
    check(getFeatureWarning(context, newId() + "n") == undefined, "shapes: sides: no warning");
    leastDistance(context, d, "shapes: sides");
    return context;
}

// Side plates with a long arm, a round nose, a slope and a hollow (outline from Jupiter's DXF). By rectangles
// each takes a sheet. Run with --entry plates.
function sidePlate(context is Context, id is Id, holes is array, bore is number) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    const line = function(name, a, b) { skLineSegment(sk, name, { "start" : vector(a[0], a[1]) * MM, "end" : vector(b[0], b[1]) * MM }); };
    const arc = function(name, c, r, from, to)
        {
            const at = function(angle) { return vector(c[0] + r * cos(angle * degree), c[1] + r * sin(angle * degree)) * MM; };
            skArc(sk, name, { "start" : at(from), "mid" : at((from + to) / 2), "end" : at(to) });
        };
    const nose = [594.2159698893431, 24.2875];
    const knee = [388.6334418533748, 134.075];
    line("bottom", [0, 0], [nose[0], 0]);
    arc("nose", nose, 24.2875, -90, 60);
    line("slope", [nose[0] + 24.2875 * cos(60 * degree), nose[1] + 24.2875 * sin(60 * degree)], [knee[0] + 32 * cos(60 * degree), knee[1] + 32 * sin(60 * degree)]);
    arc("knee", knee, 32, 60, 90);
    line("shelf", [knee[0], 166.075], [222.2, 166.075]);
    arc("fillet", [222.2, 216.075], 50, 180, 270);
    line("wall", [172.2, 216.075], [172.2, 300.8875]);
    line("top", [172.2, 300.8875], [0, 300.8875]);
    line("left", [0, 300.8875], [0, 0]);
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk"), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : 12 * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qUnion(evaluateQuery(context, qCreatedBy(id + "ex", EntityType.BODY)));
    drill(context, id + "holes", body, 14.2875, holes);
    drill(context, id + "bore", body, bore, [[108.2, 141.7875]]);
    return body;
}

export function plates()
{
    var context = newContext();
    for (var distance in [3, 7, 9])
        for (var copies in [1, 2, 3])
        {
            context = newContext();
            const holes = [[285.7, 141.7875], [390.7, 141.7875], [503.283, 76.7875], [594.216, 24.2875]];
            const a = sidePlate(context, newId() + "a", holes, 32);
            const b = sidePlate(context, newId() + "b", holes, 14.2875);
            var d = base([item(a, copies), item(b, copies)]);
            d.width = 1000 * MM;
            d.height = 600 * MM;
            d.margin = 9 * MM;
            d.distance = distance * MM;
            var sheets = [0, 0];
            for (var p in press(context, d).placements)
                sheets[0] = max(sheets[0], p.sheet + 1);
            d.byOutline = true;
            d = press(context, d);
            check(size(d.placements) == 2 * copies, "plates: all placed");
            nest(context, newId() + "n", d);
            check(getFeatureWarning(context, newId() + "n") == undefined, "plates: no warning");
            leastDistance(context, d, "plates");
            for (var p in d.placements)
                sheets[1] = max(sheets[1], p.sheet + 1);
            println("plates " ~ 2 * copies ~ ", distance " ~ distance ~ ": sheets " ~ sheets[0] ~ " -> " ~ sheets[1] ~ ", left over " ~ leftOver(d)[1]);
            check(sheets[0] == 2 * copies && sheets[1] == (copies == 1 ? 1 : 2), "plates: three on a sheet");
            if (copies == 1)
                check(leftOver(d)[1] > 0.48, "plates: no taller together than one alone");
        }
    return context;
}

// ---- External Nest. Run with --entry external. ----

function extBase(items is array) returns map
{
    return mergeMaps(base(items), { "width" : 1000 * MM, "height" : 600 * MM, "runner" : NestRunner.EXTERNAL, "forTool" : "", "layout" : "", "exported" : [] });
}

// The id a part goes by: its name, with double quotes made single.
function nameOf(context is Context, body is Query) returns string
{
    return replace(getProperty(context, { "entity" : body, "propertyType" : PropertyType.NAME }), "\"", "'");
}

// Side plates, a plate with a hole through it and a pocket, and discs; all 12 mm.
function extScene(context is Context) returns array
{
    const holes = [[285.7, 141.7875], [390.7, 141.7875], [503.283, 76.7875], [594.216, 24.2875]];
    const plate = prism(context, newId() + "plate", rect(200, 100), 12, [[10, 10, 90, 90, 4], [110, 10, 190, 90, 13]], identityTransform());
    const parts = [sidePlate(context, newId() + "side", holes, 32), plate, disc(context, newId() + "disc", 20, 12)];
    const names = ["Side plate", "Plate \"A\"", "Disc"];
    for (var i = 0; i < 3; i += 1)
        setProperty(context, { "entities" : parts[i], "propertyType" : PropertyType.NAME, "value" : names[i] });
    return parts;
}

// The layout, as a layout tool would send it, of a definition's placements.
function layoutOf(context is Context, placements is array) returns string
{
    var text = "";
    for (var p in placements)
        text = text ~ (text == "" ? "" : ", ") ~ "{\"id\" : \"" ~ nameOf(context, p.placedPart) ~ "\", \"copy\" : " ~ p.copy ~ ", \"sheet\" : " ~ p.sheet ~
            ", \"x\" : " ~ p.x / 1000 ~ ", \"y\" : " ~ p.y / 1000 ~ ", \"angle\" : " ~ p.angle / 1000 ~ "}";
    return "{\"placements\" : [" ~ text ~ "]}";
}

function corners(context is Context) returns array
{
    var all = [];
    for (var b in placed(context))
    {
        const bb = boxOf(context, b);
        all = append(all, [roundToPrecision(bb.minCorner[0] / MM, 3), roundToPrecision(bb.minCorner[1] / MM, 3), roundToPrecision(bb.maxCorner[0] / MM, 3)]);
    }
    return sort(all, function(a, b) { return a[0] != b[0] ? a[0] - b[0] : (a[1] != b[1] ? a[1] - b[1] : a[2] - b[2]); });
}

// Twice the signed area of a loop given as flat x, y, bulge numbers, arcs included.
function ringArea(flat is array) returns number
{
    var area = 0;
    for (var i = 0; i < size(flat); i += 3)
    {
        const n = (i + 3) % size(flat);
        area += flat[i] * flat[n + 1] - flat[n] * flat[i + 1];
        if (flat[i + 2] != 0)
        {
            const theta = 4 * atan(flat[i + 2]) / radian;
            const r = arcRadius(flat, i);
            area += r * r * (theta - sin(theta * radian));
        }
    }
    return area;
}

// The radius of the arc that starts at flat[i].
function arcRadius(flat is array, i is number) returns number
{
    const n = (i + 3) % size(flat);
    const c = sqrt((flat[n] - flat[i]) ^ 2 + (flat[n + 1] - flat[i + 1]) ^ 2);
    return c / (2 * abs(sin(2 * atan(flat[i + 2]))));
}

// The radii of a loop's arcs, rounded to 0.01 mm, without repeats, smallest first.
function arcRadii(flat is array) returns array
{
    var radii = [];
    for (var i = 0; i < size(flat); i += 3)
        if (flat[i + 2] != 0 && !isIn(roundToPrecision(arcRadius(flat, i), 2), radii))
            radii = append(radii, roundToPrecision(arcRadius(flat, i), 2));
    return sort(radii, function(a, b) { return a - b; });
}

function exportOf(context is Context, d is map) returns map
{
    return nestEditLogic(context, newId() + "x", d, d, false, {}, qNothing(), "exportParts");
}

// Runs Nest on the External tab with a layout; returns its warning, or "error" when it fails.
function runExternal(context is Context, id is Id, d is map) returns string
{
    try silent
    {
        nest(context, id, d);
    }
    if (featureHasError(context, id))
        return "error: " ~ getFeatureError(context, id);
    const warning = getFeatureWarning(context, id);
    return warning == undefined ? "" : warning;
}

export function external()
{
    // The same layout as Nest's, sent through the text.
    var layout = "";
    var expected = [];
    {
        const context = newContext();
        const s = extScene(context);
        var d = extBase([item(s[0], 2), item(s[1], 2), item(s[2], 3)]);
        d.byOutline = true;
        d.runner = NestRunner.LOCAL;
        const nested = press(context, d);
        nest(context, newId() + "n", nested);
        expected = corners(context);
        layout = layoutOf(context, nested.placements);
    }
    const context = newContext();
    const s = extScene(context);
    var d = extBase([item(s[0], 2), item(s[1], 2), item(s[2], 3)]);
    d = exportOf(context, d);
    println("exported " ~ length(d.forTool) ~ " characters");
    const sent = parseJson(d.forTool);
    {
        const prefix = "https://itsjupiter21.github.io/nest-pack/#nest=";
        const carried = length(d.toolLink) > length(prefix) ? replace(replace(replace(replace(d.toolLink, "^.*#nest=", ""), "%20", " "), "%23", "#"), "%25", "%") : "";
        check(match(d.toolLink, "https://itsjupiter21\\.github\\.io/nest-pack/#nest=.*").hasMatch && carried == d.forTool && !match(d.toolLink, ".* .*").hasMatch,
            "export: the Link carries the exported parts after #nest=");
    }
    check(sent.format == "nest-layout 3" && sent.settings.sheet.width == 1000 && sent.settings.sheet.margin == 10 && size(sent.parts) == 3, "export: sheet and parts");
    check(sent.settings.distance == 7 && sent.settings.grain == "width", "export: the distance as set, nothing added (" ~ sent.settings.distance ~ ")");
    var byId = {};
    for (var p in sent.parts)
        byId[p.id] = p;
    const plate = byId[nameOf(context, s[1])];
    check(plate.copies == 2 && plate.w == 200 && plate.h == 100 && size(plate.outline) == 12 && arcRadii(plate.outline) == [], "export: the plate's outline");
    check(plate.holes != undefined && size(plate.holes) == 1 && size(plate.holes[0]) == 12, "export: the hole through it, not the pocket");
    check(plate.up == "fixed" && plate.t == 12 && match(plate.check, "200000,100000,1360000,8,(-?[0-9]+,){5}-?[0-9]+").hasMatch,
        "export: a pocket gives the plate a top side; its check: box, footprint, then the footprint's 8 edges (" ~ plate.check ~ ")");
    const side = byId[nameOf(context, s[0])];
    check(side.angles == undefined && size(side.holes) == 5 && side.up == "any", "export: side plate, every hole through it, either side up");
    check(arcRadii(side.outline) == [24.29, 32, 50] && size(side.outline) / 3 <= 10, "export: side plate corners are arcs, one per corner");
    check(size(side.holes[0]) == 6 && size(arcRadii(side.holes[0])) == 1 && abs(side.holes[0][2]) == 1 && abs(side.holes[0][5]) == 1, "export: the round hole is two half circles");
    const round = byId[nameOf(context, s[2])];
    check(round.outline == [20, 0, 1, 20, 40, 1] || round.outline == [20, 40, 1, 20, 0, 1] || (size(round.outline) == 6 && arcRadii(round.outline) == [20] && round.outline[2] == 1 && round.outline[5] == 1),
        "export: the disc is two counterclockwise half circles of radius 20");
    var turns = true;
    for (var p in sent.parts)
    {
        turns = turns && ringArea(p.outline) > 0;
        for (var hole in (p.holes == undefined ? [] : p.holes))
            turns = turns && ringArea(hole) < 0;
    }
    check(turns, "export: outlines run counterclockwise, holes clockwise");
    check(size(d.exported) == 3, "export: sizes kept");
    {
        // Arcs are exact: parts the exported distance apart pass, a little less fails.
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[2], 2)]));
        const gap = parseJson(e.forTool).settings.distance;
        const name = nameOf(c, t[2]);
        e.layout = "[{\"id\" : \"" ~ name ~ "\", \"x\" : 10, \"y\" : 10}, {\"id\" : \"" ~ name ~ "\", \"x\" : " ~ (50 + gap) ~ ", \"y\" : 10}]";
        check(runExternal(c, newId() + "e", e) == "", "layout: discs the exported distance apart are accepted");
        e.layout = "[{\"id\" : \"" ~ name ~ "\", \"x\" : 10, \"y\" : 10}, {\"id\" : \"" ~ name ~ "\", \"x\" : 56.99, \"y\" : 10}]";
        check(match(runExternal(c, newId() + "f", e), "error: .*closer.*").hasMatch, "layout: discs 6.99 mm apart are an error");
    }
    {
        // A slot 8 mm inside a cut corner: its box reaches past the cut, the slot does not (the arm plates).
        const c = newContext();
        const cut = plateFromCurves(c, newId() + "cut", [[1, 0, 0, 300, 0], [1, 300, 0, 300, 200], [1, 300, 200, 200, 300], [1, 200, 300, 0, 300], [1, 0, 300, 0, 0],
                    [1, 274.343, 214.343, 214.343, 274.343], [1, 214.343, 274.343, 211.515, 271.515],
                    [1, 211.515, 271.515, 271.515, 211.515], [1, 271.515, 211.515, 274.343, 214.343]], 6);
        const sentCut = parseJson(exportOf(c, extBase([item(cut, 1)])).forTool).parts[0];
        check(size(sentCut.outline) == 15, "export: a slot beside a slanted side keeps the outline (not its rectangle)");
    }

    d.layout = layout;
    var id = newId() + "e";
    check(runExternal(context, id, d) == "", "layout: applied without a warning");
    {
        // One feature, two tabs: settings and the Local layout stay when the tab changes.
        const c = newContext();
        const t = extScene(c);
        var local = press(c, mergeMaps(extBase([item(t[1], 2)]), { "runner" : NestRunner.LOCAL }));
        var outside = mergeMaps(local, { "runner" : NestRunner.EXTERNAL, "distance" : 12 * MM });
        outside = nestEditLogic(c, newId() + "x", local, outside, false, {}, qNothing(), "");
        check(outside.placements == local.placements && outside.nestedDistance == local.nestedDistance, "tabs: a new distance on the External tab does not nest again");
        const edited = nestEditLogic(c, newId() + "x", outside, mergeMaps(outside, { "toolLink" : "changed" }), false, {}, qNothing(), "");
        check(edited.toolLink == "", "tabs: the Link box is empty before Export, and put back when changed");
        outside = exportOf(c, outside);
        check(parseJson(outside.forTool).settings.distance == 12, "tabs: Export uses the distance set on the External tab");
        const back = nestEditLogic(c, newId() + "x", outside, mergeMaps(outside, { "runner" : NestRunner.LOCAL }), false, {}, qNothing(), "");
        check(back.placements == local.placements && back.forTool == outside.forTool, "tabs: back on Local, the layout and the export are kept");
        const warning = runExternal(c, newId() + "l", back);
        println("back on Local: " ~ warning);
        check(match(warning, ".*[Dd]istance.*").hasMatch, "tabs: Local keeps its stored layout and says the distance changed");
        check(runExternal(c, newId() + "m", mergeMaps(back, { "distance" : 7 * MM })) == "", "tabs: Local applies its stored layout");
    }
    check(corners(context) == expected, "layout: the same as Nest's");
    leastDistance(context, mergeMaps(d, { "distance" : 7 * MM }), "layout");

    // Problems in the layout.
    const name = nameOf(context, s[2]);
    const one = function(text) {
            const c = newContext();
            const t = extScene(c);
            var e = exportOf(c, extBase([item(t[0], 2), item(t[1], 2), item(t[2], 3)]));
            e.layout = text;
            return runExternal(c, newId() + "e", e);
        };
    const at = function(copy, x, y, angle) { return "{\"id\" : \"" ~ name ~ "\", \"copy\" : " ~ copy ~ ", \"x\" : " ~ x ~ ", \"y\" : " ~ y ~ ", \"angle\" : " ~ angle ~ "}"; };
    check(match(one("{\"placements\" : [" ~ at(0, 100, 100, 0) ~ "]}"), ".*not in the layout.*").hasMatch, "layout: parts left out are parked, with a warning");
    check(match(one("[" ~ at(0, 100, 100, 0) ~ "," ~ at(1, 100, 100, 0) ~ "]"), "error: .*closer than the distance.*").hasMatch, "layout: overlapping parts are an error");
    check(match(one("[" ~ at(0, 5, 100, 0) ~ "]"), "error: .*outside the sheet margins.*").hasMatch, "layout: past the margin is an error");
    check(match(one("{bad"), "error: .*not valid JSON.*").hasMatch, "layout: not JSON is an error");
    check(match(one("[" ~ at(3, 100, 100, 0) ~ "]"), "error: .*copy 3 of.*numbered from 0.*").hasMatch, "layout: a copy that does not exist is an error");
    check(match(one("[" ~ at(0, 100, 100, 0) ~ "," ~ at(0, 300, 100, 0) ~ "]"), "error: .*twice.*").hasMatch, "layout: the same copy twice is an error");
    check(match(one("[{\"id\" : \"nobody\", \"x\" : 1, \"y\" : 1}]"), "error: .*not one of the parts.*").hasMatch, "layout: an unknown part is an error");
    check(match(one("[{\"id\" : \"" ~ name ~ "\", \"x\" : \"1\", \"y\" : 1}]"), "error: .*needs to be a number.*").hasMatch, "layout: a position that is not a number is an error");

    // Without copy numbers the copies are taken in turn; any angle works.
    {
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[1], 2)]));
        const plateName = nameOf(c, t[1]);
        e.layout = "[{\"id\" : \"" ~ plateName ~ "\", \"x\" : 200, \"y\" : 200, \"angle\" : 30}, {\"id\" : \"" ~ plateName ~ "\", \"x\" : 600, \"y\" : 200}]";
        check(runExternal(c, newId() + "e", e) == "", "layout: copies in turn, at 30 degrees");
        const bb = boxOf(c, t[1]);
        check(abs(bb.minCorner[0] / MM - (200 - 100 * sin(30 * degree))) < 1e-3 && abs(bb.minCorner[1] / MM - 200) < 1e-3, "layout: turned about its corner, then moved");
    }
    {
        // A disc turned 45 degrees: its turned square reaches past the margins, the disc itself does not.
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[2], 1)]));
        e.layout = "[{\"id\" : \"" ~ nameOf(c, t[2]) ~ "\", \"x\" : 31, \"y\" : 2, \"angle\" : 45}]";
        check(runExternal(c, newId() + "e", e) == "", "layout: a turned part is checked by its own box");
    }

    {
        // A part one Nest placed can be laid out again by another on the External tab: the later feature wins.
        const c = newContext();
        const t = extScene(c);
        nest(c, newId() + "n", press(c, mergeMaps(extBase([item(t[1], 1)]), { "runner" : NestRunner.LOCAL })));
        var e = exportOf(c, extBase([item(t[1], 1)]));
        e.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 300, \"y\" : 200}]";
        check(runExternal(c, newId() + "e", e) == "" && abs(boxOf(c, t[1]).minCorner[0] / MM - 300) < 1e-3, "layout: a part already nested is placed again");
    }

    {
        // The outline changed within the same box: a notch cut in a corner after the export.
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[1], 1)]));
        fCuboid(c, newId() + "notch", { "corner1" : vector(-1, -1, -1) * MM, "corner2" : vector(20, 20, 13) * MM });
        opBoolean(c, newId() + "cut", { "tools" : qCreatedBy(newId() + "notch", EntityType.BODY), "targets" : t[1], "operationType" : BooleanOperationType.SUBTRACTION });
        e.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 100, \"y\" : 100}]";
        check(match(runExternal(c, newId() + "e", e), "error: .*new or changed since Export.*").hasMatch, "layout: a part whose outline changed in the same box is an error");
        // A pocket deepened after the export does not matter.
        var f = exportOf(c, extBase([item(t[1], 1)]));
        fCuboid(c, newId() + "deeper", { "corner1" : vector(15, 15, 6) * MM, "corner2" : vector(85, 85, 13) * MM });
        opBoolean(c, newId() + "cut2", { "tools" : qCreatedBy(newId() + "deeper", EntityType.BODY), "targets" : t[1], "operationType" : BooleanOperationType.SUBTRACTION });
        f.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 100, \"y\" : 100}]";
        check(runExternal(c, newId() + "f", f) == "", "layout: a deeper pocket is not a change");
    }

    // A part that changed since the export is an error; grain is kept.
    {
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[1], 1)]));
        e.exported[0].exportedW += 1000;
        e.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 100, \"y\" : 100}]";
        check(match(runExternal(c, newId() + "e", e), "error: .*new or changed since Export.*").hasMatch, "layout: a part whose size changed since the export is an error");
    }
    for (var angle in [90, 180])
    {
        const c = newContext();
        const t = extScene(c);
        var g = extBase([item(t[1], 1)]);
        g.items[0].keepGrain = true;
        g.items[0].grainEdge = shortEdge(c, t[1]);
        g = exportOf(c, g);
        check(match(g.forTool, ".*\"angles\":\\[0,180\\].*").hasMatch, "export: grain gives the angles");
        g.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 400, \"y\" : 300, \"angle\" : " ~ angle ~ "}]";
        const result = runExternal(c, newId() + "g", g);
        if (angle == 90)
            check(match(result, "error: .*keeps its grain.*").hasMatch, "layout: grain refuses a quarter turn");
        else
            check(result == "", "layout: grain allows a half turn");
    }

    // Parts go out as they lie in their Part Studio, like Sheet layout's: a plate drawn tall goes out tall, not turned to
    // its box of least area. A layout from an export made before that (no "as drawn" mark) must be made again.
    {
        const c = newContext();
        const tall = prism(c, newId() + "tall", rect(100, 200), 12, [], identityTransform());
        setProperty(c, { "entities" : tall, "propertyType" : PropertyType.NAME, "value" : "Tall" });
        var h = exportOf(c, extBase([item(tall, 1)]));
        const sent = parseJson(h.forTool).parts[0];
        check(sent.w == 100 && sent.h == 200 && h.exported[0].exportedAsDrawn == true,
            "export: a plate drawn tall goes out as it lies (" ~ sent.w ~ " x " ~ sent.h ~ ")");
        h.layout = "[{\"id\" : \"Tall\", \"x\" : 300, \"y\" : 300}]";
        check(runExternal(c, newId() + "h", h) == "", "layout: the as-drawn export is placed");
        const bb = boxOf(c, placed(c)[0]);
        check(abs((bb.maxCorner[0] - bb.minCorner[0]) / MM - 100) < 1e-6 && abs((bb.maxCorner[1] - bb.minCorner[1]) / MM - 200) < 1e-6,
            "layout: placed as it lies, unturned");
        h.exported[0].exportedAsDrawn = false;
        check(match(runExternal(c, newId() + "o", h), "error: .*as they lie.*Export and lay out again.*").hasMatch,
            "layout: a layout from an export made before parts went out as they lie is an error");
    }
    return context;
}

// ---- format 3: turning over, the settings echo, and Sheet layout. Run with --entry sheet. ----

function runSheet(context is Context, id is Id, d is map) returns string
{
    try silent
    {
        sheetLayout(context, id, d);
    }
    if (featureHasError(context, id))
        return "error: " ~ getFeatureError(context, id);
    const warning = getFeatureWarning(context, id);
    return warning == undefined ? "" : warning;
}

function sheetBase(items is array) returns map
{
    return mergeMaps(base(items), { "width" : 1000 * MM, "height" : 600 * MM, "layout" : "" });
}

// What the Sheet layout features left on the parts: { parsed (the export), count (parts carrying the attribute) }.
function sheetExport(context is Context) returns map
{
    var text = undefined;
    var count = 0;
    for (var a in getAttributes(context, { "entities" : qHasAttribute(SHEET_LAYOUT_ATTRIBUTE), "name" : SHEET_LAYOUT_ATTRIBUTE }))
    {
        count += 1;
        if (a["export"] != undefined)
            text = a["export"];
    }
    return { "parsed" : text == undefined ? undefined : parseJson(text), "count" : count };
}

// Material at a point (mm) of the part: its distance from the part is zero.
function solidAt(context is Context, body is Query, x is number, y is number, z is number) returns boolean
{
    return evDistance(context, { "side0" : vector(x, y, z) * MM, "side1" : body }).distance < 1e-6 * meter;
}

// The centre (mm) of a round hole exported as two half circles.
function holeCentre(hole is array) returns array
{
    return [(hole[0] + hole[3]) / 2, (hole[1] + hole[4]) / 2];
}

export function sheet()
{
    // Turning over (Nest's External tab): the side plate's holes come out mirrored about x = w / 2.
    {
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[0], 1)]));
        const side = parseJson(e.forTool).parts[0];
        const hole = holeCentre(side.holes[0]);
        const name = nameOf(c, t[0]);
        e.layout = "[{\"id\" : \"" ~ name ~ "\", \"x\" : 100, \"y\" : 100, \"flip\" : true}]";
        check(runExternal(c, newId() + "e", e) == "", "flip: a part either side up may be turned over");
        const bb = boxOf(c, t[0]);
        check(abs(bb.minCorner[0] / MM - 100) < 1e-3 && abs(bb.minCorner[1] / MM - 100) < 1e-3 && abs(bb.minCorner[2] / MM) < 1e-3 &&
                abs(bb.maxCorner[2] / MM - 12) < 1e-3, "flip: still in its box, on the sheet");
        check(!solidAt(c, t[0], 100 + side.w - hole[0], 100 + hole[1], 6), "flip: the hole is mirrored about the middle");
    }
    {
        const c = newContext();
        const t = extScene(c);
        var e = exportOf(c, extBase([item(t[1], 1)]));
        e.layout = "[{\"id\" : \"" ~ nameOf(c, t[1]) ~ "\", \"x\" : 100, \"y\" : 100, \"flip\" : true}]";
        check(match(runExternal(c, newId() + "e", e), "error: .*cannot be turned over.*").hasMatch, "flip: a part with a pocket may not be turned over");
        e.layout = "{\"settings\" : {\"sheet\" : {\"width\" : 1000, \"height\" : 600, \"margin\" : 10}, \"distance\" : 5}, \"placements\" : [{\"id\" : \"" ~
            nameOf(c, t[1]) ~ "\", \"x\" : 100, \"y\" : 100}]}";
        check(match(runExternal(c, newId() + "f", e), "error: .*another sheet or distance.*").hasMatch, "settings: a layout made for another distance is an error");
        e.layout = replace(e.layout, "\"distance\" : 5", "\"distance\" : 7");
        check(runExternal(c, newId() + "g", e) == "", "settings: the same settings pass");
    }

    // Sheet layout: a part goes out as it lies in its Part Studio (the layout tool turns it). A bar on the slant: its box of
    // least area lies along it (500 × 60), as drawn it is 500 × 300. Nest's own packer of boxes still turns it to the least.
    {
        const c = newContext();
        const bar = prism(c, newId() + "bar", [[0, 0], [100, 0], [500, 300], [400, 300]], 6, [], identityTransform());
        check(runSheet(c, newId() + "s", sheetBase([item(bar, 1)])) == "", "as drawn: Sheet layout runs");
        const p = sheetExport(c).parsed.parts[0];
        check(abs(p.w - 500) < 0.01 && abs(p.h - 300) < 0.01, "as drawn: Sheet layout exports the part as it lies, not turned to its box of least area");
        const least = nestFlat(c, item(bar, 1));
        check(abs(min(least.w, least.h) - 60000) < 10, "as drawn: Nest's own packer still turns it to its box of least area");
    }

    // Sheet layout: the export is on the parts after every rebuild, no button.
    const scene = function(c) { const t = extScene(c); return { "t" : t, "d" : sheetBase([item(t[0], 1), item(t[1], 1), item(t[2], 3)]) }; };
    const at = function(id, copy, x, y, check) { return "{\"id\":\"" ~ id ~ "\",\"copy\":" ~ copy ~ ",\"x\":" ~ x ~ ",\"y\":" ~ y ~ ",\"check\":\"" ~ check ~ "\"}"; };
    var checks = {};
    var shown = undefined;      // returned, for --step
    {
        const c = newContext();
        const s = scene(c);
        const before = boxOf(c, s.t[2]);
        check(runSheet(c, newId() + "s", s.d) == "", "sheet layout: no layout yet, no warning");
        const found = sheetExport(c);
        check(found.count == 3 && found.parsed.format == "nest-layout 3" && size(found.parsed.parts) == 3 && found.parsed.settings.distance == 7,
            "sheet layout: the export is on the parts");
        check(found.parsed.parts[0].id == "1" && found.parsed.parts[2].copies == 3 && found.parsed.parts[2].up == "any", "sheet layout: ids are the list's order");
        check(parseJson(getVariable(c, SHEET_LAYOUT_VARIABLE)) == found.parsed, "sheet layout: the export is also the variable #sheetLayout");
        check(boxOf(c, s.t[2]) == before, "sheet layout: without a layout nothing moves");
        // A second Sheet layout gets its own variable, the first keeps its own.
        check(runSheet(c, newId() + "s2", s.d) == "", "sheet layout: a second one runs");
        check(getVariable(c, (SHEET_LAYOUT_VARIABLE ~ "2")) is string, "sheet layout: the second one writes #sheetLayout2");
        check(parseJson(getVariable(c, SHEET_LAYOUT_VARIABLE ~ "2")) == found.parsed, "sheet layout: #sheetLayout2 is the second one's export");
        check(sheetLayoutVariable(c) == (SHEET_LAYOUT_VARIABLE ~ "3"), "sheet layout: the next would write #sheetLayout3");
        for (var p in found.parsed.parts)
            checks[p.id] = p.check;
    }
    {
        // Discs 1 mm apart: Sheet layout leaves the distance to the tool.
        const c = newContext();
        var s = scene(c);
        s.d.layout = "{\"placements\":[" ~ at("3", 0, 20, 20, checks["3"]) ~ "," ~ at("3", 1, 61, 20, checks["3"]) ~ "," ~ at("3", 2, 102, 20, checks["3"]) ~ "," ~
            at("1", 0, 20, 100, checks["1"]) ~ "," ~ at("2", 0, 700, 100, checks["2"]) ~ "]}";
        const warning = runSheet(c, newId() + "s", s.d);
        check(warning == "", "sheet layout: applied, parts closer than the distance too (" ~ warning ~ ")");
        check(abs(boxOf(c, s.t[2]).minCorner[0] / MM - 20) < 1e-3 && abs(boxOf(c, s.t[1]).minCorner[0] / MM - 700) < 1e-3, "sheet layout: parts where the layout says");
        const found = sheetExport(c);
        check(found.count == 3 && found.parsed == undefined && getVariable(c, SHEET_LAYOUT_VARIABLE) == "",
            "sheet layout: every part as it was laid out: no export, the ids still on the originals");
        shown = c;
    }
    // Anything else brings the export back.
    const complete = function(c1, c2) { return "[" ~ at("3", 0, 20, 20, checks["3"]) ~ "," ~ at("3", 1, 61, 20, checks["3"]) ~ "," ~ at("3", 2, 102, 20, c2) ~ "," ~
            at("1", 0, 20, 100, c1) ~ "," ~ at("2", 0, 700, 100, checks["2"]) ~ "]"; };
    const exportsAgain = function(what, layout, warning)
        {
            const c = newContext();
            var s = scene(c);
            s.d.layout = layout;
            const got = runSheet(c, newId() + "s", s.d);
            check(match(got, warning).hasMatch && sheetExport(c).parsed != undefined && getVariable(c, SHEET_LAYOUT_VARIABLE) != "",
                "sheet layout: " ~ what ~ ": exported again (" ~ got ~ ")");
        };
    exportsAgain("a copy left out", "{\"placements\":[" ~ at("3", 0, 20, 20, checks["3"]) ~ "," ~ at("1", 0, 20, 100, checks["1"]) ~ "," ~
            at("2", 0, 700, 100, checks["2"]) ~ "]}", ".*not in the layout.*");
    exportsAgain("another distance", "{\"settings\":{\"sheet\":{\"width\":1000,\"height\":600,\"margin\":10},\"distance\":5},\"placements\":" ~
            complete(checks["1"], checks["3"]) ~ "}", ".*another sheet or distance.*");
    // A check from before the edges (box and footprint only): placed as before, but it can't vouch for the holes.
    const short = match(checks["3"], "(-?[0-9]+,-?[0-9]+,-?[0-9]+),.*").captures[1];
    exportsAgain("a check without the edges", "{\"placements\":" ~ complete(checks["1"], short) ~ "}", "");
    {
        // A hole moved in the side plate: the area is the same, the edges are not.
        const c = newContext();
        var s = scene(c);
        const moved = sidePlate(c, newId() + "moved", [[275.7, 141.7875], [390.7, 141.7875], [503.283, 76.7875], [594.216, 24.2875]], 32);
        s.d = sheetBase([item(moved, 1), item(s.t[1], 1), item(s.t[2], 3)]);
        s.d.layout = "{\"placements\":" ~ complete(checks["1"], checks["3"]) ~ "}";
        const got = runSheet(c, newId() + "s", s.d);
        check(match(got, ".*[Cc]hanged since the layout was made: part 1\\..*").hasMatch && sheetExport(c).parsed != undefined,
            "sheet layout: a hole moved, same area: changed, exported again (" ~ got ~ ")");
    }
    {
        // The side plate moved in its own place after the export: rounding is not a change.
        const c = newContext();
        var s = scene(c);
        opTransform(c, newId() + "move", { "bodies" : s.t[0], "transform" : transform(vector(13, -7, 3) * MM) });
        s.d.layout = "{\"placements\":[" ~ at("1", 0, 20, 100, checks["1"]) ~ "]}";
        const warning = runSheet(c, newId() + "s", s.d);
        check(!match(warning, ".*[Cc]hanged.*").hasMatch, "sheet layout: a part moved upstream still matches its check (" ~ warning ~ ")");
    }
    {
        // Turned in its own place: it goes out as it lies now (Sheet layout exports parts as drawn), so its layout is
        // made again rather than placing it turned.
        const c = newContext();
        var s = scene(c);
        opTransform(c, newId() + "turn", { "bodies" : s.t[0], "transform" : rotationAround(line(vector(0, 0, 0) * MM, vector(0, 0, 1)), 37 * degree) });
        s.d.layout = "{\"placements\":[" ~ at("1", 0, 20, 100, checks["1"]) ~ "]}";
        const got = runSheet(c, newId() + "s", s.d);
        check(match(got, ".*[Cc]hanged since the layout was made: part 1.*").hasMatch && sheetExport(c).parsed != undefined,
            "sheet layout: a part turned upstream is a change, exported again (" ~ got ~ ")");
    }
    {
        // Half a turn upstream, every part laid out: still no export.
        const c = newContext();
        var s = scene(c);
        opTransform(c, newId() + "half", { "bodies" : s.t[0], "transform" : rotationAround(line(vector(0, 0, 0) * MM, vector(0, 0, 1)), 180 * degree) });
        s.d.layout = "{\"placements\":" ~ complete(checks["1"], checks["3"]) ~ "}";
        const warning = runSheet(c, newId() + "s", s.d);
        check(warning == "" && sheetExport(c).parsed == undefined, "sheet layout: a part half a turn round upstream still fits: no export (" ~ warning ~ ")");
    }
    {
        const c = newContext();
        var s = scene(c);
        s.d.layout = "{\"placements\":[" ~ at("2", 0, 700, 100, "1,2,3") ~ "," ~ at("1", 0, 20, 100, checks["1"]) ~ "]}";
        const warning = runSheet(c, newId() + "s", s.d);
        check(match(warning, ".*[Cc]hanged since the layout was made: part 2.*").hasMatch, "sheet layout: a part whose check differs is parked, with a warning (" ~ warning ~ ")");
    }
    {
        const c = newContext();
        var s = scene(c);
        const before = boxOf(c, s.t[1]);
        s.d.layout = "{bad";
        const warning = runSheet(c, newId() + "s", s.d);
        check(match(warning, ".*not valid JSON.*").hasMatch && boxOf(c, s.t[1]) == before && sheetExport(c).count == 3,
            "sheet layout: a layout that cannot be read is a warning; nothing moves and the export stays");
    }
    {
        const c = newContext();
        var s = scene(c);
        s.d.layout = "{\"placements\":[" ~ at("2", 0, 5, 100, checks["2"]) ~ "]}";
        check(match(runSheet(c, newId() + "s", s.d), ".*outside the sheet margins.*").hasMatch, "sheet layout: past the margin is parked, with a warning");
    }
    {
        const c = newContext();
        var s = scene(c);
        s.d.layout = "{\"placements\":[{\"id\":\"1\",\"x\":100,\"y\":100,\"flip\":true,\"check\":\"" ~ checks["1"] ~ "\"}]}";
        const warning = runSheet(c, newId() + "s", s.d);
        check(match(warning, ".*not in the layout.*").hasMatch && !match(warning, ".*turned over.*").hasMatch, "sheet layout: flip works; parts left out are parked");
    }
    {
        const c = newContext();
        var s = scene(c);
        s.d.layout = "{\"placements\":[{\"id\":\"2\",\"x\":100,\"y\":100,\"flip\":true,\"check\":\"" ~ checks["2"] ~ "\"}]}";
        check(match(runSheet(c, newId() + "s", s.d), ".*cannot be turned over.*").hasMatch, "sheet layout: no flip for a part with a top side");
    }
    return shown;
}

// ---- splines go out exactly. Needs an fsrun with evApproximateBSplineCurve. Run with --entry splines. ----

// A 6 mm plate: a fitted spline from (0, 0) through (40, 25) and (90, 10) to (120, 40), closed by two lines; with a closed
// fitted spline cut through it as a hole when "hole" is set.
function splinePlate(context is Context, id is Id, hole is boolean) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    skFitSpline(sk, "s", { "points" : [vector(0, 0) * MM, vector(40, 25) * MM, vector(90, 10) * MM, vector(120, 40) * MM] });
    skLineSegment(sk, "a", { "start" : vector(120, 40) * MM, "end" : vector(0, 90) * MM });
    skLineSegment(sk, "b", { "start" : vector(0, 90) * MM, "end" : vector(0, 0) * MM });
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk"), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : 6 * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qUnion(evaluateQuery(context, qCreatedBy(id + "ex", EntityType.BODY)));
    if (hole)
    {
        const cut = newSketchOnPlane(context, id + "cut", { "sketchPlane" : XY_PLANE });
        skFitSpline(cut, "c", { "points" : [vector(20, 40) * MM, vector(35, 45) * MM, vector(30, 60) * MM, vector(15, 55) * MM, vector(20, 40) * MM] });
        skSolve(cut);
        opExtrude(context, id + "tool", { "entities" : qSketchRegion(id + "cut"), "direction" : vector(0, 0, 1), "startBound" : BoundingType.BLIND,
                    "startDepth" : 1 * MM, "endBound" : BoundingType.BLIND, "endDepth" : 7 * MM });
        opBoolean(context, id + "sub", { "tools" : qCreatedBy(id + "tool", EntityType.BODY), "targets" : body, "operationType" : BooleanOperationType.SUBTRACTION });
        opDeleteBodies(context, id + "del2", { "entities" : qCreatedBy(id + "cut", EntityType.BODY) });
    }
    return body;
}

// A B-spline's point at u (0 to 1), by de Boor, with its weights.
function splineAt(s is map, u is number) returns array
{
    const p = s.degree;
    const k = s.knots;
    const n = size(s.points) / 2;
    var span = p;
    while (span < n - 1 && u >= k[span + 1])
        span += 1;
    var d = [];
    for (var j = 0; j <= p; j += 1)
    {
        const i = span - p + j;
        const w = s.weights == undefined ? 1 : s.weights[i];
        d = append(d, [s.points[2 * i] * w, s.points[2 * i + 1] * w, w]);
    }
    for (var r = 1; r <= p; r += 1)
        for (var j = p; j >= r; j -= 1)
        {
            const i = span - p + j;
            const a = (u - k[i]) / (k[i + p - r + 1] - k[i]);
            d[j] = [(1 - a) * d[j - 1][0] + a * d[j][0], (1 - a) * d[j - 1][1] + a * d[j][1], (1 - a) * d[j - 1][2] + a * d[j][2]];
        }
    return [d[p][0] / d[p][2], d[p][1] / d[p][2]];
}

export function splines()
{
    const c = newContext();
    const body = splinePlate(c, newId() + "p", true);
    setProperty(c, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : "Wave" });
    var e = exportOf(c, extBase([item(body, 1)]));
    println(e.forTool);
    const part = parseJson(e.forTool).parts[0];
    var spline = undefined;
    var at = -1;
    for (var i = 0; i < size(part.outline); i += 3)
        if (part.outline[i + 2] is map)
        {
            spline = part.outline[i + 2];
            at = i;
        }
    check(spline != undefined && size(part.outline) == 9, "splines: the outline is the spline and two lines");
    const next = (at + 3) % size(part.outline);
    const first = splineAt(spline, 0);
    const last = splineAt(spline, 1);
    check(abs(first[0] - part.outline[at]) < 0.002 && abs(first[1] - part.outline[at + 1]) < 0.002 &&
            abs(last[0] - part.outline[next]) < 0.002 && abs(last[1] - part.outline[next + 1]) < 0.002, "splines: the spline runs from its entry to the next");
    check(ringAreaWith(part.outline) > 0, "splines: the outline runs counterclockwise");
    check(part.up == "any" && part.holes != undefined && size(part.holes) == 1 && size(part.holes[0]) == 3 && part.holes[0][2] is map,
        "splines: the closed spline hole is one piece");
    // The exported spline passes through the fitted points, in the part's flat frame: compare distances between them.
    var through = [];
    for (var k = 0; k <= 400; k += 1)
        through = append(through, splineAt(spline, k / 400));
    const length = function(points) { var l = 0; for (var k = 1; k < size(points); k += 1) l += sqrt((points[k][0] - points[k - 1][0]) ^ 2 + (points[k][1] - points[k - 1][1]) ^ 2); return l; };
    const edges = evaluateQuery(c, qGeometry(qOwnedByBody(body, EntityType.EDGE), GeometryType.OTHER_CURVE));
    var lengths = [];
    for (var edge in edges)
        lengths = append(lengths, evLength(c, { "entities" : edge }) / MM);
    var matched = false;
    for (var l in lengths)
        matched = matched || abs(l - length(through)) < 0.01;
    check(matched, "splines: the exported spline is as long as the edge (" ~ length(through) ~ " mm)");
    // Placed by a layout, turned over: Sheet layout takes it.
    const s = newContext();
    const b2 = splinePlate(s, newId() + "p", true);
    var d = sheetBase([item(b2, 1)]);
    check(runSheet(s, newId() + "a", d) == "", "splines: Sheet layout exports it");
    const check3 = sheetExport(s).parsed.parts[0].check;
    d.layout = "{\"placements\":[{\"id\":\"1\",\"x\":100,\"y\":100,\"angle\":30,\"flip\":true,\"check\":\"" ~ check3 ~ "\"}]}";
    check(runSheet(s, newId() + "b", d) == "", "splines: placed turned over and turned");
    return c;
}

// The signed area of a loop's corners (enough to tell which way it runs).
function ringAreaWith(flat is array) returns number
{
    var area = 0;
    for (var i = 0; i < size(flat); i += 3)
    {
        const n = (i + 3) % size(flat);
        area += flat[i] * flat[n + 1] - flat[n] * flat[i + 1];
    }
    return area;
}

// ---- Sean's plates (tests/data/sean-plates.step, made with tests/step_plates.py). Run with --entry sean. ----

function plateFromCurves(context is Context, id is Id, curves is array, t is number) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    for (var i = 0; i < size(curves); i += 1)
    {
        const c = curves[i];
        if (c[0] == 1)
            skLineSegment(sk, "l" ~ i, { "start" : vector(c[1], c[2]) * MM, "end" : vector(c[3], c[4]) * MM });
        else if (c[0] == 2)
            skArc(sk, "a" ~ i, { "start" : vector(c[1], c[2]) * MM, "mid" : vector(c[3], c[4]) * MM, "end" : vector(c[5], c[6]) * MM });
    }
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk", true), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : t * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qUnion(evaluateQuery(context, qCreatedBy(id + "ex", EntityType.BODY)));
    for (var i = 0; i < size(curves); i += 1)
        if (curves[i][0] == 3)
            drill(context, id + ("h" ~ i), body, curves[i][3], [[curves[i][1], curves[i][2]]]);
    return body;
}
const SEAN_TOP = { "name" : "Top Plate", "t" : 9.0, "curves" : [[3, -41.5, 168.415463, 9.525], [3, -41.5, 193.815463, 2.75], [3, -66.9, 168.415463, 2.75], [3, 41.5, 168.415463, 9.525], [3, -164.75, 135.077963, 2.75], [3, -31.45, 248.534537, 2.75], [3, 31.45, 248.534537, 2.75], [3, -41.5, 143.015463, 2.75], [3, 41.5, 143.015463, 2.75], [3, -12.799917, 248.536603, 2.75], [3, 12.600083, 248.536603, 2.75], [3, 12.600083, 223.136603, 2.75], [3, -12.799917, 223.136603, 2.75], [3, 66.9, 168.415463, 2.75], [3, 0.0, 193.815463, 2.75], [3, 0.0, 135.077963, 2.75], [3, 164.75, 135.077963, 2.75], [3, 41.5, 193.815463, 2.75], [2, -221.9, 168.415463, -210.2758, 140.352162, -182.2125, 128.727963], [1, -182.2125, 128.727963, 182.2125, 128.727963], [2, 221.9, 168.415463, 210.2758, 140.352162, 182.2125, 128.727963], [2, 196.5, 193.815463, 214.460512, 186.375975, 221.9, 168.415463], [1, 196.5, 193.815463, 135.099917, 193.815463], [2, 66.9, 222.064793, 98.190388, 201.157225, 135.099917, 193.815463], [1, 35.940128, 253.024665, 66.9, 222.064793], [2, 31.45, 254.884537, 33.88004, 254.401172, 35.940128, 253.024665], [1, -31.45, 254.884537, 31.45, 254.884537], [2, -31.45, 254.884537, -33.88004, 254.401172, -35.940128, 253.024665], [1, -35.940128, 253.024665, -66.9, 222.064793], [2, -66.9, 222.064793, -98.190388, 201.157225, -135.099917, 193.815463], [1, -196.5, 193.815463, -135.099917, 193.815463], [2, -196.5, 193.815463, -214.460512, 186.375975, -221.9, 168.415463], [3, -196.5, 168.415463, 14.2875], [3, 196.5, 168.415463, 14.2875]] };
const SEAN_LEFT = { "name" : "Left intake plate", "t" : 9.0, "curves" : [[3, -196.5, -168.415463, 14.2875], [2, -171.1, -168.415463, -196.5, -193.815463, -221.9, -168.415463], [1, -171.1, 204.084537, -171.1, -168.415463], [2, -171.1, 204.084537, -196.5, 229.484537, -221.9, 204.084537], [1, -221.9, 204.084537, -221.9, -168.415463], [3, -211.9, -121.715806, 3.5], [3, -196.5, 9.859537, 2.75], [3, -196.5, 130.809537, 2.75], [2, -203.5104, 191.635162, -196.5, 218.372037, -189.4896, 191.635162], [1, -189.4896, 153.284537, -189.4896, 191.635162], [2, -203.5104, 153.284537, -196.5, 146.274137, -189.4896, 153.284537], [1, -203.5104, 191.635162, -203.5104, 153.284537], [2, -203.5104, 32.334537, -196.5, 25.324137, -189.4896, 32.334537], [1, -203.5104, 108.334537, -203.5104, 32.334537], [2, -189.4896, 108.334537, -196.5, 115.344937, -203.5104, 108.334537], [1, -189.4896, 32.334537, -189.4896, 108.334537], [2, -189.4896, -50.966087, -196.5, -77.702963, -203.5104, -50.966087], [1, -203.5104, -50.966087, -203.5104, -12.615463], [2, -189.4896, -12.615463, -196.5, -5.605063, -203.5104, -12.615463], [1, -189.4896, -50.966087, -189.4896, -12.615463]] };
const SEAN_RIGHT = { "name" : "Right Intake plate", "t" : 9.0, "curves" : [[1, 203.5104, 191.635162, 203.5104, 153.284537], [2, 203.5104, 153.284537, 196.5, 146.274137, 189.4896, 153.284537], [1, 189.4896, 153.284537, 189.4896, 191.635162], [2, 203.5104, 191.635162, 196.5, 218.372037, 189.4896, 191.635162], [3, 196.5, 9.859537, 2.75], [3, 196.5, 130.809537, 2.75], [3, 211.9, -121.715806, 3.5], [1, 203.5104, 108.334537, 203.5104, 32.334537], [2, 203.5104, 32.334537, 196.5, 25.324137, 189.4896, 32.334537], [1, 189.4896, 32.334537, 189.4896, 108.334537], [2, 189.4896, 108.334537, 196.5, 115.344937, 203.5104, 108.334537], [1, 189.4896, -50.966087, 189.4896, -12.615463], [2, 189.4896, -12.615463, 196.5, -5.605063, 203.5104, -12.615463], [1, 203.5104, -50.966087, 203.5104, -12.615463], [2, 189.4896, -50.966087, 196.5, -77.702963, 203.5104, -50.966087], [1, 171.1, 204.084537, 171.1, -168.415463], [2, 171.1, -168.415463, 196.5, -193.815463, 221.9, -168.415463], [1, 221.9, 204.084537, 221.9, -168.415463], [2, 171.1, 204.084537, 196.5, 229.484537, 221.9, 204.084537], [3, 196.5, -168.415463, 14.2875]] };
const SEAN_BOTTOM = { "name" : "Bottom Plate", "t" : 9.0, "curves" : [[1, 31.45, -34.902254, -31.45, -34.902254], [2, 31.45, -34.902254, 33.88004, -34.418889, 35.940128, -33.042382], [1, 66.9, -2.08251, 35.940128, -33.042382], [2, 135.099917, 26.16682, 98.190388, 18.825058, 66.9, -2.08251], [1, 196.5, 26.16682, 135.099917, 26.16682], [2, 196.5, 26.16682, 214.460512, 33.606308, 221.9, 51.56682], [2, 221.9, 51.56682, 210.2758, 79.63012, 182.2125, 91.25432], [1, -182.2125, 91.25432, 182.2125, 91.25432], [2, -182.2125, 91.25432, -210.2758, 79.63012, -221.9, 51.56682], [2, -221.9, 51.56682, -214.460512, 33.606308, -196.5, 26.16682], [1, -135.099917, 26.16682, -196.5, 26.16682], [2, -66.9, -2.08251, -98.190388, 18.825058, -135.099917, 26.16682], [1, -35.940128, -33.042382, -66.9, -2.08251], [2, -35.940128, -33.042382, -33.88004, -34.418889, -31.45, -34.902254], [3, -31.45, -28.552254, 2.75], [3, 31.45, -28.552254, 2.75], [3, -0.0, 26.16682, 2.75], [3, -0.0, 84.90432, 2.75], [3, -164.75, 84.90432, 2.75], [3, 164.75, 84.90432, 2.75], [3, -196.5, 51.56682, 14.2875], [3, 196.5, 51.56682, 14.2875], [3, 12.600083, -28.55432, 2.75], [3, 12.600083, -3.15432, 2.75], [3, -12.799917, -28.55432, 2.75], [3, -12.799917, -3.15432, 2.75]] };

function seanParts(context is Context) returns array
{
    var parts = [];
    for (var plate in [SEAN_TOP, SEAN_LEFT, SEAN_RIGHT, SEAN_BOTTOM])
    {
        const body = plateFromCurves(context, newId() + plate.name, plate.curves, plate.t);
        setProperty(context, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : plate.name });
        parts = append(parts, body);
    }
    return parts;
}

// One set is a top and a bottom plate and two of each intake plate, 9 mm, on 1000 x 600 sheets, 10 apart.
export function sean()
{
    var context = newContext();
    const expected = { 1 : 1, 2 : 1, 4 : 2 };
    for (var sets in [1, 2, 4])
    {
        context = newContext();
        const p = seanParts(context);
        var d = mergeMaps(base([item(p[0], sets), item(p[1], 2 * sets), item(p[2], 2 * sets), item(p[3], sets)]),
                { "width" : 1000 * MM, "height" : 600 * MM, "margin" : 10 * MM, "distance" : 10 * MM, "byOutline" : true });
        d = press(context, d);
        check(size(d.placements) == 6 * sets, "sean, " ~ sets ~ " set(s): all placed");
        nest(context, newId() + "n", d);
        check(getFeatureWarning(context, newId() + "n") == undefined, "sean, " ~ sets ~ " set(s): no warning");
        leastDistance(context, d, "sean, " ~ sets ~ " set(s)");
        const left = leftOver(d);
        println("sean, " ~ sets ~ " set(s): sheets " ~ left[0] ~ ", left over " ~ left[1]);
        check(left[0] == expected[sets], "sean, " ~ sets ~ " set(s): " ~ expected[sets] ~ (expected[sets] == 1 ? " sheet" : " sheets"));
    }
    return context;
}

// ---- holes near a curved side (Jupiter's hook and rotor plates, 2026-12-10). Run with --entry rim. ----

// A disc with holes close to its rim: an outline polygon of a few points per edge cuts inside the arc there, and the holes
// must still count as inside, so the part goes out with its outline and holes, not as its rectangle.
export function rim()
{
    const c = newContext();
    const body = disc(c, newId() + "d", 100, 6);
    const a = 22.5 * degree;
    drill(c, newId() + "h", body, 3, [[63.64, 63.64], [95.5 * cos(a), 95.5 * sin(a)], [0, 0]]);
    setProperty(c, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : "Rim" });
    const part = parseJson(exportOf(c, extBase([item(body, 1)])).forTool).parts[0];
    check(size(part.outline) > 12 || part.outline[2] != 0, "rim: the outline is the circle, not the rectangle");
    check(part.holes != undefined && size(part.holes) == 3, "rim: all three holes go out (" ~ (part.holes == undefined ? 0 : size(part.holes)) ~ ")");
    // A rounded corner (an open arc, 90 degrees, R 100) with a small hole 0.6 mm inside it, half way along one of its four
    // chords, and the same plate mirrored so the arc runs the other way round.
    const a2 = -33.75 * degree;
    for (var side in [1, -1])
    {
        const curves = [[1, 0, 0, side * 100, 0], [2, side * 100, 0, side * 170.710678, 29.289322, side * 200, 100], [1, side * 200, 100, 0, 100], [1, 0, 100, 0, 0],
                [3, side * (100 + 98.9 * cos(a2)), 100 + 98.9 * sin(a2), 0.5]];
        const plate = plateFromCurves(c, newId() + ("corner" ~ (side + 1)), curves, 6);
        setProperty(c, { "entities" : plate, "propertyType" : PropertyType.NAME, "value" : "Corner" ~ side });
        const corner = parseJson(exportOf(c, extBase([item(plate, 1)])).forTool).parts[0];
        var bulges = 0;
        for (var i = 2; i < size(corner.outline); i += 3)
            if (corner.outline[i] != 0)
                bulges += 1;
        check(bulges == 1 && corner.holes != undefined && size(corner.holes) == 1,
            "rim: the rounded corner's plate (" ~ (side > 0 ? "as drawn" : "mirrored") ~ ") goes out with its outline and its hole");
    }
    return c;
}

// ---- a side sticking out between the bottom and the top. Run with --entry bulge. ----

// A 100 x 50 x 6 plate with a 2 mm lip half way up one long side (z 2 to 4), and a plain one beside it: the lip is in neither
// flat face's outline, so that part goes out as its rectangle (102 wide), and the plain one as its outline.
export function bulge()
{
    const c = newContext();
    fCuboid(c, newId() + "p", { "corner1" : vector(0, 0, 0) * MM, "corner2" : vector(100, 50, 6) * MM });
    fCuboid(c, newId() + "lip", { "corner1" : vector(100, 10, 2) * MM, "corner2" : vector(102, 40, 4) * MM });
    opBoolean(c, newId() + "u", { "tools" : qUnion([qCreatedBy(newId() + "p", EntityType.BODY), qCreatedBy(newId() + "lip", EntityType.BODY)]),
                "operationType" : BooleanOperationType.UNION });
    const lipped = qUnion(evaluateQuery(c, qCreatedBy(newId() + "p", EntityType.BODY)));
    fCuboid(c, newId() + "q", { "corner1" : vector(0, 100, 0) * MM, "corner2" : vector(100, 150, 6) * MM });
    drill(c, newId() + "h", qCreatedBy(newId() + "q", EntityType.BODY), 5, [[50, 125]]);
    const plain = qUnion(evaluateQuery(c, qCreatedBy(newId() + "q", EntityType.BODY)));
    setProperty(c, { "entities" : lipped, "propertyType" : PropertyType.NAME, "value" : "Lipped" });
    setProperty(c, { "entities" : plain, "propertyType" : PropertyType.NAME, "value" : "Plain" });
    const parts = parseJson(exportOf(c, extBase([item(lipped, 1), item(plain, 1)])).forTool).parts;
    for (var part in parts)
    {
        var x0 = 1e9;
        var x1 = -1e9;
        for (var i = 0; i < size(part.outline); i += 3)
        {
            x0 = min(x0, part.outline[i]);
            x1 = max(x1, part.outline[i]);
        }
        println("bulge: part " ~ part.id ~ " " ~ part.w ~ " x " ~ part.h ~ ", outline x " ~ x0 ~ " to " ~ x1 ~ ", holes " ~ (part.holes == undefined ? 0 : size(part.holes)));
        check(abs(x0) < 0.01 && abs(x1 - part.w) < 0.01, "bulge: part " ~ part.id ~ "'s outline reaches its box (" ~ x0 ~ " to " ~ x1 ~ " of " ~ part.w ~ ")");
    }
    check(size(parts) == 2 && ((parts[0].w > 101 && parts[1].holes != undefined && size(parts[1].holes) == 1) ||
            (parts[1].w > 101 && parts[0].holes != undefined && size(parts[0].holes) == 1)), "bulge: the plain plate keeps its hole");
    return c;
}

// ---- holes through a part whose top is stepped. Run with --entry stepped. ----

// A 100 x 50 x 8 plate with a 2 mm step cut into its top over x 40..60 (so the top is two faces), three holes through it (one in
// the step) and a 4 mm deep pocket from the bottom: the three holes go out, the pocket doesn't.
export function stepped()
{
    const c = newContext();
    fCuboid(c, newId() + "p", { "corner1" : vector(0, 0, 0) * MM, "corner2" : vector(100, 50, 8) * MM });
    const plate = qCreatedBy(newId() + "p", EntityType.BODY);
    fCuboid(c, newId() + "s", { "corner1" : vector(40, -1, 6) * MM, "corner2" : vector(60, 51, 9) * MM });
    opBoolean(c, newId() + "sb", { "tools" : qCreatedBy(newId() + "s", EntityType.BODY), "targets" : plate, "operationType" : BooleanOperationType.SUBTRACTION });
    drill(c, newId() + "h", plate, 3, [[20, 25], [50, 25], [80, 25]]);
    fCylinder(c, newId() + "k", { "bottomCenter" : vector(80, 10, -1) * MM, "topCenter" : vector(80, 10, 4) * MM, "radius" : 2 * MM });
    opBoolean(c, newId() + "kb", { "tools" : qCreatedBy(newId() + "k", EntityType.BODY), "targets" : plate, "operationType" : BooleanOperationType.SUBTRACTION });
    const body = qUnion(evaluateQuery(c, plate));
    setProperty(c, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : "Stepped" });
    const parts = parseJson(exportOf(c, mergeMaps(extBase([item(body, 1)]), { "thickness" : 8 * MM })).forTool).parts;
    const holes = parts[0].holes == undefined ? 0 : size(parts[0].holes);
    println("stepped: " ~ parts[0].w ~ " x " ~ parts[0].h ~ ", outline entries " ~ size(parts[0].outline) / 3 ~ ", holes " ~ holes);
    check(size(parts) == 1 && holes == 3, "stepped: the three holes through go out, the pocket from the bottom doesn't (" ~ holes ~ ")");
    return c;
}

// ---- a side rounded over at its top and bottom edges. Run with --entry rounded. ----

// A 100 x 50 x 6 plate whose x = 100 side has 1.5 mm fillets along its top and bottom edges, with a hole through it: the flat
// faces stop 1.5 mm short of that side. Sheet layout's outline is the cut at half its thickness (100 wide, the hole kept);
// Nest External's Export (editing logic, no cut) sends the rectangle. The copy it cuts is gone again.
export function rounded()
{
    const c = newContext();
    fCuboid(c, newId() + "p", { "corner1" : vector(0, 0, 0) * MM, "corner2" : vector(100, 50, 6) * MM });
    const plate = qCreatedBy(newId() + "p", EntityType.BODY);
    const side = qClosestTo(qGeometry(qOwnedByBody(plate, EntityType.FACE), GeometryType.PLANE), vector(101, 25, 3) * MM);
    opFillet(c, newId() + "f", { "entities" : qAdjacent(side, AdjacencyType.EDGE, EntityType.EDGE)->qSubtraction(
                    qUnion([qClosestTo(qOwnedByBody(plate, EntityType.EDGE), vector(100, 0, 3) * MM), qClosestTo(qOwnedByBody(plate, EntityType.EDGE), vector(100, 50, 3) * MM)])),
                "radius" : 1.5 * MM });
    drill(c, newId() + "h", plate, 3, [[30, 25]]);
    const body = qUnion(evaluateQuery(c, plate));
    setProperty(c, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : "Rounded" });
    const before = size(evaluateQuery(c, qEverything(EntityType.BODY)));
    check(runSheet(c, newId() + "s", sheetBase([item(body, 1)])) == "", "rounded: Sheet layout runs without a warning");
    check(size(evaluateQuery(c, qEverything(EntityType.BODY))) == before, "rounded: the cut copy is gone again");
    const part = parseJson(getVariable(c, SHEET_LAYOUT_VARIABLE)).parts[0];
    var x0 = 1e9;
    var x1 = -1e9;
    for (var i = 0; i < size(part.outline); i += 3)
    {
        x0 = min(x0, part.outline[i]);
        x1 = max(x1, part.outline[i]);
    }
    const holes = part.holes == undefined ? 0 : size(part.holes);
    println("rounded: " ~ part.w ~ " x " ~ part.h ~ ", outline x " ~ x0 ~ " to " ~ x1 ~ ", holes " ~ holes);
    check(abs(x0) < 0.01 && abs(x1 - 100) < 0.01 && holes == 1, "rounded: Sheet layout's outline reaches the rounded side and keeps the hole");
    const e = parseJson(exportOf(c, extBase([item(body, 1)])).forTool).parts[0];
    check(e.holes == undefined && size(e.outline) == 12, "rounded: Export (no cut there) sends the rectangle");
    return c;
}
