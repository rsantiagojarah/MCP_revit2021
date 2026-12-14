using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// F4: split_elements and trim_extend_corner.
internal sealed partial class RevitOperations
{
    private const double MinSplitDistance = 0.1; // feet from either end of the curve.

    private enum SplitKind { Copy, Pipe, Duct }

    private static SplitKind SplitKindOf(Element element)
    {
        if (element is Autodesk.Revit.DB.Plumbing.Pipe) return SplitKind.Pipe;
        if (element is Autodesk.Revit.DB.Mechanical.Duct) return SplitKind.Duct;
        if (element is Wall || element is CurveElement) return SplitKind.Copy;
        if (element is FamilyInstance fi && (fi.StructuralType == Autodesk.Revit.DB.Structure.StructuralType.Beam || fi.StructuralType == Autodesk.Revit.DB.Structure.StructuralType.Brace)) return SplitKind.Copy;
        throw new ToolException("UNSUPPORTED_ELEMENT", "El elemento " + element.Id.IntegerValue + " no se puede partir: use muros, vigas, arriostramientos, lineas, tuberias o conductos.");
    }

    /// <summary>The two halves of a curve cut at normalized parameter t.</summary>
    private static Curve[] CutCurve(Curve curve, double t)
    {
        var p0 = curve.GetEndPoint(0); var p1 = curve.GetEndPoint(1);
        var cut = curve.Evaluate(t, true);
        if (curve is Line) return new Curve[] { Line.CreateBound(p0, cut), Line.CreateBound(cut, p1) };
        return new Curve[] { Arc.Create(p0, cut, curve.Evaluate(t / 2, true)), Arc.Create(cut, p1, curve.Evaluate((t + 1) / 2, true)) };
    }

    private object SplitElements(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var unit = CoordinateUnit(args);
        var rows = ItemList(args, "items", 100);
        RequireDistinct(rows.Select(r => r.Integer("elementId")));
        var jobs = rows.Select(row => {
            var element = NeedElement(doc, row.Integer("elementId"));
            var kind = SplitKindOf(element);
            var curve = LocationOf(element).Curve;
            if (kind != SplitKind.Copy && !(curve is Line)) throw new ToolException("UNSUPPORTED_CURVE", "Las tuberias y conductos solo se parten si son rectos.");
            var projected = curve.Project(ModelPoint(row.ContainsKey("point") ? row["point"] : null!, unit));
            if (projected == null) throw new ToolException("POINT_NOT_ON_CURVE", "El punto no se proyecta sobre el elemento " + element.Id.IntegerValue + ".");
            double t = curve.ComputeNormalizedParameter(projected.Parameter);
            if (projected.XYZPoint.DistanceTo(curve.GetEndPoint(0)) < MinSplitDistance || projected.XYZPoint.DistanceTo(curve.GetEndPoint(1)) < MinSplitDistance)
                throw new ToolException("SPLIT_TOO_CLOSE_TO_END", "El punto cae demasiado cerca de un extremo del elemento " + element.Id.IntegerValue + ".");
            var halves = CutCurve(curve, t);
            return new { Element = element, Kind = kind, Point = projected.XYZPoint, Halves = halves };
        }).ToList();
        var plan = new { items = jobs.Select(j => new { elementId = j.Element.Id.IntegerValue, splitPoint = Coordinates(j.Point, unit),
            first = CurveData(j.Halves[0], unit), second = CurveData(j.Halves[1], unit),
            note = "El tramo 'first' conserva el id original y las puertas/ventanas alojadas." }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            var created = new List<ElementId>();
            var items = new List<object>();
            foreach (var job in jobs)
            {
                CheckDeadline(request);
                ElementId second;
                if (job.Kind == SplitKind.Pipe) second = Autodesk.Revit.DB.Plumbing.PlumbingUtils.BreakCurve(doc, job.Element.Id, job.Point);
                else if (job.Kind == SplitKind.Duct) second = Autodesk.Revit.DB.Mechanical.MechanicalUtils.BreakCurve(doc, job.Element.Id, job.Point);
                else
                {
                    second = ElementTransformUtils.CopyElement(doc, job.Element.Id, XYZ.Zero).FirstOrDefault()
                        ?? throw new ToolException("SPLIT_FAILED", "Revit no copio el elemento " + job.Element.Id.IntegerValue + ".");
                    LocationOf(job.Element).Curve = job.Halves[0];
                    LocationOf(NeedElement(doc, second.IntegerValue)).Curve = job.Halves[1];
                }
                created.Add(second);
                items.Add(new { elementId = job.Element.Id.IntegerValue, newElementId = second.IntegerValue });
            }
            return new { items, elements = jobs.Select(j => j.Element.Id).Concat(created).Select(id => ElementInfo(NeedElement(doc, id.IntegerValue))).ToArray() };
        });
    }

