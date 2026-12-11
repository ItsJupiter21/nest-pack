FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
sheetLayoutIcon::import(path : "52bd477d70255beb980cba84", version : "255aaf19f1bfbed5ff9ebcf3");     // doc/sheet-layout-icon.svg
export import(path : "cfdbcb74b4635e582b1bc6fe", version : "66d414b31aa4dedad5a38826"); // nestCommon.fs
import(path : "0e202c45ef96bed868390e43", version : "86d2a093704e76b9df914e25"); // nestPlace.fs
import(path : "cc919496b674304a85e9a0a4", version : "36221784c6e9be477f72e4f6"); // nestExternal.fs

// Sheet layout: Nest's External tab on its own, for layout tools that work through Onshape's API. On every rebuild it
// writes the parts and the settings (format "nest-layout 3", README.md) into an attribute on the parts, and into the
// variable #sheetLayout (#sheetLayout2… for the ones after the first) to look at, and applies the layout a tool wrote into "Layout". It never packs and has no
// buttons, so it stays quick; it does not measure the distance between parts either (the tool keeps it), only that
// parts lie inside the margins and are as exported.

export const SHEET_LAYOUT_ATTRIBUTE = "nestSheetLayout";
export const SHEET_LAYOUT_VARIABLE = "sheetLayout";      // the export again, to look at in the Variable table

// The first variable name no Sheet layout before this one has taken: sheetLayout, sheetLayout2, sheetLayout3…
export function sheetLayoutVariable(context is Context) returns string
{
    for (var n = 1; n < 1000; n += 1)
    {
        const name = n == 1 ? SHEET_LAYOUT_VARIABLE : SHEET_LAYOUT_VARIABLE ~ n;
        var taken = true;
        try silent
        {
            getVariable(context, name);
        }
        catch
        {
            taken = false;
        }
        if (!taken)
            return name;
    }
    return SHEET_LAYOUT_VARIABLE;
}

annotation { "Feature Type Name" : "Sheet layout", "Icon" : sheetLayoutIcon::BLOB_DATA,
        "Feature Type Description" : "Puts flat parts where a layout tool says. The tool reads the parts from this feature and writes the layout back; " ~
        "for laying parts out in Onshape itself, use Nest." }
export const sheetLayout = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        nestPartsPredicate(definition);

        annotation { "Name" : "Distance between parts", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "The smallest gap the layout tool leaves between parts, usually the tool diameter plus a little." }
        isLength(definition.distance, NEST_DISTANCE);

        nestSheetPredicate(definition);

        annotation { "Name" : "Layout", "MaxLength" : 100000, "Description" : "Written by the layout tool: where each part goes." }
        definition.layout is string;
    }
    {
        const parts = nestParts(context, definition, true);
        var ids = [];
        for (var i = 0; i < size(parts); i += 1)
            ids = append(ids, "" ~ (i + 1));
        const measures = nestMeasures(context, parts);
        var problem = "";
        var placed = undefined;
        if (definition.layout != "")
        {
            // A layout that cannot be used leaves the parts where they are, with a warning: an error would undo the export too.
            try
            {
                placed = nestLayoutPlacements(context, definition, nestParseLayout(definition.layout), parts, ids, measures);
            }
            catch (error)
            {
                problem = error.customMessage is string ? error.customMessage : "The layout cannot be read.";
            }
        }
        // A layout that still fits every part as it is needs no export: reading the outlines is most of a rebuild. Emptying
        // the Layout brings the export back for laying out again (README.md, "When there is no export").
        const fits = placed != undefined && placed.fits;
        const exported = fits ? undefined : nestExportText(context, definition, parts, ids, measures, id + "outline");
        if (definition.layout == "")
            reportFeatureInfo(context, id, size(parts) ~ (size(parts) == 1 ? " part is" : " parts are") ~ " ready for a layout tool.");
        if (placed != undefined)
        {
            var place = mergeMaps(definition, nestSettings(definition));
            place.placements = placed.placements;
            place.distanceCheck = false;
            place.parkErrors = true;
            nestPlace(context, id, place, parts, "Lay out again.", true);
            if (size(placed.changed) > 0)
                problem = "Changed since the layout was made: part " ~ placed.changed[0] ~ (size(placed.changed) > 1 ? " and " ~ (size(placed.changed) - 1) ~ " more" : "") ~
                    ". Lay out again.";
            else if (placed.otherSettings)
                problem = "The layout was made for another sheet or distance. Lay out again.";
        }
        // For the layout tool: the export, and which part each id is.
        for (var i = 0; i < size(parts); i += 1)
            setAttribute(context, { "entities" : parts[i].body, "name" : SHEET_LAYOUT_ATTRIBUTE,
                        "attribute" : i == 0 && exported != undefined ? { "feature" : id[0], "id" : ids[i], "export" : exported.text } :
                            { "feature" : id[0], "id" : ids[i] } });
        // For people: the same text as a variable to read in the Variable table, one per Sheet layout: #sheetLayout for the
        // first, #sheetLayout2, #sheetLayout3… for the ones after it (one name for all of them showed only the last). Empty
        // while the layout fits, so the names stay as they were.
        setVariable(context, sheetLayoutVariable(context), exported == undefined ? "" : exported.text);
        if (problem != "")
        {
            const placing = getFeatureWarning(context, id);
            reportFeatureWarning(context, id, problem ~ (placing is string && placing != "" ? " " ~ placing : ""));
        }
    }, { "pick" : NestPick.PICK, "thickness" : 6 * millimeter, "leaveOut" : qNothing(), "items" : [], "margin" : 10 * millimeter, "distance" : 7 * millimeter,
         "grain" : NestGrain.WIDTH, "corner" : qNothing(), "outlines" : true, "stock" : false, "layout" : "" });
