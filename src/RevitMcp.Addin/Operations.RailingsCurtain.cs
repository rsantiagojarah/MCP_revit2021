using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// Feature F5 (railings and curtain walls): dispatcher and railings. Curtain tools live in
// Operations.RailingsCurtain.Curtain.cs. Server counterpart: ToolCatalog.RailingsCurtain.cs.
internal sealed partial class RevitOperations
{
    private bool TryRailingsCurtain(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        switch (request.Operation)
        {
            case "create_railings": result = CreateRailings(doc, args, request); return true;
            case "create_stair_railings": result = CreateStairRailings(doc, args, request); return true;
            case "create_curtain_walls": result = CreateCurtainWalls(app, doc, args, request); return true;
            case "get_curtain_grid": result = GetCurtainGrid(doc, args); return true;
            case "add_curtain_grid_lines": result = AddCurtainGridLines(doc, args, request); return true;
            case "add_mullions": result = AddMullions(doc, args, request); return true;
            case "set_curtain_panel_type": result = SetCurtainPanelType(doc, args, request); return true;
            default: return false;
        }
    }

    private object CreateRailings(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var raw = args.Array("railings");
        if (raw.Length == 0 || raw.Length > 50) throw new ToolException("INVALID_ARGUMENT", "De 1 a 50 barandillas por lote.");
        string unitName = args.Text("unit", "meters");
        var plans = new List<(CurveLoop Loop, Level Level, RailingType Type, double Offset)>();
        foreach (var item in raw)
        {
            var spec = item as Dictionary<string, object> ?? throw new ToolException("INVALID_ARGUMENT", "Cada barandilla debe ser un objeto.");
            var sub = new Dictionary<string, object>(spec) { ["unit"] = unitName };
            var level = Need<Level>(doc, sub.Integer("levelId"));
            var type = Need<RailingType>(doc, sub.Integer("typeId"));
            var curves = CurveSegments(sub, "path").Select(c => AtElevation(c, level.Elevation)).ToList();
            for (int i = 0; i + 1 < curves.Count; i++)
                if (!curves[i].GetEndPoint(1).IsAlmostEqualTo(curves[i + 1].GetEndPoint(0), 1e-6))
                    throw new ToolException("OPEN_PROFILE", "El tramo " + i + " no termina donde empieza el siguiente; el trayecto debe estar encadenado.");
            var loop = ToCurveLoop(curves);
            if (!Railing.IsValidPathForRailing(loop)) throw new ToolException("INVALID_RAILING_PATH", "Revit rechaza este trayecto: debe ser continuo, plano y con maximo dos curvas por vertice.");
            plans.Add((loop, level, type, LengthArg(sub, "baseOffset")));
        }
        return Transactional(doc, args, request, new { count = plans.Count, unit = unitName,
            railings = plans.Select(p => new { levelId = p.Level.Id.IntegerValue, typeId = p.Type.Id.IntegerValue, baseOffset = p.Offset }).ToArray() }, () => {
            var ids = new List<ElementId>();
            foreach (var plan in plans)
            {
                CheckDeadline(request);
                var railing = Railing.Create(doc, plan.Loop, plan.Type.Id, plan.Level.Id)
                    ?? throw new ToolException("RAILING_FAILED", "Revit no pudo crear la barandilla.");
                if (Math.Abs(plan.Offset) > 1e-9)
                {
                    var parameter = railing.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET);
                    if (parameter == null || parameter.IsReadOnly) throw new ToolException("OFFSET_NOT_SUPPORTED", "La barandilla no admite desfase de base.");
                    parameter.Set(plan.Offset);
                }
                ids.Add(railing.Id);
            }
            return ResultElements(doc, ids);
        });
    }

    private object CreateStairRailings(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var stairsIds = IdList(doc, args, "stairsIds");
        var type = Need<RailingType>(doc, args.Integer("typeId"));
        var placement = EnumArg<RailingPlacementPosition>(args.Text("placement"));
        if (placement == RailingPlacementPosition.Undefined) throw new ToolException("INVALID_ARGUMENT", "placement debe ser Treads o Stringer.");
        var valid = new List<ElementId>();
        var skipped = new List<object>();
        foreach (var id in stairsIds)
        {
            if (!(doc.GetElement(id) is Stairs)) skipped.Add(new { stairsId = id.IntegerValue, reason = "No es una escalera." });
            else if (!Railing.IsValidHostForNewRailing(doc, id)) skipped.Add(new { stairsId = id.IntegerValue, reason = "Ya tiene barandillas o no admite nuevas." });
            else valid.Add(id);
        }
        return Transactional(doc, args, request, new { placement = placement.ToString(), typeId = type.Id.IntegerValue,
            willCreateOn = valid.Select(v => v.IntegerValue).ToArray(), skipped }, () => {
            if (valid.Count == 0) throw new ToolException("NO_VALID_HOST", "Ninguna escalera puede recibir barandillas nuevas.");
            var created = new List<ElementId>();
            foreach (var id in valid)
            {
                CheckDeadline(request);
                created.AddRange(Railing.Create(doc, id, type.Id, placement));
            }
            return new { elements = ResultElements(doc, created), skipped };
        });
    }
}
