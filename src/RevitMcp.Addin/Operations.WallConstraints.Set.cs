using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// set_wall_constraints: validates every wall before the single atomic transaction.
internal sealed partial class RevitOperations
{
    private sealed class WallEdit
    {
        public Wall Wall = null!;
        public ElementId BaseLevel = null!;
        public double BaseOffset;
        public ElementId? TopLevel;   // null means unconnected
        public double TopOffset, Height;
    }

    private object SetWallConstraints(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var ids = IdList(doc, args);
        var unit = CoordinateUnit(args);
        bool hasBaseLevel = args.ContainsKey("baseLevelId"), hasBaseOffset = args.ContainsKey("baseOffset");
        bool hasTopLevel = args.ContainsKey("topLevelId"), hasTopOffset = args.ContainsKey("topOffset"), hasHeight = args.ContainsKey("unconnectedHeight");
        string mode = args.Text("topConstraint");
        if (mode != "" && mode != "level" && mode != "unconnected") throw new ToolException("INVALID_ARGUMENT", "topConstraint debe ser level o unconnected.");
        if (!(hasBaseLevel || hasBaseOffset || hasTopLevel || hasTopOffset || hasHeight || mode != ""))
            throw new ToolException("NO_CHANGES", "Indica al menos una restriccion a cambiar.");
        if (mode == "level" && hasHeight) throw new ToolException("INVALID_ARGUMENT", "unconnectedHeight no aplica con topConstraint=level.");
        if (mode == "unconnected" && (hasTopLevel || hasTopOffset)) throw new ToolException("INVALID_ARGUMENT", "topLevelId y topOffset no aplican con topConstraint=unconnected.");
        if (mode == "" && hasTopLevel && hasHeight) throw new ToolException("AMBIGUOUS_TOP", "topLevelId y unconnectedHeight a la vez: indica topConstraint.");
        if (mode == "" && hasHeight && hasTopOffset) throw new ToolException("INVALID_ARGUMENT", "topOffset no aplica a una altura no conectada.");
        var newBase = hasBaseLevel ? Need<Level>(doc, args.Integer("baseLevelId")) : null;
        var newTop = hasTopLevel ? Need<Level>(doc, args.Integer("topLevelId")) : null;
        if (mode == "" && hasTopLevel) mode = "level";
        if (mode == "" && hasHeight) mode = "unconnected";
        double baseOffset = hasBaseOffset ? LengthArg(args, "baseOffset") : 0, topOffset = hasTopOffset ? LengthArg(args, "topOffset") : 0;
        double height = hasHeight ? LengthArg(args, "unconnectedHeight") : 0;

        var edits = new List<WallEdit>();
        foreach (var id in ids)
        {
            var wall = Need<Wall>(doc, id.IntegerValue);
            if (wall.IsStackedWall || wall.IsStackedWallMember)
                throw new ToolException("UNSUPPORTED_WALL", "El muro " + id.IntegerValue + " es apilado (o miembro de uno): sus restricciones no se editan aqui.");
            var edit = new WallEdit { Wall = wall,
                BaseLevel = newBase?.Id ?? WallLevelId(wall, BuiltInParameter.WALL_BASE_CONSTRAINT) ?? throw new ToolException("UNSUPPORTED_WALL", "El muro " + id.IntegerValue + " no tiene nivel base."),
                BaseOffset = hasBaseOffset ? baseOffset : WallNumber(wall, BuiltInParameter.WALL_BASE_OFFSET) };
            var currentTop = WallLevelId(wall, BuiltInParameter.WALL_HEIGHT_TYPE);
            string target = mode != "" ? mode : currentTop == null ? "unconnected" : "level";
            if (target == "level")
            {
                edit.TopLevel = newTop?.Id ?? currentTop ?? throw new ToolException("INVALID_ARGUMENT", "El muro " + id.IntegerValue + " no tiene nivel superior: indica topLevelId.");
                edit.TopOffset = hasTopOffset ? topOffset : WallNumber(wall, BuiltInParameter.WALL_TOP_OFFSET);
                CheckWallHeight(((Level)doc.GetElement(edit.TopLevel)).Elevation + edit.TopOffset
                    - (((Level)doc.GetElement(edit.BaseLevel)).Elevation + edit.BaseOffset));
            }
            else
            {
                if (hasTopOffset) throw new ToolException("INVALID_ARGUMENT", "topOffset no aplica al muro " + id.IntegerValue + ": su parte superior no esta conectada.");
                edit.Height = hasHeight ? height : WallNumber(wall, BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                CheckWallHeight(edit.Height);
            }
            edits.Add(edit);
        }

        var plan = new { unit = args.Text("unit", "meters"), walls = edits.Select(e => new {
            elementId = e.Wall.Id.IntegerValue, before = WallSnapshot(doc, e.Wall, unit), after = AfterSnapshot(doc, e, unit) }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            foreach (var edit in edits)
            {
                CheckDeadline(request);
                var wall = edit.Wall;
                if (hasBaseLevel) SetWallElementId(wall, BuiltInParameter.WALL_BASE_CONSTRAINT, edit.BaseLevel, "el nivel base");
                if (hasBaseOffset) SetWallNumber(wall, BuiltInParameter.WALL_BASE_OFFSET, edit.BaseOffset, "el desfase de base");
                if (edit.TopLevel != null)
                {
                    SetWallElementId(wall, BuiltInParameter.WALL_HEIGHT_TYPE, edit.TopLevel, "la restriccion superior");
                    if (hasTopOffset) SetWallNumber(wall, BuiltInParameter.WALL_TOP_OFFSET, edit.TopOffset, "el desfase superior");
                }
                else
                {
                    if (WallLevelId(wall, BuiltInParameter.WALL_HEIGHT_TYPE) != null)
                        SetWallElementId(wall, BuiltInParameter.WALL_HEIGHT_TYPE, ElementId.InvalidElementId, "la restriccion superior");
                    SetWallNumber(wall, BuiltInParameter.WALL_USER_HEIGHT_PARAM, edit.Height, "la altura no conectada");
                }
            }
            doc.Regenerate();
            return new { items = edits.Select(e => WallSnapshot(doc, e.Wall, unit)).ToArray() };
        });
    }

    private object AfterSnapshot(Document doc, WallEdit edit, ForgeTypeId unit)
    {
        double Out(double value) => Math.Round(UnitUtils.ConvertFromInternalUnits(value, unit), 6);
        return new {
            baseLevelId = edit.BaseLevel.IntegerValue, baseLevelName = doc.GetElement(edit.BaseLevel)?.Name, baseOffset = Out(edit.BaseOffset),
            topConstraint = edit.TopLevel == null ? "unconnected" : "level",
            topLevelId = edit.TopLevel?.IntegerValue, topLevelName = edit.TopLevel == null ? null : doc.GetElement(edit.TopLevel)?.Name,
            topOffset = edit.TopLevel == null ? (double?)null : Out(edit.TopOffset),
            unconnectedHeight = edit.TopLevel == null ? (double?)Out(edit.Height) : null };
    }
}
