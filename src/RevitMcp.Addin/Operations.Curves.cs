using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Shared curve input for every modeling feature. Server counterpart: CurveSegmentsSchema in
// ToolCatalog.Shared.cs. A segment is {start, end, mid?}: with mid it is the arc through the three
// points, without it a straight line. Coordinates are in the request "unit".
internal sealed partial class RevitOperations
{
    private const double MinSegmentLength = 0.003; // feet, same floor as Lines().

    private static Curve SegmentCurve(object raw, ForgeTypeId unit)
    {
        var segment = raw as Dictionary<string, object> ?? throw new ToolException("INVALID_SEGMENT", "Cada segmento requiere start y end.");
        if (!segment.ContainsKey("start") || !segment.ContainsKey("end")) throw new ToolException("INVALID_SEGMENT", "Cada segmento requiere start y end.");
        var start = ModelPoint(segment["start"], unit);
        var end = ModelPoint(segment["end"], unit);
        if (start.DistanceTo(end) < MinSegmentLength) throw new ToolException("INVALID_SEGMENT", "El segmento es demasiado corto.");
        if (!segment.TryGetValue("mid", out var rawMid) || rawMid == null) return Line.CreateBound(start, end);
        var mid = ModelPoint(rawMid, unit);
        if (mid.DistanceTo(start) < MinSegmentLength || mid.DistanceTo(end) < MinSegmentLength)
            throw new ToolException("INVALID_ARC", "mid debe ser distinto de start y end.");
        var chord = (end - start).Normalize();
        if ((mid - start).CrossProduct(chord).GetLength() < MinSegmentLength)
            throw new ToolException("INVALID_ARC", "start, mid y end estan alineados; omite mid para un tramo recto.");
        try { return Arc.Create(start, end, mid); }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex) { throw new ToolException("INVALID_ARC", "Revit rechazo el arco: " + ex.Message); }
    }

    /// <summary>Open list of straight or arc segments, 1..max.</summary>
    private static List<Curve> CurveSegments(Dictionary<string, object> args, string key = "segments", int max = 100)
    {
        var unit = CoordinateUnit(args);
        var raw = args.Array(key);
        if (raw.Length == 0 || raw.Length > max) throw new ToolException("INVALID_ARGUMENT", "De 1 a " + max + " segmentos en " + key + ".");
        return raw.Select(item => SegmentCurve(item, unit)).ToList();
    }

    /// <summary>
    /// Closed boundary made of chained segments (each end equals the next start, the last end
    /// equals the first start). With elevation, every curve is moved to that Z.
    /// </summary>
    private static List<Curve> ClosedBoundary(Dictionary<string, object> args, string key, double? elevation = null, int max = 200)
    {
        var curves = CurveSegments(args, key, max);
        if (elevation.HasValue) curves = curves.Select(c => AtElevation(c, elevation.Value)).ToList();
        if (curves.Count < 2) throw new ToolException("INVALID_PROFILE", "El contorno cerrado requiere al menos dos tramos.");
        for (int i = 0; i < curves.Count; i++)
        {
            var next = curves[(i + 1) % curves.Count];
            if (!curves[i].GetEndPoint(1).IsAlmostEqualTo(next.GetEndPoint(0), 1e-6))
                throw new ToolException("OPEN_PROFILE", "El tramo " + i + " no termina donde empieza el siguiente; el contorno debe ser cerrado y encadenado.");
        }
        return curves;
    }

    private static CurveArray ToCurveArray(IEnumerable<Curve> curves)
    {
        var array = new CurveArray();
        foreach (var curve in curves) array.Append(curve);
        return array;
    }

    private static CurveLoop ToCurveLoop(IEnumerable<Curve> curves)
    {
        try { return CurveLoop.Create(curves.ToList()); }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex) { throw new ToolException("INVALID_PROFILE", "Contorno no valido: " + ex.Message); }
    }

    /// <summary>Same curve moved vertically so both ends (and an arc's middle) sit at z.</summary>
    private static Curve AtElevation(Curve curve, double z)
    {
        XYZ Flat(XYZ p) => new XYZ(p.X, p.Y, z);
        if (curve is Line) return Line.CreateBound(Flat(curve.GetEndPoint(0)), Flat(curve.GetEndPoint(1)));
        if (curve is Arc) return Arc.Create(Flat(curve.GetEndPoint(0)), Flat(curve.GetEndPoint(1)), Flat(curve.Evaluate(0.5, true)));
        throw new ToolException("UNSUPPORTED_CURVE", "Solo se admiten lineas y arcos.");
    }

    private static bool IsHorizontal(Curve curve) =>
        Math.Abs(curve.GetEndPoint(0).Z - curve.GetEndPoint(1).Z) < 1e-8 && Math.Abs(curve.Evaluate(0.5, true).Z - curve.GetEndPoint(0).Z) < 1e-8;

    /// <summary>Name of a coordinate unit as accepted in requests.</summary>
    private static string UnitName(ForgeTypeId unit) => unit == UnitTypeId.Millimeters ? "millimeters" : unit == UnitTypeId.Feet ? "feet" : "meters";

    /// <summary>Serializable description of a line or arc in the request unit.</summary>
    private static object CurveData(Curve curve, ForgeTypeId unit) => new {
        kind = curve is Arc ? "arc" : curve is Line ? "line" : curve.GetType().Name,
        start = Coordinates(curve.GetEndPoint(0), unit), end = Coordinates(curve.GetEndPoint(1), unit),
        mid = curve is Arc ? Coordinates(curve.Evaluate(0.5, true), unit) : null,
        length = UnitUtils.ConvertFromInternalUnits(curve.Length, unit) };
}
