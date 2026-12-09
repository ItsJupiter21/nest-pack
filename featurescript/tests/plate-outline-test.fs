FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "../plateOutline.fs", version : "local");

// Local checks of Plate outline (fsrun; see ../README.md): fsrun run tests/plate-outline-test.fs --import-root .

const MM = millimeter;

function check(ok is boolean, what is string)
{
    if (!ok)
        throw "FAILED: " ~ what;
    println("ok: " ~ what);
}

// A 200 x 100 x 6 mm plate with a round hole, a slot (two arcs and two lines) and a 4 mm deep blind pocket on its top.
function plate(context is Context, id is Id) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    skRectangle(sk, "r", { "firstCorner" : vector(0, 0) * MM, "secondCorner" : vector(200, 100) * MM });
    skCircle(sk, "c", { "center" : vector(40, 50) * MM, "radius" : 10 * MM });
    skLineSegment(sk, "s1", { "start" : vector(100, 40) * MM, "end" : vector(140, 40) * MM });
    skArc(sk, "a1", { "start" : vector(140, 40) * MM, "mid" : vector(150, 50) * MM, "end" : vector(140, 60) * MM });
    skLineSegment(sk, "s2", { "start" : vector(140, 60) * MM, "end" : vector(100, 60) * MM });
    skArc(sk, "a2", { "start" : vector(100, 60) * MM, "mid" : vector(90, 50) * MM, "end" : vector(100, 40) * MM });
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk", true), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : 6 * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qCreatedBy(id + "ex", EntityType.BODY);
    // the blind pocket, from the top
    const pk = newSketchOnPlane(context, id + "pk", { "sketchPlane" : plane(vector(0, 0, 6) * MM, vector(0, 0, 1)) });
    skRectangle(pk, "r", { "firstCorner" : vector(160, 20) * MM, "secondCorner" : vector(190, 80) * MM });
    skSolve(pk);
    opExtrude(context, id + "cut", { "entities" : qSketchRegion(id + "pk"), "direction" : vector(0, 0, -1), "endBound" : BoundingType.BLIND, "endDepth" : 4 * MM });
    opBoolean(context, id + "sub", { "tools" : qCreatedBy(id + "cut", EntityType.BODY), "targets" : body, "operationType" : BooleanOperationType.SUBTRACTION });
    opDeleteBodies(context, id + "del2", { "entities" : qCreatedBy(id + "pk", EntityType.BODY) });
    return body;
}

// The plate's planar face whose outward normal is n.
function faceAlong(context is Context, body is Query, n is Vector, z is ValueWithUnits) returns Query
{
    for (var f in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
    {
        const p = evPlane(context, { "face" : f });
        if (dot(p.normal, n) > 1 - 1e-9 && abs(dot(p.origin, n) - z) < 1e-6 * meter)
            return f;
    }
    throw "FAILED: no face along " ~ toString(n);
}

function readOf(context is Context, face is Query) returns map
{
    const read = plateOutlineRead(context, face);
    check(read.error == undefined, "read without error" ~ (read.error == undefined ? "" : ": " ~ read.error));
    println(read.text);
    return read;
}

export function main()
{
    var context = newContextWithDefaults();
    const body = plate(context, makeId("plate"));

    // The bottom face: outline, the round hole and the slot (the pocket isn't on it), 6 mm of plate, flat back, nothing in front.
    const bottom = readOf(context, faceAlong(context, body, vector(0, 0, -1), 0 * MM));
    check(match(bottom.text, ".*\"format\":\"plate-outline 1\".*").hasMatch, "format");
    check(match(bottom.text, ".*\"t\":6,.*").hasMatch, "6 mm thick");
    check(match(bottom.text, ".*\"front\":false,\"flatBack\":true.*").hasMatch, "nothing in front, flat back");
    check(match(bottom.text, ".*\"normal\":\\[0,0,-1\\].*").hasMatch, "normal down");
    check(match(bottom.text, ".*\"holes\":\\[\\[.*\\],\\[.*\\]\\]\\}").hasMatch, "two holes");

    // The top face: the pocket's mouth is a third hole in it.
    const top = readOf(context, faceAlong(context, body, vector(0, 0, 1), 6 * MM));
    check(match(top.text, ".*\"normal\":\\[0,0,1\\].*").hasMatch, "normal up");
    check(match(top.text, ".*\"holes\":\\[\\[.*\\],\\[.*\\],\\[.*\\]\\]\\}").hasMatch, "three holes on the top");

    // The pocket's floor has material in front of it.
    const floor = readOf(context, faceAlong(context, body, vector(0, 0, 1), 2 * MM));
    check(match(floor.text, ".*\"front\":true.*").hasMatch, "pocket floor: material in front");

    // A side face isn't refused here (the tool judges it), but is 200 mm deep in its own frame.
    const side = readOf(context, faceAlong(context, body, vector(0, -1, 0), 0 * MM));
    check(match(side.text, ".*\"t\":100,.*").hasMatch, "side face: 100 mm deep");

    // The feature itself writes the variable.
    plateOutline(context, makeId("outline"), { "face" : faceAlong(context, body, vector(0, 0, -1), 0 * MM) });
    check(getVariable(context, PLATE_OUTLINE_VARIABLE) == bottom.text, "feature writes #plateOutline");
    return context;
}
