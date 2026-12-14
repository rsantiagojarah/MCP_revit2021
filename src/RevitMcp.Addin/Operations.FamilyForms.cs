using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Curved family forms: revolution, blend and sweep, plus the curved profile of create_family_extrusion.
// Server counterpart: ToolCatalog.FamilyForms.cs. Segments use Operations.Curves.cs ({start,end,mid?}).
internal sealed partial class RevitOperations
{
    private bool TryFamilyForms(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string op = request.Operation;
        if (op != "create_family_revolution" && op != "create_family_blend" && op != "create_family_sweep") return false;
        if (!doc.IsFamilyDocument) throw new ToolException("FAMILY_DOCUMENT_REQUIRED", "La herramienta requiere un documento de familia RFA.");
        var material = args.ContainsKey("materialId") ? Need<Material>(doc, args.Integer("materialId")) : null;
        bool solid = args.Boolean("isSolid", true);
        var unit = CoordinateUnit(args);
        if (op == "create_family_revolution") result = Revolution(app, doc, args, request, solid, material, unit);
        else if (op == "create_family_blend") result = Blend(app, doc, args, request, solid, material, unit);
        else result = Sweep(app, doc, args, request, solid, material, unit);
        return true;
    }

    /// <summary>
    /// Profile and sketch plane of create_family_extrusion: exactly one of points (straight polygon) or boundary
    /// (lines and arcs), drawn as (u,v,0). plane XY (default) puts it at Z=offset and extrudes up; XZ maps it to
    /// (x=u, y=offset, z=v) and extrudes along +Y; YZ maps it to (x=offset, y=u, z=v) and extrudes along +X.
    /// </summary>
    private static (CurveArray profile, Plane plane) FamilyExtrusionProfile(Dictionary<string, object> args, double offset)
    {
        bool hasPoints = args.ContainsKey("points"), hasBoundary = args.ContainsKey("boundary");
        if (hasPoints == hasBoundary) throw new ToolException("INVALID_ARGUMENT", "Indica points (poligono) o boundary (tramos con arcos), no ambos ni ninguno.");
        string planeName = args.ContainsKey("plane") ? args.Text("plane") : "XY";
        if (hasPoints) foreach (object point in args.Array("points")) if (Math.Abs(RawVector(point).Z) > 1e-8) throw new ToolException("INVALID_PROFILE", "El perfil usa (u,v) con tercera coordenada 0; usa offset para desplazarlo.");
        bool flat = planeName == "XY";
        var curves = hasBoundary ? ToCurveArray(ClosedBoundary(args, "boundary", flat ? offset : 0)) : Profile(args, flat ? offset : 0);
        if (flat) return (curves, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, offset)));
        var (map, normal) = PlaneMap(planeName, offset);
        return (Mapped(curves.Cast<Curve>(), map), Plane.CreateByNormalAndOrigin(normal, map.Origin));
    }

    /// <summary>
    /// Maps a (u,v,0) sketch onto a model plane: XY (x=u, y=v, z=offset), XZ (x=u, y=offset, z=v) or
    /// YZ (x=offset, y=u, z=v). The normal (+Z, +Y, +X) is the direction of depth and height.
    /// </summary>
    private static (Transform map, XYZ normal) PlaneMap(string planeName, double offset)
    {
        var map = Transform.Identity;
        if (planeName == "XY") { map.Origin = new XYZ(0, 0, offset); return (map, XYZ.BasisZ); }
        if (planeName == "XZ") { map.BasisX = XYZ.BasisX; map.BasisY = XYZ.BasisZ; map.BasisZ = XYZ.BasisY.Negate(); map.Origin = new XYZ(0, offset, 0); return (map, XYZ.BasisY); }
        if (planeName == "YZ") { map.BasisX = XYZ.BasisY; map.BasisY = XYZ.BasisZ; map.BasisZ = XYZ.BasisX; map.Origin = new XYZ(offset, 0, 0); return (map, XYZ.BasisX); }
        throw new ToolException("INVALID_ARGUMENT", "plane debe ser XY, XZ o YZ.");
    }

    /// <summary>Closed (u,v,0) loop turned counter-clockwise, so its normal is +Z before it is mapped.</summary>
    private static List<Curve> CounterClockwise(List<Curve> loop)
    {
        var points = loop.SelectMany(SamplePoints).ToList();
        double area = 0;
        for (int i = 0; i < points.Count; i++) { var a = points[i]; var b = points[(i + 1) % points.Count]; area += a.X * b.Y - b.X * a.Y; }
        if (area >= 0) return loop;
        return Enumerable.Reverse(loop).Select(c => c.CreateReversed()).ToList();
    }

    private static CurveArray Mapped(IEnumerable<Curve> curves, Transform map)
    {
        var mapped = new CurveArray();
        foreach (var curve in curves) mapped.Append(curve.CreateTransformed(map));
        return mapped;
    }

    private object FormResult(Document doc, GenericForm form, Material? material)
    {
        if (material != null) form.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM)?.Set(material.Id);
        doc.Regenerate();
        var box = form.get_BoundingBox(null);
        var unit = UnitTypeId.Meters;
        return new { element = ElementInfo(form), isSolid = form.IsSolid,
            boundingBox = box == null ? null : new { min = Coordinates(box.Min, unit), max = Coordinates(box.Max, unit), unit = "meters" } };
    }

    // Profile closed in a plane that contains the axis; the form turns the profile about the axis.
    private object Revolution(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, bool solid, Material? material, ForgeTypeId unit)
    {
        var profile = ClosedBoundary(args, "profile");
        var axisStart = PointArg(args, "axisStart"); var axisEnd = PointArg(args, "axisEnd");
        if (axisStart.DistanceTo(axisEnd) < app.Application.ShortCurveTolerance) throw new ToolException("INVALID_AXIS", "El eje es demasiado corto.");
        var axis = Line.CreateBound(axisStart, axisEnd);
        var direction = axis.Direction;
        var off = profile.SelectMany(SamplePoints).Select(p => p - axisStart).FirstOrDefault(v => v.CrossProduct(direction).GetLength() > 1e-6)
            ?? throw new ToolException("INVALID_PROFILE", "El perfil esta sobre el eje; debe separarse de el.");
        var normal = direction.CrossProduct(off).Normalize();
        var plane = Plane.CreateByNormalAndOrigin(normal, axisStart);
        foreach (var point in profile.SelectMany(SamplePoints))
            if (Math.Abs(normal.DotProduct(point - axisStart)) > 1e-6) throw new ToolException("NOT_COPLANAR", "El perfil y el eje deben estar en el mismo plano.");
        double start = NumberArg(args, "startAngle", 0) * Math.PI / 180, end = NumberArg(args, "endAngle", 360) * Math.PI / 180;
        if (end - start <= 1e-6 || end - start > 2 * Math.PI + 1e-9) throw new ToolException("INVALID_ANGLE", "Se requiere 0 < endAngle - startAngle <= 360.");
        var plan = new { profile = profile.Select(c => CurveData(c, unit)).ToArray(), axis = CurveData(axis, unit), startAngle = NumberArg(args, "startAngle", 0), endAngle = NumberArg(args, "endAngle", 360), isSolid = solid };
        return Transactional(doc, args, request, plan, () => {
            var loops = new CurveArrArray(); loops.Append(ToCurveArray(profile));
            var form = doc.FamilyCreate.NewRevolution(solid, loops, SketchPlane.Create(doc, plane), axis, start, end);
            return FormResult(doc, form, material);
        });
    }

    // Bottom section at offset, top section at offset + height; both drawn in XY, Z of input ignored.
    private object Blend(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, bool solid, Material? material, ForgeTypeId unit)
    {
        double offset = LengthArg(args, "offset"), height = LengthArg(args, "height");
        if (height <= app.Application.ShortCurveTolerance) throw new ToolException("INVALID_DEPTH", "La altura del fundido es demasiado pequena.");
        string planeName = args.ContainsKey("plane") ? args.Text("plane") : "XY";
        var (bottomMap, normal) = PlaneMap(planeName, offset);
        var (topMap, _) = PlaneMap(planeName, offset + height);
        // Revit grows a blend along the base loop's own normal: a clockwise section would build it backwards.
        var bottom = Mapped(CounterClockwise(ClosedBoundary(args, "bottom", 0)), bottomMap);
        var top = Mapped(CounterClockwise(ClosedBoundary(args, "top", 0)), topMap);
        var plan = new { plane = planeName, bottom = bottom.Cast<Curve>().Select(c => CurveData(c, unit)).ToArray(), top = top.Cast<Curve>().Select(c => CurveData(c, unit)).ToArray(), offset = args.ContainsKey("offset") ? args["offset"] : 0, height = args["height"], isSolid = solid };
        return Transactional(doc, args, request, plan, () => {
            var sketch = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(normal, bottomMap.Origin));
            var form = doc.FamilyCreate.NewBlend(solid, top, bottom, sketch);
            return FormResult(doc, form, material);
        });
    }

    // Planar path in model coordinates; closed profile drawn in its own XY plane (Revit places it on the path).
    private object Sweep(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, bool solid, Material? material, ForgeTypeId unit)
    {
        var path = CurveSegments(args, "path", 100);
        for (int i = 0; i + 1 < path.Count; i++)
            if (!path[i].GetEndPoint(1).IsAlmostEqualTo(path[i + 1].GetEndPoint(0), 1e-6)) throw new ToolException("OPEN_PATH", "El tramo " + i + " del camino no termina donde empieza el siguiente.");
        var profile = ClosedBoundary(args, "profile");
        if (profile.SelectMany(SamplePoints).Any(p => Math.Abs(p.Z) > 1e-8)) throw new ToolException("INVALID_PROFILE", "El perfil se dibuja en XY con Z=0; Revit lo coloca sobre el camino.");
        int index = args.Bounded("profileLocationIndex", 0, 0, path.Count - 1);
        var plan = new { path = path.Select(c => CurveData(c, unit)).ToArray(), profile = profile.Select(c => CurveData(c, unit)).ToArray(), profileLocationIndex = index, isSolid = solid };
        return Transactional(doc, args, request, plan, () => {
            var loops = new CurveArrArray(); loops.Append(ToCurveArray(profile));
            var sweepProfile = app.Application.Create.NewCurveLoopsProfile(loops);
            // The 2021 API documents pathPlane as optional but throws on null: derive it from the path.
            var form = doc.FamilyCreate.NewSweep(solid, ToCurveArray(path), SketchPlane.Create(doc, PathPlane(path)), sweepProfile, index, ProfilePlaneLocation.Start);
            return FormResult(doc, form, material);
        });
    }

    /// <summary>Plane that contains a planar sweep path; rejects non-planar paths.</summary>
    private static Plane PathPlane(List<Curve> path)
    {
        var points = path.SelectMany(SamplePoints).ToList();
        var origin = points[0];
        XYZ? normal = path.OfType<Arc>().Select(a => a.Normal).FirstOrDefault();
        if (normal == null)
        {
            var directions = points.Skip(1).Select(p => p - origin).Where(v => v.GetLength() > 1e-6).ToList();
            var first = directions.First();
            normal = directions.Select(d => first.CrossProduct(d)).FirstOrDefault(n => n.GetLength() > 1e-6);
            // A straight path lies in many planes: take one that contains it.
            normal ??= first.CrossProduct(Math.Abs(first.Normalize().Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX);
        }
        normal = normal.Normalize();
        if (points.Any(p => Math.Abs(normal.DotProduct(p - origin)) > 1e-6)) throw new ToolException("NOT_PLANAR", "El camino del barrido debe estar en un solo plano.");
        return Plane.CreateByNormalAndOrigin(normal, origin);
    }

    private static IEnumerable<XYZ> SamplePoints(Curve curve)
    {
        yield return curve.GetEndPoint(0);
        yield return curve.Evaluate(0.5, true);
        yield return curve.GetEndPoint(1);
    }
}
