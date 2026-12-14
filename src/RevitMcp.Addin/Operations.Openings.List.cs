using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// list_openings: read-only, never opens a transaction.
internal sealed partial class RevitOperations
{
    // wall = rectangular opening in a wall; host = floor/roof/ceiling; shaft = no host (vertical shaft
    // across levels); other = any other host (beam, brace, column).
    private static string OpeningKind(Opening opening)
    {
        var host = opening.Host;
        if (host == null) return "shaft";
        if (host is Wall) return "wall";
        return IsOpeningHost(host) ? "host" : "other";
    }

    private static object? LevelRef(Document doc, Element element, BuiltInParameter parameter)
    {
        var id = element.get_Parameter(parameter)?.AsElementId();
        if (id == null || id == ElementId.InvalidElementId) return null;
        var level = doc.GetElement(id) as Level;
        return level == null ? null : new { levelId = level.Id.IntegerValue, name = level.Name };
    }

    private static double? ParameterLength(Element element, BuiltInParameter[] candidates, ForgeTypeId unit)
    {
        foreach (var id in candidates)
        {
            var parameter = element.get_Parameter(id);
            if (parameter != null && parameter.StorageType == StorageType.Double) return UnitUtils.ConvertFromInternalUnits(parameter.AsDouble(), unit);
        }
        return null;
    }

    private object OpeningData(Document doc, Opening opening, ForgeTypeId unit)
    {
        var kind = OpeningKind(opening);
        List<object>? curves = null;
        object? rect = null;
        if (opening.IsRectBoundary)
        {
            var corners = opening.BoundaryRect;
            if (corners != null) rect = corners.Select(point => Coordinates(point, unit)).ToArray();
        }
        else if (opening.BoundaryCurves != null)
        {
            curves = new List<object>();
            foreach (Curve curve in opening.BoundaryCurves) curves.Add(CurveData(curve, unit));
        }
        return new { elementId = opening.Id.IntegerValue, kind, hostId = opening.Host?.Id.IntegerValue,
            hostClass = opening.Host?.GetType().Name, isRectBoundary = opening.IsRectBoundary,
            bottomLevel = kind == "shaft" ? LevelRef(doc, opening, BuiltInParameter.SCHEDULE_BASE_LEVEL_PARAM) : null,
            topLevel = kind == "shaft" ? LevelRef(doc, opening, BuiltInParameter.SCHEDULE_TOP_LEVEL_PARAM) : null,
            bottomOffset = kind == "shaft" ? ParameterLength(opening, ShaftBaseOffset, unit) : null,
            topOffset = kind == "shaft" ? ParameterLength(opening, ShaftTopOffset, unit) : null,
            boundaryRect = rect, boundaryCurves = curves, unit = UnitName(unit) };
    }


    private object ListOpenings(Document doc, Dictionary<string, object> args)
    {
        int after = args.Integer("afterId"), limit = args.Bounded("limit", 100, 1, 200);
        var unit = CoordinateUnit(args);
        int? hostId = args.ContainsKey("hostId") ? (int?)args.Integer("hostId") : null;
        if (hostId.HasValue) NeedElement(doc, hostId.Value);
        var openings = new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>()
            .Where(o => o.Id.IntegerValue > after && (!hostId.HasValue || o.Host?.Id.IntegerValue == hostId.Value))
            .OrderBy(o => o.Id.IntegerValue).Take(limit + 1).ToList();
        var page = openings.Take(limit).Select(o => OpeningData(doc, o, unit)).ToArray();
        bool more = openings.Count > limit;
        return new { count = page.Length, openings = page, hasMore = more, nextAfterId = more ? (int?)openings[limit - 1].Id.IntegerValue : null };
    }
}
