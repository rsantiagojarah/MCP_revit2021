using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private static ConnectorManager? ConnectorManagerFor(Element element) => element is MEPCurve curve ? curve.ConnectorManager
        : element is FamilyInstance instance ? instance.MEPModel?.ConnectorManager : null;

    private static Connector ResolveConnector(Document doc, Dictionary<string, object> specification)
    {
        var element = NeedElement(doc, specification.Integer("elementId"));
        var manager = ConnectorManagerFor(element) ?? throw new ToolException("NO_CONNECTORS", "El elemento no tiene conectores MEP.");
        var connector = manager.Lookup(specification.Integer("connectorId"));
        if (connector == null || connector.ConnectorType == ConnectorType.Logical) throw new ToolException("CONNECTOR_NOT_FOUND", "No se encontro el conector fisico.");
        return connector;
    }

    private bool TryMep(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "create_cable_trays" || name == "create_conduits")
        {
            var curves = Lines(args); var level = Need<Level>(doc, args.Integer("levelId"));
            var typeId = new ElementId(args.Integer("typeId")); bool tray = name == "create_cable_trays";
            if (tray) Need<CableTrayType>(doc, typeId.IntegerValue); else Need<ConduitType>(doc, typeId.IntegerValue);
            if (tray && args.ContainsKey("diameter") || !tray && (args.ContainsKey("width") || args.ContainsKey("height"))) throw new ToolException("INVALID_DIMENSIONS", "Usa ancho/alto para bandeja y diametro para tubo electrico.");
            result = Transactional(doc, args, request, new { count = curves.Count, typeId = typeId.IntegerValue, levelId = level.Id.IntegerValue }, () => {
                var ids = new List<ElementId>();
                foreach (var curve in curves)
                {
                    CheckDeadline(request);
                    MEPCurve element = tray ? (MEPCurve)CableTray.Create(doc, typeId, curve.GetEndPoint(0), curve.GetEndPoint(1), level.Id)
                        : Conduit.Create(doc, typeId, curve.GetEndPoint(0), curve.GetEndPoint(1), level.Id);
                    if (args.ContainsKey("diameter")) SetMepDimension(element, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, LengthArg(args, "diameter"));
                    if (args.ContainsKey("width")) SetMepDimension(element, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, LengthArg(args, "width"));
                    if (args.ContainsKey("height")) SetMepDimension(element, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, LengthArg(args, "height"));
                    ids.Add(element.Id);
                }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "create_electrical_circuit")
        {
            var ids = IdList(doc, args); var type = EnumArg<ElectricalSystemType>(args.Text("systemType", "PowerCircuit"));
            var panel = args.ContainsKey("panelId") ? Need<FamilyInstance>(doc, args.Integer("panelId")) : null;
            result = Transactional(doc, args, request, new { elementIds = ids.Select(i => i.IntegerValue).ToArray(), systemType = type.ToString(), panelId = panel?.Id.IntegerValue }, () => {
                var circuit = ElectricalSystem.Create(doc, ids, type) ?? throw new ToolException("CIRCUIT_NOT_CREATED", "Los dispositivos no admiten el circuito solicitado.");
                if (panel != null) circuit.SelectPanel(panel);
                return ReadItem(doc, circuit);
            }); return true;
        }
        if (name == "create_pipes" || name == "create_ducts")
        {
            var curves = Lines(args); var level = Need<Level>(doc, args.Integer("levelId"));
            var typeId = new ElementId(args.Integer("typeId")); var systemId = new ElementId(args.Integer("systemTypeId"));
            bool pipes = name == "create_pipes";
            if (pipes) { Need<PipeType>(doc, typeId.IntegerValue); Need<PipingSystemType>(doc, systemId.IntegerValue); }
            else { Need<DuctType>(doc, typeId.IntegerValue); Need<MechanicalSystemType>(doc, systemId.IntegerValue); }
            foreach (string dimension in new[] { "diameter", "width", "height" })
                if (args.ContainsKey(dimension) && LengthArg(args, dimension) <= 0) throw new ToolException("INVALID_DIMENSIONS", "Las dimensiones MEP deben ser positivas.");
            if (args.ContainsKey("diameter") && (args.ContainsKey("width") || args.ContainsKey("height"))) throw new ToolException("INVALID_DIMENSIONS", "Indica diametro o ancho/alto, no ambos.");
            if (pipes && (args.ContainsKey("width") || args.ContainsKey("height"))) throw new ToolException("INVALID_DIMENSIONS", "Las tuberias usan diameter.");
            result = Transactional(doc, args, request, new { count = curves.Count, typeId = typeId.IntegerValue, systemTypeId = systemId.IntegerValue, levelId = level.Id.IntegerValue }, () => {
                var ids = new List<ElementId>();
                foreach (var curve in curves)
                {
                    CheckDeadline(request);
                    MEPCurve created = pipes ? (MEPCurve)Pipe.Create(doc, systemId, typeId, level.Id, curve.GetEndPoint(0), curve.GetEndPoint(1))
                        : Duct.Create(doc, systemId, typeId, level.Id, curve.GetEndPoint(0), curve.GetEndPoint(1));
                    if (args.ContainsKey("diameter")) SetMepDimension(created, pipes ? BuiltInParameter.RBS_PIPE_DIAMETER_PARAM : BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, LengthArg(args, "diameter"));
                    if (args.ContainsKey("width")) SetMepDimension(created, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, LengthArg(args, "width"));
                    if (args.ContainsKey("height")) SetMepDimension(created, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, LengthArg(args, "height"));
                    ids.Add(created.Id);
                }
                return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "connect_connectors")
        {
            var a = ResolveConnector(doc, (Dictionary<string, object>)args["a"]); var b = ResolveConnector(doc, (Dictionary<string, object>)args["b"]);
            if (a.Owner.Id == b.Owner.Id || a.Domain != b.Domain) throw new ToolException("INCOMPATIBLE_CONNECTORS", "Los conectores deben ser de elementos distintos y el mismo dominio.");
            result = Transactional(doc, args, request, new { a = args["a"], b = args["b"] }, () => {
                var common = CommonFittings(a, b);
                if (!a.IsConnectedTo(b) && common.Length == 0) { a.ConnectTo(b); doc.Regenerate(); }
                common = CommonFittings(a, b);
                bool direct = a.IsConnectedTo(b);
                if (!direct && common.Length == 0) throw new ToolException("CONNECTION_NOT_ESTABLISHED", "Revit no establecio una conexion directa o mediante accesorio comun.");
                return new { connected = true, direct, fittingIds = common };
            }); return true;
        }
        if (name == "create_mep_fitting")
        {
            string kind = args.Text("kind");
            var connectors = args.Array("connectors").Cast<Dictionary<string, object>>().Select(c => ResolveConnector(doc, c)).ToList();
            int count = kind == "tee" ? 3 : 2;
            if (connectors.Count != count || connectors.Select(c => c.Domain).Distinct().Count() != 1 ||
                connectors.Select(c => c.Owner.Id.IntegerValue + ":" + c.Id).Distinct().Count() != count)
                throw new ToolException("INCOMPATIBLE_CONNECTORS", "Cantidad, dominio o identidad de conectores incorrecta.");
            result = Transactional(doc, args, request, new { kind, connectorCount = count }, () => {
                FamilyInstance fitting;
                switch (kind)
                {
                    case "elbow": fitting = doc.Create.NewElbowFitting(connectors[0], connectors[1]); break;
                    case "union": fitting = doc.Create.NewUnionFitting(connectors[0], connectors[1]); break;
                    case "transition": fitting = doc.Create.NewTransitionFitting(connectors[0], connectors[1]); break;
                    case "tee": fitting = doc.Create.NewTeeFitting(connectors[0], connectors[1], connectors[2]); break;
                    default: throw new ToolException("INVALID_ARGUMENT", "Tipo de accesorio no valido.");
                }
                return ElementInfo(fitting);
            }); return true;
        }
        return false;
    }

    private static void SetMepDimension(Element element, BuiltInParameter id, double value)
    {
        var parameter = element.get_Parameter(id);
        if (parameter == null || parameter.IsReadOnly) throw new ToolException("INCOMPATIBLE_MEP_SHAPE", "El tipo MEP no admite esa dimension.");
        if (!parameter.Set(value) && Math.Abs(parameter.AsDouble() - value) > 1e-8) throw new ToolException("INVALID_DIMENSIONS", "Revit no acepto la dimension MEP.");
    }

    private static int[] CommonFittings(Connector a, Connector b)
    {
        var fittingCategories = new[] { (int)BuiltInCategory.OST_PipeFitting, (int)BuiltInCategory.OST_DuctFitting, (int)BuiltInCategory.OST_CableTrayFitting, (int)BuiltInCategory.OST_ConduitFitting };
        int[] Parts(Connector connector) => connector.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != a.Owner.Id && r.Owner.Id != b.Owner.Id &&
            r.Owner.Category != null && fittingCategories.Contains(r.Owner.Category.Id.IntegerValue)).Select(r => r.Owner.Id.IntegerValue).Distinct().ToArray();
        return Parts(a).Intersect(Parts(b)).ToArray();
    }
}
