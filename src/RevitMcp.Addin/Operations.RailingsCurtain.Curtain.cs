using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Feature F5, curtain wall half. U/V of the Revit API is NOT assumed to be horizontal/vertical:
// every grid line is classified from its real geometry (FullCurve), and AddGridLine verifies the
// direction it got and flips isUGridLine once if it came out the other way.
internal sealed partial class RevitOperations
{
    private static Wall CurtainWallArg(Document doc, Dictionary<string, object> args, out CurtainGrid grid, out Curve axis, out double baseZ, out double height)
    {
        var wall = Need<Wall>(doc, args.Integer("wallId"));
        grid = wall.CurtainGrid ?? throw new ToolException("NOT_CURTAIN_WALL", "El muro " + wall.Id.IntegerValue + " no es un muro cortina.");
        axis = (wall.Location as LocationCurve)?.Curve ?? throw new ToolException("INVALID_ELEMENT_CLASS", "El muro no tiene curva de ubicacion.");
        var level = doc.GetElement(wall.LevelId) as Level;
        double offset = wall.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.AsDouble() ?? 0;
        height = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM)?.AsDouble() ?? 0;
        var box = wall.get_BoundingBox(null);
        baseZ = level != null ? level.Elevation + offset : box?.Min.Z ?? 0;
        if (height <= 1e-6 && box != null) height = box.Max.Z - baseZ;
        if (height <= 1e-6) throw new ToolException("INVALID_DIMENSIONS", "No se pudo determinar la altura del muro.");
        return wall;
    }

    private static bool LineIsHorizontal(CurtainGridLine line) => IsHorizontal(line.FullCurve);

    private object CreateCurtainWalls(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var curves = CurveSegments(args);
        var level = Need<Level>(doc, args.Integer("levelId"));
        var type = Need<WallType>(doc, args.Integer("wallTypeId"));
        if (type.Kind != WallKind.Curtain) throw new ToolException("UNSUPPORTED_WALL_TYPE", "wallTypeId debe ser un tipo de muro cortina; para muros basicos usa create_walls.");
        double height = LengthArg(args, "height"), offset = LengthArg(args, "baseOffset");
        if (height <= app.Application.ShortCurveTolerance || height > 30000) throw new ToolException("INVALID_DIMENSIONS", "Altura de muro no valida.");
        if (curves.Any(c => !IsHorizontal(c))) throw new ToolException("INVALID_SEGMENT", "Los muros cortina requieren segmentos horizontales.");
        return Transactional(doc, args, request, new { count = curves.Count, levelId = level.Id.IntegerValue, wallTypeId = type.Id.IntegerValue, height = args["height"], unit = args.Text("unit", "meters") }, () => {
            var ids = new List<ElementId>();
            foreach (var curve in curves)
            {
                CheckDeadline(request);
                ids.Add(Wall.Create(doc, AtElevation(curve, level.Elevation), type.Id, level.Id, height, offset, false, false).Id);
            }
            return ResultElements(doc, ids);
        });
    }

    private object GetCurtainGrid(Document doc, Dictionary<string, object> args)
    {
        CheckRevision(doc, args);
        var unit = CoordinateUnit(args);
        var wall = CurtainWallArg(doc, args, out var grid, out var axis, out var baseZ, out var height);
        object Describe(ElementId id, bool isU)
        {
            var line = doc.GetElement(id) as CurtainGridLine;
            if (line == null) return new { gridLineId = id.IntegerValue, isU };
            var curve = line.FullCurve;
            bool horizontal = IsHorizontal(curve);
            double position;
            if (horizontal) position = curve.GetEndPoint(0).Z - baseZ;
            else
            {
                var projected = axis.Project(curve.Evaluate(0.5, true));
                position = projected == null ? double.NaN : axis.ComputeNormalizedParameter(projected.Parameter) * axis.Length;
            }
            return new { gridLineId = id.IntegerValue, isU, orientation = horizontal ? "horizontal" : "vertical",
                position = double.IsNaN(position) ? (double?)null : UnitUtils.ConvertFromInternalUnits(position, unit),
                positionMeaning = horizontal ? "altura sobre la base del muro" : "distancia a lo largo del muro desde su inicio",
                segments = line.ExistingSegmentCurves.Size, skippedSegments = line.SkippedSegmentCurves.Size, curve = CurveData(curve, unit) };
        }
        return new { wallId = wall.Id.IntegerValue, unit = args.Text("unit", "meters"), wallLength = UnitUtils.ConvertFromInternalUnits(axis.Length, unit),
            wallHeight = UnitUtils.ConvertFromInternalUnits(height, unit),
            uGridLines = grid.GetUGridLineIds().Select(id => Describe(id, true)).ToArray(),
            vGridLines = grid.GetVGridLineIds().Select(id => Describe(id, false)).ToArray(),
            panelCount = grid.NumPanels, panelIds = grid.GetPanelIds().Select(i => i.IntegerValue).ToArray(),
            mullionIds = grid.GetMullionIds().Select(i => i.IntegerValue).ToArray() };
    }

    private object AddCurtainGridLines(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var unit = CoordinateUnit(args);
        CurtainWallArg(doc, args, out var grid, out var axis, out var baseZ, out var height);
        List<double> Offsets(string key, double limit)
        {
            if (!args.ContainsKey(key)) return new List<double>();
            var values = args.Array(key).Select(v => UnitUtils.ConvertToInternalUnits(Numeric(v), unit)).ToList();
            if (values.Count > 50) throw new ToolException("INVALID_ARGUMENT", "Maximo 50 valores en " + key + ".");
            foreach (var value in values)
                if (value <= 1e-6 || value >= limit - 1e-6) throw new ToolException("OFFSET_OUT_OF_RANGE", key + ": " + UnitUtils.ConvertFromInternalUnits(value, unit) + " queda fuera del muro (debe estar entre 0 y " + UnitUtils.ConvertFromInternalUnits(limit, unit) + " exclusivos).");
            return values;
        }
        var horizontal = Offsets("horizontalOffsets", height);
        var vertical = Offsets("verticalOffsets", axis.Length);
        if (horizontal.Count + vertical.Count == 0) throw new ToolException("INVALID_ARGUMENT", "Indica horizontalOffsets, verticalOffsets o ambos.");
        return Transactional(doc, args, request, new { horizontal = horizontal.Count, vertical = vertical.Count, unit = args.Text("unit", "meters") }, () => {
            var learned = new Dictionary<bool, bool>(); // wantHorizontal -> isUGridLine that produced it
            var ids = new List<ElementId>();
            var middle = axis.Evaluate(0.5, true);
            foreach (var h in horizontal) ids.Add(AddOrientedGridLine(doc, grid, true, new XYZ(middle.X, middle.Y, baseZ + h), learned, request));
            foreach (var d in vertical)
            {
                var point = axis.Evaluate(d / axis.Length, true);
                ids.Add(AddOrientedGridLine(doc, grid, false, new XYZ(point.X, point.Y, baseZ + height / 2), learned, request));
            }
            doc.Regenerate();
            return new { gridLineIds = ids.Select(i => i.IntegerValue).ToArray(), uGridLineIds = grid.GetUGridLineIds().Select(i => i.IntegerValue).ToArray(),
                vGridLineIds = grid.GetVGridLineIds().Select(i => i.IntegerValue).ToArray() };
        });
    }

    private static ElementId AddOrientedGridLine(Document doc, CurtainGrid grid, bool wantHorizontal, XYZ point, Dictionary<bool, bool> learned, BridgeRequest request)
    {
        CheckDeadline(request);
        bool isU = learned.TryGetValue(wantHorizontal, out var known) ? known : !wantHorizontal;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            CurtainGridLine? line;
            try { line = grid.AddGridLine(isU, point, false); }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex) { throw new ToolException("GRID_LINE_FAILED", "Posicion fuera de rango para la rejilla: " + ex.Message); }
            if (line == null) throw new ToolException("GRID_LINE_FAILED", "Revit no creo la linea de rejilla (posible linea ya existente en esa posicion).");
            doc.Regenerate();
            if (LineIsHorizontal(line) == wantHorizontal) { learned[wantHorizontal] = isU; return line.Id; }
            doc.Delete(line.Id); // Wrong direction: undo this one and retry with the other U/V.
            isU = !isU;
        }
        throw new ToolException("GRID_LINE_FAILED", "No se pudo crear la linea de rejilla en la direccion pedida.");
    }

    private object AddMullions(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var wall = CurtainWallArg(doc, args, out var grid, out _, out _, out _);
        var type = Need<MullionType>(doc, args.Integer("mullionTypeId"));
        var own = grid.GetUGridLineIds().Concat(grid.GetVGridLineIds()).Select(i => i.IntegerValue).ToList();
        var ids = args.ContainsKey("gridLineIds") ? IdList(doc, args, "gridLineIds").Select(i => i.IntegerValue).ToList() : own;
        foreach (var id in ids) if (!own.Contains(id)) throw new ToolException("GRID_LINE_NOT_IN_WALL", "La linea " + id + " no pertenece al muro " + wall.Id.IntegerValue + ".");
        if (ids.Count == 0) throw new ToolException("NO_GRID_LINES", "El muro no tiene lineas de rejilla; usa add_curtain_grid_lines primero.");
        return Transactional(doc, args, request, new { wallId = wall.Id.IntegerValue, mullionTypeId = type.Id.IntegerValue, gridLines = ids.Count }, () => {
            var created = new List<ElementId>();
            foreach (var id in ids)
            {
                CheckDeadline(request);
                var line = (CurtainGridLine)doc.GetElement(new ElementId(id));
                foreach (Curve segment in line.ExistingSegmentCurves)
                {
                    try { foreach (Element mullion in line.AddMullions(segment, type, true)) created.Add(mullion.Id); }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException ex) { throw new ToolException("MULLION_FAILED", "Linea " + id + ": " + ex.Message); }
                }
            }
            return new { mullionIds = created.Select(i => i.IntegerValue).Distinct().ToArray(), count = created.Count };
        });
    }

    private object SetCurtainPanelType(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var wall = CurtainWallArg(doc, args, out var grid, out _, out _, out _);
        var type = Need<ElementType>(doc, args.Integer("panelTypeId"));
        var own = grid.GetPanelIds().Select(i => i.IntegerValue).ToList();
        var ids = args.ContainsKey("panelIds") ? IdList(doc, args, "panelIds").Select(i => i.IntegerValue).ToList() : own;
        foreach (var id in ids) if (!own.Contains(id)) throw new ToolException("PANEL_NOT_IN_WALL", "El panel " + id + " no pertenece al muro " + wall.Id.IntegerValue + ".");
        return Transactional(doc, args, request, new { wallId = wall.Id.IntegerValue, panelTypeId = type.Id.IntegerValue, panels = ids.Count }, () => {
            var changed = new List<int>();
            foreach (var id in ids)
            {
                CheckDeadline(request);
                var panel = doc.GetElement(new ElementId(id));
                if (panel == null) continue; // Replaced by an earlier change in this batch.
                try { changed.Add(grid.ChangePanelType(panel, type).Id.IntegerValue); }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex) { throw new ToolException("INCOMPATIBLE_TYPE", "Tipo no valido para el panel " + id + ": " + ex.Message); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex) { throw new ToolException("PANEL_CHANGE_FAILED", "Panel " + id + ": " + ex.Message); }
            }
            return new { panelIds = changed.ToArray(), count = changed.Count };
        });
    }
}
