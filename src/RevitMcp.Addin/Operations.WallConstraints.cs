using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Feature F2 (wall constraints): create_walls top constraint, get_wall_constraints, shared helpers.
// set_wall_constraints lives in Operations.WallConstraints.Set.cs.
internal sealed partial class RevitOperations
{
    private const double MinWallHeight = 0.01;   // feet (~3 mm): below this Revit rejects the wall
    private const double MaxWallHeight = 30000;  // feet, same bound as create_walls

    /// <summary>
    /// Called by create_walls BEFORE its transaction: validate the top-constraint arguments and
    /// return the action that applies them to each new wall inside the transaction, or null.
    /// </summary>
    private Action<Wall>? PrepareWallTopConstraint(Document doc, Dictionary<string, object> args)
    {
        if (!args.ContainsKey("topLevelId"))
        {
            if (args.ContainsKey("topOffset")) throw new ToolException("INVALID_ARGUMENT", "topOffset requiere topLevelId.");
            return null;
        }
        var top = Need<Level>(doc, args.Integer("topLevelId"));
        var bottom = Need<Level>(doc, args.Integer("levelId"));
        double topOffset = LengthArg(args, "topOffset"), baseOffset = LengthArg(args, "baseOffset");
        CheckWallHeight(top.Elevation + topOffset - (bottom.Elevation + baseOffset));
        return wall =>
        {
            SetWallElementId(wall, BuiltInParameter.WALL_HEIGHT_TYPE, top.Id, "la restriccion superior");
            SetWallNumber(wall, BuiltInParameter.WALL_TOP_OFFSET, topOffset, "el desfase superior");
        };
    }

    private static void CheckWallHeight(double height)
    {
        if (height <= MinWallHeight)
            throw new ToolException("INVALID_DIMENSIONS", "El nivel superior mas su desfase debe quedar por encima de la base del muro (nivel base mas desfase).");
        if (height > MaxWallHeight) throw new ToolException("INVALID_DIMENSIONS", "Altura de muro no valida.");
    }

    private static void SetWallElementId(Wall wall, BuiltInParameter id, ElementId value, string label)
    {
        var parameter = WritableWallParameter(wall, id, label);
        if (!parameter.Set(value)) throw new ToolException("PARAMETER_REJECTED", "Revit rechazo " + label + " del muro " + wall.Id.IntegerValue + ".");
    }

    private static void SetWallNumber(Wall wall, BuiltInParameter id, double value, string label)
    {
        var parameter = WritableWallParameter(wall, id, label);
        if (!parameter.Set(value)) throw new ToolException("PARAMETER_REJECTED", "Revit rechazo " + label + " del muro " + wall.Id.IntegerValue + ".");
    }

    private static Parameter WritableWallParameter(Wall wall, BuiltInParameter id, string label)
    {
        var parameter = wall.get_Parameter(id);
        if (parameter == null || parameter.IsReadOnly)
            throw new ToolException("PARAMETER_READ_ONLY", "El muro " + wall.Id.IntegerValue + " no permite modificar " + label
                + " (muro apilado, anclado a otro elemento o parametro bloqueado).");
        return parameter;
    }

    private static ElementId? WallLevelId(Wall wall, BuiltInParameter id)
    {
        var value = wall.get_Parameter(id)?.AsElementId();
        return value == null || value.IntegerValue < 0 ? null : value;
    }

    private static double WallNumber(Wall wall, BuiltInParameter id) => wall.get_Parameter(id)?.AsDouble() ?? 0;
    private static bool? WallFlag(Wall wall, BuiltInParameter id) { var p = wall.get_Parameter(id); return p == null ? (bool?)null : p.AsInteger() == 1; }

    /// <summary>Constraint state of one wall expressed in the requested unit.</summary>
    private object WallSnapshot(Document doc, Wall wall, ForgeTypeId unit)
    {
        double Out(double value) => Math.Round(UnitUtils.ConvertFromInternalUnits(value, unit), 6);
        var baseId = WallLevelId(wall, BuiltInParameter.WALL_BASE_CONSTRAINT);
        var topId = WallLevelId(wall, BuiltInParameter.WALL_HEIGHT_TYPE);
        var box = wall.get_BoundingBox(null);
        return new {
            elementId = wall.Id.IntegerValue,
            baseLevelId = baseId?.IntegerValue, baseLevelName = baseId == null ? null : doc.GetElement(baseId)?.Name,
            baseOffset = Out(WallNumber(wall, BuiltInParameter.WALL_BASE_OFFSET)),
            topConstraint = topId == null ? "unconnected" : "level",
            topLevelId = topId?.IntegerValue, topLevelName = topId == null ? null : doc.GetElement(topId)?.Name,
            topOffset = topId == null ? (double?)null : Out(WallNumber(wall, BuiltInParameter.WALL_TOP_OFFSET)),
            unconnectedHeight = topId == null ? (double?)Out(WallNumber(wall, BuiltInParameter.WALL_USER_HEIGHT_PARAM)) : null,
            height = box == null ? (double?)null : Out(box.Max.Z - box.Min.Z),
            topAttached = WallFlag(wall, BuiltInParameter.WALL_TOP_IS_ATTACHED),
            bottomAttached = WallFlag(wall, BuiltInParameter.WALL_BOTTOM_IS_ATTACHED),
            isStacked = wall.IsStackedWall || wall.IsStackedWallMember,
            unit = UnitName(unit)
        };
    }


    private bool TryWallConstraints(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        if (request.Operation == "get_wall_constraints")
        {
            var unit = CoordinateUnit(args);
            result = new { items = IdList(doc, args).Select(id => WallSnapshot(doc, Need<Wall>(doc, id.IntegerValue), unit)).ToArray() };
            return true;
        }
        if (request.Operation == "set_wall_constraints") { result = SetWallConstraints(doc, args, request); return true; }
        return false;
    }
}
