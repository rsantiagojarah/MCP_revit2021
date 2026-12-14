using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Feature F3 (floor, roof and shaft openings). Owned by this file only.
// create_host_opening  -> doc.Create.NewOpening(Element, CurveArray, bool)   (floor, roof, ceiling)
// create_shaft_opening -> doc.Create.NewOpening(Level, Level, CurveArray)    (vertical shaft)
// list_openings        -> read-only, no transaction. See Operations.Openings.List.cs.
internal sealed partial class RevitOperations
{
    private sealed class HostOpeningPlan
    {
        public Element Host = null!;
        public List<Curve> Boundary = null!;
        public bool Perpendicular;
    }

    private bool TryOpenings(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        var name = request.Operation;
        if (name == "list_openings") { result = ListOpenings(doc, args); return true; }
        if (name == "create_host_opening") { result = CreateHostOpenings(doc, args, request); return true; }
        if (name == "create_shaft_opening") { result = CreateShaftOpening(doc, args, request); return true; }
        return false;
    }

    private static bool IsOpeningHost(Element host) => host is Floor || host is RoofBase || host is Ceiling;

    /// <summary>Elevation of the sketch plane: host level when it has one, else the bottom of its bounding box.</summary>
    private static double HostPlaneElevation(Document doc, Element host)
    {
        if (host.LevelId != ElementId.InvalidElementId && doc.GetElement(host.LevelId) is Level level) return level.Elevation;
        var box = host.get_BoundingBox(null) ?? throw new ToolException("INVALID_HOST", "El anfitrion " + host.Id.IntegerValue + " no tiene geometria.");
        return box.Min.Z;
    }

    private static List<HostOpeningPlan> HostOpeningPlans(Document doc, Dictionary<string, object> args)
    {
        var plans = new List<HostOpeningPlan>();
        bool batch = args.ContainsKey("openings");
        if (batch == (args.ContainsKey("hostId") || args.ContainsKey("boundary")))
            throw new ToolException("INVALID_ARGUMENT", "Usa hostId + boundary para un hueco, o openings para varios, pero no ambos.");
        var items = new List<Dictionary<string, object>>();
        var defaultPerpendicular = args.Boolean("perpendicular", true);
        if (batch)
        {
            var raw = args.Array("openings");
            if (raw.Length == 0 || raw.Length > 50) throw new ToolException("INVALID_ARGUMENT", "De 1 a 50 huecos en openings.");
            foreach (var item in raw)
            {
                var source = item as Dictionary<string, object> ?? throw new ToolException("INVALID_ARGUMENT", "Cada hueco requiere hostId y boundary.");
                var copy = new Dictionary<string, object>(source);
                copy["unit"] = args.Text("unit", "meters"); // the unit is global to the call
                items.Add(copy);
            }
        }
        else items.Add(args);
        foreach (var item in items)
        {
            if (!item.ContainsKey("hostId") || !item.ContainsKey("boundary")) throw new ToolException("INVALID_ARGUMENT", "Cada hueco requiere hostId y boundary.");
            var host = NeedElement(doc, item.Integer("hostId"));
            if (!IsOpeningHost(host))
                throw new ToolException("INVALID_HOST", "El elemento " + host.Id.IntegerValue + " (" + host.GetType().Name + ") no es suelo, cubierta ni techo.");
            var boundary = ClosedBoundary(item, "boundary", HostPlaneElevation(doc, host));
            plans.Add(new HostOpeningPlan { Host = host, Boundary = boundary, Perpendicular = item.Boolean("perpendicular", defaultPerpendicular) });
        }
        return plans;
    }

    private static double? HostVolume(Element host) => host.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble();

    private object CreateHostOpenings(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var plans = HostOpeningPlans(doc, args);
        var unit = CoordinateUnit(args);
        var preview = new { count = plans.Count, openings = plans.Select(p => new { hostId = p.Host.Id.IntegerValue, className = p.Host.GetType().Name,
            perpendicular = p.Perpendicular, segments = p.Boundary.Count }).ToArray() };
        return Transactional(doc, args, request, preview, () => {
            var before = plans.Select(p => p.Host).GroupBy(h => h.Id.IntegerValue).ToDictionary(g => g.Key, g => HostVolume(g.First()));
            var created = new List<Opening>();
            foreach (var plan in plans)
            {
                CheckDeadline(request);
                created.Add(doc.Create.NewOpening(plan.Host, ToCurveArray(plan.Boundary), plan.Perpendicular));
            }
            doc.Regenerate();
            var cuts = before.Select(pair => {
                var after = HostVolume(doc.GetElement(new ElementId(pair.Key)));
                return new { hostId = pair.Key,
                    volumeBefore = pair.Value.HasValue ? (double?)UnitUtils.ConvertFromInternalUnits(pair.Value.Value, UnitTypeId.CubicMeters) : null,
                    volumeAfter = after.HasValue ? (double?)UnitUtils.ConvertFromInternalUnits(after.Value, UnitTypeId.CubicMeters) : null,
                    volumeUnit = "m3",
                    volumeReduced = pair.Value.HasValue && after.HasValue ? (bool?)(after.Value < pair.Value.Value - 1e-9) : null };
            }).ToArray();
            return new { elements = created.Select(ElementInfo).ToArray(), cutCheck = cuts };
        });
    }

    private static readonly BuiltInParameter[] ShaftBaseOffset = { BuiltInParameter.SCHEDULE_BASE_LEVEL_OFFSET_PARAM, BuiltInParameter.WALL_BASE_OFFSET };
    private static readonly BuiltInParameter[] ShaftTopOffset = { BuiltInParameter.SCHEDULE_TOP_LEVEL_OFFSET_PARAM, BuiltInParameter.WALL_TOP_OFFSET };

    private static void SetShaftOffset(Element shaft, BuiltInParameter[] candidates, double value, string label)
    {
        foreach (var id in candidates)
        {
            var parameter = shaft.get_Parameter(id);
            if (parameter == null || parameter.IsReadOnly || parameter.StorageType != StorageType.Double) continue;
            parameter.Set(value);
            return;
        }
        throw new ToolException("PARAMETER_NOT_FOUND", "El hueco vertical no expone un parametro editable para " + label + ".");
    }

    private object CreateShaftOpening(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var bottom = Need<Level>(doc, args.Integer("bottomLevelId"));
        var top = Need<Level>(doc, args.Integer("topLevelId"));
        double bottomOffset = LengthArg(args, "bottomOffset"), topOffset = LengthArg(args, "topOffset");
        if (top.Elevation + topOffset <= bottom.Elevation + bottomOffset)
            throw new ToolException("INVALID_LEVELS", "El nivel superior (con su desfase) debe quedar por encima del inferior.");
        var boundary = ClosedBoundary(args, "boundary", bottom.Elevation);
        var preview = new { bottomLevelId = bottom.Id.IntegerValue, topLevelId = top.Id.IntegerValue, bottomOffset = args.ContainsKey("bottomOffset") ? args["bottomOffset"] : 0,
            topOffset = args.ContainsKey("topOffset") ? args["topOffset"] : 0, segments = boundary.Count };
        return Transactional(doc, args, request, preview, () => {
            var shaft = doc.Create.NewOpening(bottom, top, ToCurveArray(boundary));
            if (bottomOffset != 0) SetShaftOffset(shaft, ShaftBaseOffset, bottomOffset, "bottomOffset");
            if (topOffset != 0) SetShaftOffset(shaft, ShaftTopOffset, topOffset, "topOffset");
            doc.Regenerate();
            return new { elements = new[] { ElementInfo(shaft) } };
        });
    }
}
