using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private static bool IsGlobalOperation(string name) => name == "get_application_info" || name == "open_document" || name == "new_project" || name == "list_family_templates" || name == "new_family_document";

    private object ExecuteExtended(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        CheckRevision(doc, args);
        if (TryParameters(app, doc, args, request, out var parameter)) return parameter!;
        if (TryFamilyForms(app, doc, args, request, out var familyForm)) return familyForm!;
        if (TryFamilyAuthoring(app, doc, args, request, out var family)) return family!;
        if (TryQuantities(doc, args, request, out var quantity)) return quantity!;
        if (TryRead(app, doc, args, request.Operation, out var read)) return read!;
        if (TryEdit(app, doc, args, request, out var edit)) return edit!;
        if (TryModel(app, doc, args, request, out var model)) return model!;
        if (TrySpatial(app, doc, args, request, out var spatial)) return spatial!;
        if (TryViews(app, doc, args, request, out var view)) return view!;
        if (TryMep(app, doc, args, request, out var mep)) return mep!;
        if (TryFiles(app, doc, args, request, out var file)) return file!;
        if (TryWallConstraints(app, doc, args, request, out var wallConstraint)) return wallConstraint!;
        if (TryOpenings(app, doc, args, request, out var opening)) return opening!;
        if (TryGeometryEdit(app, doc, args, request, out var geometryEdit)) return geometryEdit!;
        if (TryRailingsCurtain(app, doc, args, request, out var railing)) return railing!;
        throw new ToolException("UNKNOWN_OPERATION", "La DLL cargada no implementa esta operacion. Reinicia Revit si instalaste una actualizacion.");
    }

    private void ValidateMutation(Document? doc, Dictionary<string, object> args, BridgeRequest request, bool model = true)
    {
        if (doc != null)
        {
            CheckRevision(doc, args);
            if (model && (doc.IsReadOnly || doc.IsLinked)) throw new ToolException("DOCUMENT_READ_ONLY", "El documento no admite modificaciones.");
            if (doc.IsModifiable) throw new ToolException("DOCUMENT_BUSY", "Hay una transaccion abierta.");
        }
        if (!args.Boolean("dryRun", true))
        {
            if (!Guid.TryParse(request.OperationId, out _)) throw new ToolException("OPERATION_ID_REQUIRED", "La operacion requiere un operationId GUID.");
            if (doc != null && !args.ContainsKey("expectedRevision")) throw new ToolException("REVISION_REQUIRED", "Se requiere expectedRevision de una previsualizacion reciente.");
        }
        CheckDeadline(request);
    }

    private object Transactional(Document doc, Dictionary<string, object> args, BridgeRequest request, object plan, Func<object> action)
    {
        ValidateMutation(doc, args, request);
        if (args.Boolean("dryRun", true)) return Preview(doc, request, plan);
        object result;
        using (var transaction = new Transaction(doc, "MCP: " + request.Operation))
        {
            if (transaction.Start() != TransactionStatus.Started) throw new ToolException("TRANSACTION_FAILED", "No se pudo iniciar la transaccion.");
            var failures = new RollBackFailures();
            transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
            try
            {
                CheckDeadline(request);
                result = action();
                CheckDeadline(request);
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new ToolException("TRANSACTION_ROLLED_BACK", "La operacion fue revertida. " + string.Join("; ", failures.Messages));
            }
            catch
            {
                if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                throw;
            }
        }
        return new { dryRun = false, operationId = request.OperationId, documentId = request.DocumentId,
            revision = sessions.Get(doc).Revision, atomic = true, result };
    }

    private object Effect(Document? doc, Dictionary<string, object> args, BridgeRequest request, object plan, Func<object> action)
    {
        ValidateMutation(doc, args, request, false);
        if (args.Boolean("dryRun", true)) return Preview(doc, request, plan);
        var result = action();
        return new { dryRun = false, operationId = request.OperationId, documentId = request.DocumentId,
            revision = doc != null && doc.IsValidObject ? (int?)sessions.Get(doc).Revision : null, atomic = false, result };
    }

    private object Preview(Document? doc, BridgeRequest request, object plan) => new { dryRun = true,
        documentId = request.DocumentId, revision = doc != null ? (int?)sessions.Get(doc).Revision : null,
        operation = request.Operation, plan };

    private static Element NeedElement(Document doc, int id) => doc.GetElement(new ElementId(id))
        ?? throw new ToolException("ELEMENT_NOT_FOUND", "Elemento no encontrado: " + id);
    private static T Need<T>(Document doc, int id) where T : Element => NeedElement(doc, id) as T
        ?? throw new ToolException("INVALID_ELEMENT_CLASS", "El elemento " + id + " debe ser " + typeof(T).Name + ".");
    private static List<ElementId> IdList(Document doc, Dictionary<string, object> args, string key = "elementIds")
    {
        var values = args.Array(key);
        if (values.Length == 0 || values.Length > 200) throw new ToolException("INVALID_ARGUMENT", "Se requieren de 1 a 200 IDs.");
        var result = values.Select(v => new ElementId(StrictInteger(v))).ToList();
        if (result.Select(v => v.IntegerValue).Distinct().Count() != result.Count) throw new ToolException("DUPLICATE_ID", "La lista contiene IDs repetidos.");
        foreach (var id in result) NeedElement(doc, id.IntegerValue);
        return result;
    }
    private static double Numeric(object value)
    {
        if (value == null || value is string || value is bool) throw new ToolException("INVALID_ARGUMENT", "Se esperaba un numero.");
        double result = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (double.IsNaN(result) || double.IsInfinity(result)) throw new ToolException("INVALID_ARGUMENT", "El numero debe ser finito.");
        return result;
    }
    private static double NumberArg(Dictionary<string, object> args, string key, double fallback = 0) => args.TryGetValue(key, out var value) ? Numeric(value) : fallback;
    private static ForgeTypeId CoordinateUnit(Dictionary<string, object> args)
    {
        switch (args.Text("unit", "meters"))
        {
            case "meters": return UnitTypeId.Meters;
            case "millimeters": return UnitTypeId.Millimeters;
            case "feet": return UnitTypeId.Feet;
            default: throw new ToolException("INVALID_UNIT", "Usa meters, millimeters o feet.");
        }
    }
    private static double LengthArg(Dictionary<string, object> args, string key, double fallback = 0) => UnitUtils.ConvertToInternalUnits(NumberArg(args, key, fallback), CoordinateUnit(args));
    private static XYZ RawVector(object value)
    {
        var coordinates = value as object[] ?? throw new ToolException("INVALID_POINT", "Se requiere una lista [x,y,z].");
        if (coordinates.Length != 3) throw new ToolException("INVALID_POINT", "El punto requiere tres coordenadas.");
        return new XYZ(Numeric(coordinates[0]), Numeric(coordinates[1]), Numeric(coordinates[2]));
    }
    private static XYZ VectorArg(Dictionary<string, object> args, string key) => args.TryGetValue(key, out var value) ? RawVector(value)
        : throw new ToolException("INVALID_ARGUMENT", "Falta " + key);
    private static XYZ ModelPoint(object value, ForgeTypeId unit)
    {
        var vector = RawVector(value);
        var point = new XYZ(UnitUtils.ConvertToInternalUnits(vector.X, unit), UnitUtils.ConvertToInternalUnits(vector.Y, unit), UnitUtils.ConvertToInternalUnits(vector.Z, unit));
        if (!XYZ.IsWithinLengthLimits(point)) throw new ToolException("INVALID_POINT", "El punto excede los limites de Revit.");
        return point;
    }
    private static XYZ PointArg(Dictionary<string, object> args, string key) => ModelPoint(args[key], CoordinateUnit(args));
    private static double[] Coordinates(XYZ point, ForgeTypeId unit) => new[] {
        UnitUtils.ConvertFromInternalUnits(point.X, unit), UnitUtils.ConvertFromInternalUnits(point.Y, unit), UnitUtils.ConvertFromInternalUnits(point.Z, unit) };
    private static List<Line> Lines(Dictionary<string, object> args)
    {
        var unit = CoordinateUnit(args);
        var result = new List<Line>();
        foreach (var raw in args.Array("segments"))
        {
            var segment = raw as Dictionary<string, object> ?? throw new ToolException("INVALID_SEGMENT", "Cada segmento requiere start y end.");
            var start = ModelPoint(segment["start"], unit);
            var end = ModelPoint(segment["end"], unit);
            if (start.DistanceTo(end) < 0.003) throw new ToolException("INVALID_SEGMENT", "El segmento es demasiado corto.");
            result.Add(Line.CreateBound(start, end));
        }
        if (result.Count == 0 || result.Count > 100) throw new ToolException("INVALID_ARGUMENT", "De 1 a 100 segmentos por lote.");
        return result;
    }
    private static CurveArray Profile(Dictionary<string, object> args, double z)
    {
        var unit = CoordinateUnit(args);
        var points = args.Array("points").Select(p => ModelPoint(p, unit)).Select(p => new XYZ(p.X, p.Y, z)).ToList();
        if (points.Count > 3 && points[0].IsAlmostEqualTo(points[points.Count - 1])) points.RemoveAt(points.Count - 1);
        if (points.Count < 3) throw new ToolException("INVALID_PROFILE", "El contorno requiere al menos tres vertices.");
        var curves = new CurveArray();
        for (int i = 0; i < points.Count; i++) curves.Append(Line.CreateBound(points[i], points[(i + 1) % points.Count]));
        return curves;
    }
    private static T EnumArg<T>(string value) where T : struct => Enum.TryParse(value, out T parsed) && Enum.IsDefined(typeof(T), parsed)
        ? parsed : throw new ToolException("INVALID_ARGUMENT", "Valor no valido para " + typeof(T).Name + ": " + value);
    private static BuiltInCategory CategoryArg(Dictionary<string, object> args) => EnumArg<BuiltInCategory>(args.Text("category"));
    private static void RequireActive(UIApplication app, Document doc)
    {
        if (app.ActiveUIDocument == null || !app.ActiveUIDocument.Document.Equals(doc)) throw new ToolException("DOCUMENT_NOT_ACTIVE", "Esta operacion requiere el documento activo.");
    }
    private object ResultElements(Document doc, IEnumerable<ElementId> ids) => new { elements = ids.Select(id => ElementInfo(NeedElement(doc, id.IntegerValue))).ToArray() };
}
