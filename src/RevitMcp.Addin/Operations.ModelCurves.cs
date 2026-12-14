using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Curve-aware helpers for floors, roofs, model lines and detail lines (feature F1).
internal sealed partial class RevitOperations
{
    /// <summary>Floor or roof outline from exactly one of points (polygon) or boundary (lines and arcs).</summary>
    private static CurveArray FloorRoofProfile(Dictionary<string, object> args, double z, out List<Curve> curves)
    {
        bool hasPoints = args.ContainsKey("points") && args["points"] != null, hasBoundary = args.ContainsKey("boundary") && args["boundary"] != null;
        if (hasPoints == hasBoundary) throw new ToolException("INVALID_ARGUMENT", "Indica exactamente uno de points o boundary.");
        var array = hasPoints ? Profile(args, z) : ToCurveArray(ClosedBoundary(args, "boundary", z));
        curves = array.Cast<Curve>().ToList();
        return array;
    }

    /// <summary>Sketch plane that contains the curve: the arc plane, or any plane through a line.</summary>
    private static Plane SketchPlaneFor(Curve curve)
    {
        if (curve is Arc arc) return Plane.CreateByNormalAndOrigin(arc.Normal, arc.Center);
        var direction = (curve.GetEndPoint(1) - curve.GetEndPoint(0)).Normalize();
        var normal = direction.CrossProduct(Math.Abs(direction.Z) < .9 ? XYZ.BasisZ : XYZ.BasisX).Normalize();
        return Plane.CreateByNormalAndOrigin(normal, curve.GetEndPoint(0));
    }

    /// <summary>Detail curves must be parallel to the view plane (Revit checks the exact offset).</summary>
    private static void RequireInViewPlane(View view, Curve curve)
    {
        var normal = view.ViewDirection;
        var a = curve.GetEndPoint(0); var b = curve.GetEndPoint(1); var m = curve.Evaluate(0.5, true);
        if (Math.Abs((b - a).DotProduct(normal)) > 1e-6 || Math.Abs((m - a).DotProduct(normal)) > 1e-6)
            throw new ToolException("CURVE_NOT_IN_VIEW_PLANE", "Las curvas de detalle deben estar en un plano paralelo al de la vista.");
    }
}
