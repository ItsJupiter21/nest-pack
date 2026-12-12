FeatureScript 3132;
// SPDX-License-Identifier: MIT
import(path : "onshape/std/common.fs", version : "3132.0");
nestIcon::import(path : "ae7bfaa7897927c11c2718a1", version : "17173920837879d38d4ef63a");     // doc/icon.svg
nestPicture::import(path : "c91254110138a48d58874231", version : "280a2209317c37ea969f8178");  // doc/description.png
export import(path : "cfdbcb74b4635e582b1bc6fe", version : "bb611c2625b5d94d08d3a7e7"); // nestCommon.fs
export import(path : "fa137f22fde09fba9b9e6cf2", version : "2cb551d6c548101d90955041"); // nestRects.fs
export import(path : "d0e47ce81be9f6992aaacb51", version : "7f81a9de3a28d5be207e70dd"); // nestOutline.fs
export import(path : "6819ff45e89650a7245fb620", version : "0a9512e4da890392194b5f0e"); // nestPack.fs
export import(path : "74f37d3f3a4304cbc8cd3003", version : "8f44e1e2e050c36f0ca210b0"); // nestUi.fs
export import(path : "0e202c45ef96bed868390e43", version : "751c341f0988ed958050f075"); // nestPlace.fs
export import(path : "cc919496b674304a85e9a0a4", version : "9b6e89e1b7c131513bdad4b0"); // nestExternal.fs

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

// ---- the feature ----

annotation { "Feature Type Name" : "Nest", "Icon" : nestIcon::BLOB_DATA, "Description Image" : nestPicture::BLOB_DATA,
        "Feature Type Description" : "Lays flat parts on sheets for cutting. Pick parts, set the sheet and press <b>Nest</b>. " ~
        "The layout stays as it is until Nest is pressed again, so rebuilding does not disturb CAM. " ~
        "On the <b>External</b> tab, <b>Export</b> the parts to another layout tool and paste its layout back. " ~
        "A layout tool made for it: https://itsjupiter21.github.io/nest-pack/",
        "Editing Logic Function" : "nestEditLogic" }
export const nest = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Layout by", "UIHint" : [UIHint.HORIZONTAL_ENUM, UIHint.REMEMBER_PREVIOUS_VALUE],
                    "Description" : "Local: this feature nests the parts. External: another layout tool does, through Export and Layout." }
        definition.runner is NestRunner;

        nestPartsPredicate(definition);

        annotation { "Name" : "Distance between parts", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                    "Description" : "The smallest gap left between parts, usually the tool diameter plus a little. It does not apply at the sheet's edge, which has its own margin. Local: changing it here nests again. External: exported as it is; the layout tool keeps it." }
        isLength(definition.distance, NEST_DISTANCE);

        if (definition.runner == NestRunner.LOCAL)
        {
            annotation { "Name" : "Fit by outline", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                        "Description" : "Fits parts together by their real outlines, so one can lie in another's hollow. Slower. Off, every part counts as a rectangle. Applies when Nest is pressed." }
            definition.byOutline is boolean;
        }

        nestSheetPredicate(definition);

        if (definition.runner == NestRunner.LOCAL)
        {
            annotation { "Name" : "Nest" }
            isButton(definition.nest);
        }
        else
        {
            annotation { "Name" : "Export" }
            isButton(definition.exportParts);

            annotation { "Name" : "Exported parts", "MaxLength" : 100000,
                        "Description" : "Filled by Export. Copy it into the layout tool." }
            definition.forTool is string;

            annotation { "Name" : "Link", "MaxLength" : 100000,
                        "Description" : "Filled by Export. Paste it into a browser: our layout tool opens with the exported parts." }
            definition.toolLink is string;

            annotation { "Name" : "Layout", "MaxLength" : 100000,
                        "Description" : "Paste the layout tool's answer here." }
            definition.layout is string;
        }

        annotation { "Name" : "Exported", "Item name" : "part", "UIHint" : UIHint.ALWAYS_HIDDEN }
        definition.exported is array;
        for (var e in definition.exported)
        {
            annotation { "Name" : "Id", "UIHint" : UIHint.ALWAYS_HIDDEN }
            e.exportedId is string;
            annotation { "Name" : "Part", "Filter" : EntityType.BODY, "UIHint" : UIHint.ALWAYS_HIDDEN }
            e.exportedPart is Query;
            annotation { "Name" : "W", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedW, NEST_INT);
            annotation { "Name" : "H", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedH, NEST_INT);
            annotation { "Name" : "Area", "UIHint" : UIHint.ALWAYS_HIDDEN }
            isInteger(e.exportedArea, NEST_INT);
            // Exported as the part lies in its Part Studio. An export made before Nest did this (turned to its box of least
            // area) is missing it, and its layout must be made again.
            annotation { "Name" : "As drawn", "Default" : false, "UIHint" : UIHint.ALWAYS_HIDDEN }
            e.exportedAsDrawn is boolean;
        }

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
        // The External tab sends parts as they lie, like Sheet layout: the layout tool packs outlines and turns them itself.
        // The box of least area is only for Nest's own box packer.
        const parts = nestParts(context, definition, definition.runner == NestRunner.EXTERNAL);
        if (definition.runner == NestRunner.EXTERNAL)
        {
            if (definition.forTool == "" && size(definition.exported) > 0 && definition.layout == "")
            {
                reportFeatureWarning(context, id, "The export is longer than the 100,000 characters the box holds. Export fewer parts per Nest, " ~
                        "or use Sheet layout with a layout tool that reads it from Onshape.");
                return;
            }
            if (definition.layout == "")
            {
                reportFeatureInfo(context, id, definition.forTool == "" ? "Press Export, paste the Link into a browser (or copy the exported parts into another tool), and paste the layout below." :
                        "Paste the Link into a browser (or copy the exported parts into another tool) and paste the layout below.");
                return;
            }
            if (size(definition.exported) == 0)
                throw regenError("Press Export first: the layout needs the exported parts.", ["forTool"]);
            var placed = mergeMaps(definition, nestSettings(definition));
            placed.placements = nestReadLayout(context, definition, parts);
            nestPlace(context, id, placed, parts, "Export and lay out again.", true);
            return;
        }

        if (!definition.nested)
        {
            reportFeatureInfo(context, id, "Press Nest to lay out " ~ size(parts) ~ (size(parts) == 1 ? " part." : " different parts."));
            return;
        }

        nestPlace(context, id, definition, parts, "Press Nest again.", false);
    }, { "pick" : NestPick.PICK, "thickness" : 6 * millimeter, "leaveOut" : qNothing(), "items" : [], "byOutline" : true, "margin" : 10 * millimeter, "distance" : 7 * millimeter, "grain" : NestGrain.WIDTH,
         "corner" : qNothing(), "outlines" : true, "stock" : false, "nested" : false, "nestedWidth" : 0, "nestedHeight" : 0,
         "nestedMargin" : 0, "nestedDistance" : 0, "placements" : [], "runner" : NestRunner.LOCAL, "toolLink" : "", "forTool" : "", "layout" : "", "exported" : [] });
