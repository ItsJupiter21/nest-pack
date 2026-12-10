FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "8bc4d09383f233c41e374405"); // nestCommon.fs
import(path : "cc919496b674304a85e9a0a4", version : "c26b5f07b93ef5943999d244"); // nestExternal.fs (re-pin to the version with nestFlatEdges)

// Plate outline: one flat face of a plate, written out exactly for a tool that works on the page (a pocketing tool, for one),
// with Nest's outline reader: lines, arcs and splines as they are, no mesh. It makes no geometry and changes nothing, so the
// face keeps its id for the features after it. Format "plate-outline 1" (README.md), in the variable #plateOutline.

export const PLATE_OUTLINE_VARIABLE = "plateOutline";

const PLATE_NEAR = 1e-6;     // metres: what counts as on the face's plane

annotation { "Feature Type Name" : "Plate outline",
        "Feature Type Description" : "Writes a flat face's exact outline, holes and thickness into #plateOutline, for tools that read it. Makes no geometry." }
export const plateOutline = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Face", "Filter" : EntityType.FACE && GeometryType.PLANE && ConstructionObject.NO && SketchObject.NO && BodyType.SOLID,
                    "MaxNumberOfPicks" : 1 }
        definition.face is Query;
    }
    {
        const read = plateOutlineRead(context, definition.face);
        if (read.error != undefined)
            throw regenError(read.error, ["face"]);
        setVariable(context, PLATE_OUTLINE_VARIABLE, read.text);
    });

function plateDecimals(v is Vector) returns string
{
    return "[" ~ nestDecimal(v[0], 9) ~ "," ~ nestDecimal(v[1], 9) ~ "," ~ nestDecimal(v[2], 9) ~ "]";
}

function plateMm(v is Vector) returns string
{
    return "[" ~ nestMm(v[0] / meter * 1e6) ~ "," ~ nestMm(v[1] / meter * 1e6) ~ "," ~ nestMm(v[2] / meter * 1e6) ~ "]";
}

/**
 * A flat face read out: { text } in format "plate-outline 1", or { error }. The face's frame has its origin and x axis from
 * the face's plane and z along the face's outward normal, so the plate lies at z <= 0. Loops are entries (nestEntries) in that
 * frame, micrometres: the outer loop counterclockwise, every other loop of the face (holes) clockwise.
 */
export function plateOutlineRead(context is Context, face is Query) returns map
{
    const faces = evaluateQuery(context, face);
    if (size(faces) != 1)
        return { "error" : "Pick one flat face." };
    const plane = evPlane(context, { "face" : faces[0] });
    const frame = coordSystem(plane.origin, plane.x, plane.normal);
    const flat = fromWorld(frame);
    const loops = nestChainLoops(nestFlatEdges(context, qAdjacent(faces[0], AdjacencyType.EDGE, EntityType.EDGE), flat));
    if (!nestLevelValid(loops))
        return { "error" : "The face's edges don't close into an outline with holes inside it." };

    // The plate behind the face: how deep it goes, whether anything stands in front, whether the back is flat and parallel.
    const body = qOwnerBody(faces[0]);
    const bounds = evBox3d(context, { "topology" : body, "cSys" : frame, "tight" : true });
    const thickness = -bounds.minCorner[2];
    const front = bounds.maxCorner[2] > PLATE_NEAR * meter;
    var flatBack = false;
    for (var back in evaluateQuery(context, qGeometry(qOwnedByBody(body, EntityType.FACE), GeometryType.PLANE)))
    {
        const p = evPlane(context, { "face" : back });
        if (dot(p.normal, plane.normal) < -1 + 1e-9 && abs(dot(p.origin - plane.origin, plane.normal) + thickness) < PLATE_NEAR * meter)
            flatBack = true;
    }

    var holes = "";
    for (var i = 1; i < size(loops); i += 1)
        holes = holes ~ (holes == "" ? "" : ",") ~ nestEntriesText(nestEntries(loops[i], false));
    const text = "{\"format\":\"plate-outline 1\",\"units\":\"mm\",\"origin\":" ~ plateMm(plane.origin) ~ ",\"x\":" ~ plateDecimals(plane.x) ~
        ",\"normal\":" ~ plateDecimals(plane.normal) ~ ",\"t\":" ~ nestMm(thickness / meter * 1e6) ~ ",\"front\":" ~ (front ? "true" : "false") ~
        ",\"flatBack\":" ~ (flatBack ? "true" : "false") ~ ",\"outline\":" ~ nestEntriesText(nestEntries(loops[0], true)) ~ ",\"holes\":[" ~ holes ~ "]}";
    return { "text" : text };
}