    private object TrimExtendCorner(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var unit = CoordinateUnit(args);
        var pairs = ItemList(args, "pairs", 50);
        var current = new Dictionary<int, Line>();
        var original = new Dictionary<int, Curve>();
        var steps = new List<object>();
        Line Get(int id)
        {
            if (current.TryGetValue(id, out var known)) return known;
            var element = NeedElement(doc, id);
            if (!(element is Wall) && !(element is FamilyInstance)) throw new ToolException("UNSUPPORTED_ELEMENT", "El elemento " + id + " debe ser un muro o una viga.");
            var line = LocationOf(element).Curve as Line ?? throw new ToolException("UNSUPPORTED_CURVE", "El elemento " + id + " debe ser recto.");
            original[id] = line; current[id] = line;
            return line;
        }
        foreach (var pair in pairs)
        {
            int a = pair.Integer("first"), b = pair.Integer("second");
            if (a == b) throw new ToolException("DUPLICATE_ID", "Un par requiere dos elementos distintos.");
            var first = Get(a); var second = Get(b);
            var corner = PlanIntersection(first, second, a, b);
            current[a] = MoveNearestEnd(first, corner, a);
            current[b] = MoveNearestEnd(second, corner, b);
            steps.Add(new { first = a, second = b });
        }
        var plan = new { pairs = steps, items = current.Select(c => new { elementId = c.Key, current = CurveData(original[c.Key], unit), requested = CurveData(c.Value, unit) }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            foreach (var change in current) { CheckDeadline(request); LocationOf(NeedElement(doc, change.Key)).Curve = change.Value; }
            return ResultElements(doc, current.Keys.Select(k => new ElementId(k)));
        });
    }

    /// <summary>Intersection in plan (XY) of the two infinite lines; Z is taken per element later.</summary>
    private static XYZ PlanIntersection(Line first, Line second, int a, int b)
    {
        var d1 = first.Direction; var d2 = second.Direction;
        double cross = d1.X * d2.Y - d1.Y * d2.X;
        double scale = Math.Sqrt(d1.X * d1.X + d1.Y * d1.Y) * Math.Sqrt(d2.X * d2.X + d2.Y * d2.Y);
        if (scale < 1e-9 || Math.Abs(cross) / scale < 1e-6) throw new ToolException("PARALLEL_ELEMENTS", "Los elementos " + a + " y " + b + " son paralelos (o verticales) en planta.");
        var p1 = first.GetEndPoint(0); var p2 = second.GetEndPoint(0);
        double t = ((p2.X - p1.X) * d2.Y - (p2.Y - p1.Y) * d2.X) / cross;
        return new XYZ(p1.X + t * d1.X, p1.Y + t * d1.Y, 0);
    }

    private static Line MoveNearestEnd(Line line, XYZ corner, int id)
    {
        var p0 = line.GetEndPoint(0); var p1 = line.GetEndPoint(1);
        XYZ At(XYZ end) => new XYZ(corner.X, corner.Y, end.Z);
        var target0 = At(p0); var target1 = At(p1);
        bool moveStart = target0.DistanceTo(p0) <= target1.DistanceTo(p1);
        var result = moveStart ? (p1.DistanceTo(target0) < MinSegmentLength ? null : Line.CreateBound(target0, p1))
                               : (p0.DistanceTo(target1) < MinSegmentLength ? null : Line.CreateBound(p0, target1));
        return result ?? throw new ToolException("INVALID_RESULT", "El elemento " + id + " quedaria con longitud cero.");
    }
}
