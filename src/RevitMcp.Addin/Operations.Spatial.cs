using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private bool TrySpatial(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "create_rooms" || name == "create_spaces")
        {
            var level = Need<Level>(doc, args.Integer("levelId"));
            var points = args.Array("points").Select(p => ModelPoint(p, CoordinateUnit(args))).ToList();
            var names = args.ContainsKey("names") ? args.Array("names").Cast<string>().ToList() : null;
            var numbers = args.ContainsKey("numbers") ? args.Array("numbers").Cast<string>().ToList() : null;
            if (names != null && names.Count != points.Count || numbers != null && numbers.Count != points.Count) throw new ToolException("INVALID_ARGUMENT", "names y numbers deben coincidir con points.");
            result = Transactional(doc, args, request, new { levelId = level.Id.IntegerValue, count = points.Count, names, numbers }, () => {
                var ids = new List<ElementId>();
                for (int i = 0; i < points.Count; i++)
                {
                    CheckDeadline(request);
                    SpatialElement spatial = name == "create_rooms" ? (SpatialElement)doc.Create.NewRoom(level, new UV(points[i].X, points[i].Y)) : doc.Create.NewSpace(level, new UV(points[i].X, points[i].Y));
                    if (names != null) spatial.get_Parameter(BuiltInParameter.ROOM_NAME).Set(names[i]);
                    if (numbers != null)
                    {
                        if (spatial is Room room) room.Number = numbers[i];
                        else ((Space)spatial).Number = numbers[i];
                    }
                    ids.Add(spatial.Id);
                }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_room_tag" || name == "create_space_tag")
        {
            var view = Need<ViewPlan>(doc, args.Integer("viewId")); var point = PointArg(args, "point");
            var element = Need<SpatialElement>(doc, args.Integer("elementId"));
            if (name == "create_room_tag" && !(element is Room) || name == "create_space_tag" && !(element is Space)) throw new ToolException("INVALID_ELEMENT_CLASS", "La etiqueta no corresponde a la clase de elemento espacial.");
            var tagType = args.ContainsKey("tagTypeId") ? Need<FamilySymbol>(doc, args.Integer("tagTypeId")) : null;
            result = Transactional(doc, args, request, new { elementId = element.Id.IntegerValue, viewId = view.Id.IntegerValue }, () => {
                Element tag = element is Room room ? (Element)doc.Create.NewRoomTag(new LinkElementId(room.Id), new UV(point.X, point.Y), view.Id)
                    : doc.Create.NewSpaceTag((Space)element, new UV(point.X, point.Y), view);
                if (tagType != null) tag.ChangeTypeId(tagType.Id);
                return ElementInfo(tag);
            }); return true;
        }
        if (name == "create_group")
        {
            var ids = IdList(doc, args);
            result = Transactional(doc, args, request, new { elementIds = ids.Select(id => id.IntegerValue).ToArray(), name = args.Text("name") }, () => {
                var group = doc.Create.NewGroup(ids);
                if (args.ContainsKey("name")) group.GroupType.Name = args.Text("name");
                return new { elementId = group.Id.IntegerValue, typeId = group.GroupType.Id.IntegerValue, memberIds = group.GetMemberIds().Select(id => id.IntegerValue).ToArray() };
            }); return true;
        }
        if (name == "ungroup")
        {
            var group = Need<Group>(doc, args.Integer("groupId"));
            result = Transactional(doc, args, request, new { groupId = group.Id.IntegerValue, memberIds = group.GetMemberIds().Select(id => id.IntegerValue).ToArray() }, () => ResultElements(doc, group.UngroupMembers()));
            return true;
        }
        if (name == "create_material" || name == "configure_material")
        {
            var material = name == "configure_material" ? Need<Material>(doc, args.Integer("materialId")) : null;
            Color? color = null;
            if (args.ContainsKey("color")) { var rgb = args.Array("color"); color = new Color((byte)StrictInteger(rgb[0]), (byte)StrictInteger(rgb[1]), (byte)StrictInteger(rgb[2])); }
            result = Transactional(doc, args, request, args, () => {
                var target = material ?? (Material)doc.GetElement(Material.Create(doc, args.Text("name")));
                if (color != null) target.Color = color;
                if (args.ContainsKey("transparency")) target.Transparency = args.Integer("transparency");
                if (args.ContainsKey("materialClass")) target.MaterialClass = args.Text("materialClass");
                return ReadItem(doc, target);
            }); return true;
        }
        if (name != "create_straight_stairs") return false;
        var bottom = Need<Level>(doc, args.Integer("bottomLevelId")); var top = Need<Level>(doc, args.Integer("topLevelId"));
        if (top.Elevation <= bottom.Elevation) throw new ToolException("INVALID_LEVELS", "El nivel superior debe estar por encima del inferior.");
        var start = PointArg(args, "start"); var direction = VectorArg(args, "direction");
        if (direction.GetLength() < 1e-8 || Math.Abs(direction.Normalize().Z) > 1e-8) throw new ToolException("INVALID_DIRECTION", "La direccion de la escalera debe ser horizontal.");
        double width = LengthArg(args, "width");
        if (width <= app.Application.ShortCurveTolerance) throw new ToolException("INVALID_DIMENSIONS", "Ancho de escalera no valido.");
        ValidateMutation(doc, args, request);
        var plan = new { bottomLevelId = bottom.Id.IntegerValue, topLevelId = top.Id.IntegerValue, width = args["width"], unit = args.Text("unit", "meters") };
        if (args.Boolean("dryRun", true)) { result = Preview(doc, request, plan); return true; }
        ElementId stairsId;
        ElementId runId;
        using (var scope = new StairsEditScope(doc, "MCP: crear escalera recta"))
        {
            try
            {
                stairsId = scope.Start(bottom.Id, top.Id);
                using (var transaction = new Transaction(doc, "MCP: crear tramo"))
                {
                    transaction.Start();
                    var failures = new RollBackFailures();
                    transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                    var stairs = (Stairs)doc.GetElement(stairsId);
                    double length = stairs.ActualTreadDepth * Math.Max(1, stairs.DesiredRisersNumber - 1);
                    var origin = new XYZ(start.X, start.Y, bottom.Elevation);
                    var run = StairsRun.CreateStraightRun(doc, stairsId, Line.CreateBound(origin, origin + direction.Normalize() * length), StairsRunJustification.Center);
                    run.ActualRunWidth = width; runId = run.Id;
                    CheckDeadline(request);
                    if (transaction.Commit() != TransactionStatus.Committed) throw new ToolException("TRANSACTION_ROLLED_BACK", "No se pudo crear el tramo de escalera.");
                }
                CheckDeadline(request);
                scope.Commit(new RollBackFailures());
                if (doc.GetElement(stairsId) == null) throw new ToolException("TRANSACTION_ROLLED_BACK", "Revit revirtio la escalera.");
            }
            catch { try { scope.Cancel(); } catch (Exception) { } throw; }
        }
        result = new { dryRun = false, operationId = request.OperationId, documentId = request.DocumentId, revision = sessions.Get(doc).Revision,
            atomic = true, result = new { stairs = ElementInfo(doc.GetElement(stairsId)), runId = runId.IntegerValue } };
        return true;
    }
}
