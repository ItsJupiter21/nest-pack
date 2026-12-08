FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
import(path : "cfdbcb74b4635e582b1bc6fe", version : "68d8ab98c579947642aaf79b"); // nestCommon.fs
import(path : "fa137f22fde09fba9b9e6cf2", version : "289d1c5e20e307f6e084c635"); // nestRects.fs
import(path : "d0e47ce81be9f6992aaacb51", version : "ae971c95fb799117d60222e3"); // nestOutline.fs
import(path : "6819ff45e89650a7245fb620", version : "326e6168fbb8531c6e1a7768"); // nestPack.fs
import(path : "cc919496b674304a85e9a0a4", version : "514339dcc3f982ecf16009d2"); // nestExternal.fs

// Nest: the dialog's shared parameters and the Nest button.

// ---- the button ----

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
