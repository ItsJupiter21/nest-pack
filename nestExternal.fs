FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "68d8ab98c579947642aaf79b"); // nestCommon.fs
import(path : "d0e47ce81be9f6992aaacb51", version : "ae971c95fb799117d60222e3"); // nestOutline.fs

// Nest: the External tab. The parts go out as text; a layout made elsewhere comes back.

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
