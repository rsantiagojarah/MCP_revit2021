using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private bool TryModel(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "create_levels")
        {
            var levels = args.Array("levels").Cast<Dictionary<string, object>>().Select(item => new {
                Name = item.Text("name"), Elevation = UnitUtils.ConvertToInternalUnits(NumberArg(item, "elevation"), CoordinateUnit(args)) }).ToList();
            if (levels.Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != levels.Count) throw new ToolException("DUPLICATE_NAME", "Nombre de nivel repetido.");
            foreach (var level in levels) if (!XYZ.IsWithinLengthLimits(new XYZ(0, 0, level.Elevation))) throw new ToolException("INVALID_POINT", "Cota fuera de los limites de Revit.");
            result = Transactional(doc, args, request, new { levels = args["levels"], unit = args.Text("unit", "meters") }, () => {
                var ids = new List<ElementId>();
                foreach (var item in levels) { CheckDeadline(request); var level = Level.Create(doc, item.Elevation); level.Name = item.Name; ids.Add(level.Id); }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_grids")
        {
            var curves = Lines(args);
            if (curves.Any(c => Math.Abs(c.GetEndPoint(0).Z - c.GetEndPoint(1).Z) > 1e-8)) throw new ToolException("INVALID_SEGMENT", "Los ejes deben ser horizontales.");
            var names = args.ContainsKey("names") ? args.Array("names").Cast<string>().ToList() : null;
            if (names != null && names.Count != curves.Count) throw new ToolException("INVALID_ARGUMENT", "names y segments deben tener la misma cantidad.");
            result = Transactional(doc, args, request, new { count = curves.Count, names }, () => {
                var ids = new List<ElementId>();
                for (int i = 0; i < curves.Count; i++) { CheckDeadline(request); var grid = Grid.Create(doc, curves[i]); if (names != null) grid.Name = names[i]; ids.Add(grid.Id); }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_walls")
        {
            var curves = Lines(args);
            var level = Need<Level>(doc, args.Integer("levelId"));
            var type = Need<WallType>(doc, args.Integer("wallTypeId"));
            if (type.Kind != WallKind.Basic) throw new ToolException("UNSUPPORTED_WALL_TYPE", "Usa un tipo de muro basico.");
            double height = LengthArg(args, "height"), offset = LengthArg(args, "baseOffset");
            if (height <= app.Application.ShortCurveTolerance || height > 30000) throw new ToolException("INVALID_DIMENSIONS", "Altura de muro no valida.");
            if (curves.Any(c => Math.Abs(c.GetEndPoint(0).Z - c.GetEndPoint(1).Z) > 1e-8)) throw new ToolException("INVALID_SEGMENT", "Los muros requieren segmentos horizontales.");
            result = Transactional(doc, args, request, new { count = curves.Count, levelId = level.Id.IntegerValue, wallTypeId = type.Id.IntegerValue, height = args["height"], unit = args.Text("unit", "meters") }, () => {
                var ids = new List<ElementId>();
                foreach (var curve in curves)
                {
                    CheckDeadline(request);
                    var start = curve.GetEndPoint(0); var end = curve.GetEndPoint(1);
                    var baseline = Line.CreateBound(new XYZ(start.X, start.Y, level.Elevation), new XYZ(end.X, end.Y, level.Elevation));
                    ids.Add(Wall.Create(doc, baseline, type.Id, level.Id, height, offset, false, args.Boolean("structural")).Id);
                }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_floor" || name == "create_roof")
        {
            var level = Need<Level>(doc, args.Integer("levelId"));
            double offset = LengthArg(args, "offset");
            var profile = Profile(args, level.Elevation + offset);
            var type = Need<ElementType>(doc, args.Integer("typeId"));
            if (name == "create_floor" && !(type is FloorType) || name == "create_roof" && !(type is RoofType))
                throw new ToolException("INCOMPATIBLE_TYPE", "Tipo incorrecto para suelo o cubierta.");
            double slope = NumberArg(args, "slopeDegrees");
            result = Transactional(doc, args, request, new { levelId = level.Id.IntegerValue, typeId = type.Id.IntegerValue, vertices = profile.Size, slopeDegrees = slope }, () => {
                if (name == "create_floor")
                {
                    var floor = doc.Create.NewFloor(profile, (FloorType)type, level, false);
                    floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(offset);
                    return ElementInfo(floor);
                }
                var mapping = new ModelCurveArray();
                var roof = doc.Create.NewFootPrintRoof(profile, level, (RoofType)type, out mapping);
                roof.get_Parameter(BuiltInParameter.ROOF_LEVEL_OFFSET_PARAM).Set(offset);
                foreach (ModelCurve curve in mapping) { roof.set_DefinesSlope(curve, slope > 0); if (slope > 0) roof.set_SlopeAngle(curve, slope * Math.PI / 180); }
                return ElementInfo(roof);
            }); return true;
        }
        if (name == "create_wall_foundations")
        {
            var ids = IdList(doc, args); var type = Need<WallFoundationType>(doc, args.Integer("typeId"));
            foreach (var id in ids) Need<Wall>(doc, id.IntegerValue);
            result = Transactional(doc, args, request, new { wallIds = ids.Select(id => id.IntegerValue).ToArray(), typeId = type.Id.IntegerValue }, () => {
                var created = new List<ElementId>();
                foreach (var id in ids) { CheckDeadline(request); created.Add(WallFoundation.Create(doc, type.Id, id).Id); }
                return ResultElements(doc, created);
            }); return true;
        }
        if (name == "create_family_instances" || name == "create_beams")
        {
            var symbol = Need<FamilySymbol>(doc, args.Integer("symbolId"));
            var level = Need<Level>(doc, args.Integer("levelId"));
            var host = args.ContainsKey("hostId") ? NeedElement(doc, args.Integer("hostId")) : null;
            var points = name == "create_family_instances" ? args.Array("points").Select(p => ModelPoint(p, CoordinateUnit(args))).ToList() : new List<XYZ>();
            var curves = name == "create_beams" ? Lines(args) : new List<Line>();
            var structuralType = EnumArg<StructuralType>(args.Text("structuralType", name == "create_beams" ? "Beam" : "NonStructural"));
            result = Transactional(doc, args, request, new { symbolId = symbol.Id.IntegerValue, levelId = level.Id.IntegerValue, hostId = host?.Id.IntegerValue, count = points.Count + curves.Count }, () => {
                if (!symbol.IsActive) { symbol.Activate(); doc.Regenerate(); }
                var ids = new List<ElementId>();
                foreach (var point in points)
                {
                    CheckDeadline(request);
                    ids.Add((host == null ? doc.Create.NewFamilyInstance(point, symbol, level, structuralType) : doc.Create.NewFamilyInstance(point, symbol, host, level, structuralType)).Id);
                }
                foreach (var curve in curves) { CheckDeadline(request); ids.Add(doc.Create.NewFamilyInstance(curve, symbol, level, structuralType).Id); }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_wall_opening")
        {
            var wall = Need<Wall>(doc, args.Integer("wallId"));
            var a = PointArg(args, "corner1"); var b = PointArg(args, "corner2");
            if (a.DistanceTo(b) < app.Application.ShortCurveTolerance) throw new ToolException("INVALID_POINT", "Las esquinas no pueden coincidir.");
            result = Transactional(doc, args, request, new { wallId = wall.Id.IntegerValue, corner1 = args["corner1"], corner2 = args["corner2"] }, () => ElementInfo(doc.Create.NewOpening(wall, a, b)));
            return true;
        }
        if (name == "create_model_lines" || name == "create_detail_lines")
        {
            var lines = Lines(args);
            var view = name == "create_detail_lines" ? Need<View>(doc, args.Integer("viewId")) : null;
            result = Transactional(doc, args, request, new { count = lines.Count, viewId = view?.Id.IntegerValue }, () => {
                var ids = new List<ElementId>();
                foreach (var line in lines)
                {
                    CheckDeadline(request);
                    if (view != null) ids.Add(doc.Create.NewDetailCurve(view, line).Id);
                    else
                    {
                        var normal = line.Direction.CrossProduct(Math.Abs(line.Direction.Z) < .9 ? XYZ.BasisZ : XYZ.BasisX).Normalize();
                        var sketch = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(normal, line.GetEndPoint(0)));
                        ids.Add(doc.Create.NewModelCurve(line, sketch).Id);
                    }
                }
                return ResultElements(doc, ids);
            }); return true;
        }
        return false;
    }
}
