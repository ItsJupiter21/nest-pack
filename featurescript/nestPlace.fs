FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "bb611c2625b5d94d08d3a7e7"); // nestCommon.fs
import(path : "fa137f22fde09fba9b9e6cf2", version : "2cb551d6c548101d90955041"); // nestRects.fs

// Nest: applying stored placements, and parking what no longer fits.

// ---- placing stored placements (both tabs) ----

// Every picked part, how it lies flat, and room for where its copies go. Throws for bad picks. asDrawn: each part as it lies
// in its Part Studio (Sheet layout: the layout tool turns them), else turned to its box of least area (Nest's own packer).
export function nestParts(context is Context, definition is map, asDrawn is boolean) returns array
{
    var parts = [];
    var bodies = [];
    const all = nestItems(context, definition);
    for (var item in all.items)
    {
        const body = evaluateQuery(context, item.part)[0];
        if (isIn(body, bodies))
            throw regenError("A part is listed twice. Use Copies instead.", ["items"], body);
        const flat = nestFlat(context, mergeMaps(item, { "asDrawn" : asDrawn }));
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
// display settings; "distanceCheck" false skips measuring the distance between parts, "parkErrors" true parks parts that
// break the rules instead of failing. A placement with "flip" turns the part over first (nestTurnOver). A part without
// a usable placement is parked left of the sheets with a warning that
// ends with "again".
export function nestPlace(context is Context, id is Id, definition is map, parts is array, again is string, strict is boolean)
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
            const over = p.flip == true ? nestTurnOver(part.flat) : identityTransform();
            const now = base * nestTurn(vector(pitch * p.sheet + nestLength(p.x), nestLength(p.y)), p.angle / 1000) * over * part.flat.transform;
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
            for (var other in (definition.distanceCheck == false ? [] : kept))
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
    // A layout from elsewhere that breaks the rules is an error: nothing moves until it is fixed. (Sheet layout parks those
    // parts instead, so its export stays readable.)
    if (strict && definition.parkErrors != true)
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
