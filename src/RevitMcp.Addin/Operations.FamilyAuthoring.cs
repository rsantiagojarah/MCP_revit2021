using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private object FamilyGlobal(UIApplication app, Dictionary<string, object> args, BridgeRequest request)
    {
        if (request.Operation == "list_family_templates")
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT 2021", "Family Templates");
            int start = args.Integer("afterIndex"), limit = args.Bounded("limit", 100, 1, 200);
            var paths = Directory.Exists(root) ? Directory.EnumerateFiles(root, "*.rft", SearchOption.AllDirectories)
                .Where(p => p.IndexOf(args.Text("nameContains"), StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            return new { templates = paths.Skip(start).Take(limit).Select(p => new { path = p, name = Path.GetFileNameWithoutExtension(p) }).ToArray(), hasMore = paths.Count > start + limit, nextAfterIndex = paths.Count > start + limit ? (int?)(start + limit) : null };
        }
        string template = AbsoluteFile(args.Text("templatePath"), ".rft"), path = AbsoluteFile(args.Text("path"), ".rfa");
        if (!File.Exists(template)) throw new ToolException("FILE_NOT_FOUND", "No existe la plantilla RFT.");
        if (File.Exists(path)) throw new ToolException("FILE_EXISTS", "Se requiere una ruta RFA nueva.");
        return Effect(null, args, request, new { templatePath = template, path }, () => {
            Document? family = null;
            try
            {
                family = app.Application.NewFamilyDocument(template);
                if (family == null) throw new ToolException("FAMILY_CREATE_FAILED", "No se pudo crear el documento de familia.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                family.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = false });
                return DocumentInfo(app, family);
            }
            catch { if (family != null && family.IsValidObject) family.Close(false); throw; }
        });
    }

    private static FamilyParameter NeedFamilyParameter(Document doc, string name) => doc.FamilyManager.get_Parameter(name)
        ?? throw new ToolException("FAMILY_PARAMETER_NOT_FOUND", "Parametro de familia no encontrado: " + name);

    private static object? FamilyValue(FamilyType? type, FamilyParameter parameter)
    {
        if (type == null) return null;
        switch (parameter.StorageType)
        {
            case StorageType.Double: return type.AsDouble(parameter);
            case StorageType.Integer: return type.AsInteger(parameter);
            case StorageType.String: return type.AsString(parameter);
            case StorageType.ElementId: return type.AsElementId(parameter)?.IntegerValue;
            default: return null;
        }
    }

    private static ForgeTypeId ExplicitUnit(string value) => value == "meters" ? UnitTypeId.Meters : value == "millimeters" ? UnitTypeId.Millimeters : value == "feet" ? UnitTypeId.Feet : new ForgeTypeId(value);

    private static double FamilyDouble(FamilyParameter parameter, Dictionary<string, object> change)
    {
        double value = Numeric(change["value"]); string unit = change.Text("unit");
        if (unit == "internal") return value;
        if (unit.Length == 0) throw new ToolException("UNIT_REQUIRED", "Todo valor Double requiere unit explicita.");
        var id = ExplicitUnit(unit);
        if (!UnitUtils.IsValidUnit(parameter.Definition.GetSpecTypeId(), id)) throw new ToolException("INVALID_UNIT", "Unidad incompatible con el parametro de familia.");
        return UnitUtils.ConvertToInternalUnits(value, id);
    }

    private bool TryFamilyAuthoring(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null; string op = request.Operation;
        if (!(new[] { "list_family_parameters", "list_family_types", "create_family_parameter", "create_family_type", "set_family_parameter_values", "set_family_formula", "associate_family_parameter", "create_family_extrusion", "combine_family_forms", "create_family_reference_plane", "list_family_reference_planes", "create_family_dimension", "create_family_alignment" }).Contains(op)) return false;
        if (!doc.IsFamilyDocument) throw new ToolException("FAMILY_DOCUMENT_REQUIRED", "La herramienta requiere un documento de familia RFA.");
        var manager = doc.FamilyManager;
        if (op == "list_family_parameters")
        {
            var parameters = manager.Parameters.Cast<FamilyParameter>().ToList();
            if (parameters.Count > 500) throw new ToolException("RESULT_LIMIT", "Mas de 500 parametros de familia.");
            result = new { revision = sessions.Get(doc).Revision, currentType = manager.CurrentType?.Name, parameters = parameters.Select(p => new {
                parameterId = p.Id.IntegerValue, name = p.Definition.Name, dataType = p.Definition.ParameterType.ToString(), storageType = p.StorageType.ToString(), group = p.Definition.ParameterGroup.ToString(),
                isInstance = p.IsInstance, isShared = p.IsShared, guid = p.IsShared ? p.GUID.ToString() : null, formula = p.Formula, valueInternal = FamilyValue(manager.CurrentType, p),
                associatedElementIds = p.AssociatedParameters.Cast<Parameter>().Select(v => v.Element.Id.IntegerValue).Distinct().ToArray() }).ToArray() }; return true;
        }
        if (op == "list_family_types") { result = new { currentType = manager.CurrentType?.Name, types = manager.Types.Cast<FamilyType>().Select(t => t.Name).ToArray() }; return true; }
        if (op == "list_family_reference_planes")
        {
            using (var collector = new FilteredElementCollector(doc)) result = new { planes = collector.OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().Take(500).Select(p => new { elementId = p.Id.IntegerValue, name = p.Name, reference = p.GetReference().ConvertToStableRepresentation(doc), normal = new[] { p.Normal.X, p.Normal.Y, p.Normal.Z } }).ToArray() };
            return true;
        }
        if (op == "create_family_type")
        {
            if (manager.Types.Cast<FamilyType>().Any(t => t.Name == args.Text("name"))) throw new ToolException("TYPE_NAME_EXISTS", "Ya existe el tipo.");
            result = Transactional(doc, args, request, args, () => { var type = manager.NewType(args.Text("name")); return new { name = type.Name }; }); return true;
        }
        if (op == "create_family_parameter")
        {
            var type = ParameterTypeArg(args); var group = EnumArg<BuiltInParameterGroup>(args.Text("group", "PG_DATA"));
            if (manager.get_Parameter(args.Text("name")) != null) throw new ToolException("PARAMETER_EXISTS", "Ya existe un parametro con ese nombre.");
            bool shared = args.Boolean("shared"); if (shared) DefinitionGuid(args);
            result = Transactional(doc, args, request, args, () => {
                var parameter = shared ? WithExternalDefinition(app, args, definition => manager.AddParameter(definition, group, args.Boolean("isInstance")))
                    : manager.AddParameter(args.Text("name"), group, type, args.Boolean("isInstance"));
                return new { parameterId = parameter.Id.IntegerValue, name = parameter.Definition.Name, isShared = parameter.IsShared, guid = parameter.IsShared ? parameter.GUID.ToString() : null };
            }); return true;
        }
        if (op == "set_family_formula")
        {
            var parameter = NeedFamilyParameter(doc, args.Text("parameter"));
            if (!parameter.CanAssignFormula) throw new ToolException("CANNOT_ASSIGN_FORMULA", "El parametro no admite formulas.");
            result = Transactional(doc, args, request, args, () => { manager.SetFormula(parameter, args.Text("formula").Length == 0 ? null : args.Text("formula")); doc.Regenerate(); return new { parameter = parameter.Definition.Name, formula = parameter.Formula }; }); return true;
        }
        if (op == "set_family_parameter_values")
        {
            var changes = args.Array("changes").Cast<Dictionary<string, object>>().ToList();
            if (changes.Select(c => c.Text("parameter")).Distinct().Count() != changes.Count) throw new ToolException("DUPLICATE_PARAMETER", "No repitas un parametro en el lote.");
            FamilyType? type = args.ContainsKey("typeName") ? manager.Types.Cast<FamilyType>().SingleOrDefault(t => t.Name == args.Text("typeName")) : manager.CurrentType;
            if (type == null) throw new ToolException("FAMILY_TYPE_REQUIRED", "Crea o selecciona un tipo existente.");
            foreach (var change in changes)
            {
                var p = NeedFamilyParameter(doc, change.Text("parameter"));
                if (p.IsReadOnly || p.IsDeterminedByFormula) throw new ToolException("PARAMETER_READ_ONLY", "Parametro calculado o de solo lectura: " + p.Definition.Name);
                if (p.StorageType == StorageType.Double) FamilyDouble(p, change);
                else if (p.StorageType == StorageType.String && !(change["value"] is string)) throw new ToolException("INVALID_VALUE", "Se requiere texto.");
                else if (p.StorageType == StorageType.ElementId) NeedElement(doc, StrictInteger(change["value"]));
                else if (p.StorageType == StorageType.Integer && !(change["value"] is bool)) StrictInteger(change["value"]);
            }
            result = Transactional(doc, args, request, args, () => {
                manager.CurrentType = type;
                foreach (var change in changes)
                {
                    CheckDeadline(request); var p = NeedFamilyParameter(doc, change.Text("parameter"));
                    switch (p.StorageType)
                    {
                        case StorageType.Double: manager.Set(p, FamilyDouble(p, change)); break;
                        case StorageType.String: manager.Set(p, (string)change["value"]); break;
                        case StorageType.Integer: manager.Set(p, change["value"] is bool b ? (b ? 1 : 0) : StrictInteger(change["value"])); break;
                        case StorageType.ElementId: manager.Set(p, new ElementId(StrictInteger(change["value"]))); break;
                        default: throw new ToolException("INVALID_STORAGE", "Almacenamiento no soportado.");
                    }
                }
                doc.Regenerate(); return new { typeName = type.Name, changed = changes.Count };
            }); return true;
        }
        if (op == "associate_family_parameter")
        {
            var element = NeedElement(doc, args.Integer("elementId")); var parameter = ResolveParameter(element, args.Text("parameter")); var family = NeedFamilyParameter(doc, args.Text("familyParameter"));
            if (!manager.CanElementParameterBeAssociated(parameter)) throw new ToolException("CANNOT_ASSOCIATE", "El parametro del elemento no permite asociacion.");
            result = Transactional(doc, args, request, args, () => { manager.AssociateElementParameterToFamilyParameter(parameter, family); doc.Regenerate(); return new { associated = true }; }); return true;
        }
        if (op == "create_family_extrusion")
        {
            double depth = LengthArg(args, "depth"), offset = LengthArg(args, "offset");
            if (depth <= app.Application.ShortCurveTolerance) throw new ToolException("INVALID_DEPTH", "Profundidad demasiado pequena.");
            foreach (object point in args.Array("points")) if (Math.Abs(RawVector(point).Z) > 1e-8) throw new ToolException("INVALID_PROFILE", "El perfil usa XY con Z=0; usa offset para elevarlo.");
            var profile = Profile(args, offset); var material = args.ContainsKey("materialId") ? Need<Material>(doc, args.Integer("materialId")) : null;
            result = Transactional(doc, args, request, args, () => {
                var plane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, offset)));
                var loops = new CurveArrArray(); loops.Append(profile);
                var extrusion = doc.FamilyCreate.NewExtrusion(args.Boolean("isSolid"), loops, plane, depth);
                if (material != null) extrusion.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM).Set(material.Id);
                doc.Regenerate(); return ElementInfo(extrusion);
            }); return true;
        }
        if (op == "combine_family_forms")
        {
            var ids = IdList(doc, args); var array = new CombinableElementArray();
            foreach (var id in ids) array.Append(Need<CombinableElement>(doc, id.IntegerValue));
            result = Transactional(doc, args, request, args, () => { var combined = doc.CombineElements(array); doc.Regenerate(); return ElementInfo(combined); }); return true;
        }
        var view = Need<View>(doc, args.Integer("viewId"));
        if (op == "create_family_reference_plane")
        {
            var start = PointArg(args, "start"); var end = PointArg(args, "end"); var cut = VectorArg(args, "cutVector");
            if (start.DistanceTo(end) < app.Application.ShortCurveTolerance || cut.GetLength() < 1e-8 || Math.Abs((end-start).Normalize().DotProduct(cut.Normalize())) > 1e-6) throw new ToolException("INVALID_PLANE", "Linea no nula y cutVector perpendicular requeridos.");
            result = Transactional(doc, args, request, args, () => { var plane = doc.FamilyCreate.NewReferencePlane(start, end, cut, view); plane.Name = args.Text("name"); doc.Regenerate(); return new { elementId = plane.Id.IntegerValue, reference = plane.GetReference().ConvertToStableRepresentation(doc) }; }); return true;
        }
        var references = args.Array("references").Cast<string>().Select(s => Reference.ParseFromStableRepresentation(doc, s)).ToList();
        if (op == "create_family_alignment")
        {
            result = Transactional(doc, args, request, args, () => ElementInfo(doc.FamilyCreate.NewAlignment(view, references[0], references[1]))); return true;
        }
        var line = Line.CreateBound(PointArg(args, "start"), PointArg(args, "end")); var referenceArray = new ReferenceArray(); foreach (var reference in references) referenceArray.Append(reference);
        var label = args.ContainsKey("familyParameter") ? NeedFamilyParameter(doc, args.Text("familyParameter")) : null;
        if (label != null && args.Boolean("locked")) throw new ToolException("CONSTRAINT_CONFLICT", "Usa etiqueta o bloqueo, no ambos.");
        result = Transactional(doc, args, request, args, () => {
            var dimension = doc.FamilyCreate.NewDimension(view, line, referenceArray);
            if (label != null) dimension.FamilyLabel = label;
            else if (args.Boolean("locked")) dimension.IsLocked = true;
            doc.Regenerate(); return ElementInfo(dimension);
        }); return true;
    }
}
