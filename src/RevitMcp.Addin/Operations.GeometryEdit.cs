using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Feature F4 (edit existing geometry and joins). Owned by this file only.
// Server counterpart: ToolCatalog.GeometryEdit.cs. Split in Operations.GeometryEdit.Split.cs and
// Operations.GeometryEdit.Joins.cs.
internal sealed partial class RevitOperations
{
    private bool TryGeometryEdit(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        switch (request.Operation)
        {
            case "set_location_curve": result = SetLocationCurve(doc, args, request); return true;
            case "split_elements": result = SplitElements(doc, args, request); return true;
            case "trim_extend_corner": result = TrimExtendCorner(doc, args, request); return true;
            case "join_geometry": case "unjoin_geometry": case "switch_join_order":
                result = JoinOperation(doc, args, request); return true;
            case "get_joined_elements": result = GetJoinedElements(doc, args); return true;
            case "set_wall_join_allowed": result = SetWallJoinAllowed(doc, args, request); return true;
            default: return false;
        }
    }

    /// <summary>Objects of a batch list, every entry a JSON object.</summary>
    private static List<Dictionary<string, object>> ItemList(Dictionary<string, object> args, string key, int max)
    {
        var raw = args.Array(key);
        if (raw.Length == 0 || raw.Length > max) throw new ToolException("INVALID_ARGUMENT", "De 1 a " + max + " elementos en " + key + ".");
        return raw.Select(item => item as Dictionary<string, object> ?? throw new ToolException("INVALID_ARGUMENT", "Cada entrada de " + key + " debe ser un objeto.")).ToList();
    }

    private static void RequireDistinct(IEnumerable<int> ids)
    {
        var list = ids.ToList();
        if (list.Distinct().Count() != list.Count) throw new ToolException("DUPLICATE_ID", "Elemento repetido en el lote.");
    }

    /// <summary>Location curve of a curve-driven element; grids are rejected (they use SetCurveInView).</summary>
    private static LocationCurve LocationOf(Element element)
    {
        if (element is Grid) throw new ToolException("UNSUPPORTED_ELEMENT", "El eje " + element.Id.IntegerValue + " no se edita con esta herramienta.");
        var location = element.Location as LocationCurve;
        if (location == null || location.Curve == null || !location.Curve.IsBound)
            throw new ToolException("NOT_CURVE_DRIVEN", "El elemento " + element.Id.IntegerValue + " no esta guiado por una curva.");
        if (!(location.Curve is Line || location.Curve is Arc))
            throw new ToolException("UNSUPPORTED_CURVE", "El elemento " + element.Id.IntegerValue + " usa una curva que no es linea ni arco.");
        return location;
    }

    private object SetLocationCurve(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var unit = CoordinateUnit(args);
        var rows = ItemList(args, "items", 100);
        RequireDistinct(rows.Select(r => r.Integer("elementId")));
        var changes = rows.Select(row => {
            var element = NeedElement(doc, row.Integer("elementId"));
            var location = LocationOf(element);
            var old = location.Curve;
            var next = SegmentCurve(row.ContainsKey("segment") ? row["segment"] : null!, unit);
            if (element is Wall) next = AtElevation(next, old.GetEndPoint(0).Z);
            return new { Element = element, Location = location, Old = old, New = next };
        }).ToList();
        var plan = new { items = changes.Select(c => new { elementId = c.Element.Id.IntegerValue, current = CurveData(c.Old, unit), requested = CurveData(c.New, unit) }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            foreach (var change in changes) { CheckDeadline(request); change.Location.Curve = change.New; }
            doc.Regenerate();
            // Revit can accept the assignment and keep the old curve (e.g. a straight wall asked to become
            // an arc). Never report that as success: verify and roll back the whole batch.
            foreach (var change in changes)
            {
                var actual = (change.Element.Location as LocationCurve)?.Curve;
                bool applied = actual != null && actual.GetType() == change.New.GetType()
                    && actual.GetEndPoint(0).IsAlmostEqualTo(change.New.GetEndPoint(0), 1e-4)
                    && actual.GetEndPoint(1).IsAlmostEqualTo(change.New.GetEndPoint(1), 1e-4);
                if (!applied) throw new ToolException("CURVE_CHANGE_NOT_APPLIED", "Revit no aplico la curva al elemento " + change.Element.Id.IntegerValue
                    + (actual != null && actual.GetType() != change.New.GetType() ? ": no admite cambiar entre recta y arco; crea un elemento nuevo con esa curva." : "."));
            }
            return ResultElements(doc, changes.Select(c => c.Element.Id));
        });
    }
}
