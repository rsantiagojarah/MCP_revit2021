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
    private readonly DocumentSessions sessions;
    public RevitOperations(DocumentSessions sessions) { this.sessions = sessions; }

    public BridgeResponse Execute(UIApplication app, BridgeRequest request)
    {
        try
        {
            var args = Json.Object(request.ArgumentsJson);
            object result;
            if (request.Operation == "list_documents")
            {
                var list = new List<object>();
                foreach (Document doc in app.Application.Documents) list.Add(DocumentInfo(app, doc));
                result = new { documents = list };
            }
            else if (IsGlobalOperation(request.Operation)) result = ExecuteGlobal(app, args, request);
            else
            {
                if (string.IsNullOrWhiteSpace(request.DocumentId)) throw new ToolException("DOCUMENT_REQUIRED", "documentId es obligatorio.");
                var doc = sessions.Resolve(app.Application, request.DocumentId);
                switch (request.Operation)
                {
                    case "get_document_info": result = DocumentInfo(app, doc); break;
                    case "get_selection": result = Selection(app, doc, args); break;
                    case "find_elements": result = FindElements(doc, args, false); break;
                    case "list_types": result = FindElements(doc, args, true); break;
                    case "get_element_parameters": result = ReadParameters(doc, args); break;
                    case "set_parameters_batch": result = SetParameters(doc, args, request); break;
                    case "create_wall_rectangle": result = CreateWallRectangle(app, doc, args, request); break;
                    default: result = ExecuteExtended(app, doc, args, request); break;
                }
            }
            return new BridgeResponse { RequestId = request.RequestId, Success = true, ResultJson = Json.Stringify(result) };
        }
        catch (ToolException ex) { return BridgeResponse.Error(request, ex.Code, ex.Message); }
        catch (Exception ex) { return BridgeResponse.Error(request, "REVIT_API_ERROR", ex.Message); }
    }

    private object DocumentInfo(UIApplication app, Document doc)
    {
        var session = sessions.Get(doc);
        return new { documentId = session.Id, revision = session.Revision, title = doc.Title, path = doc.PathName,
            isActive = app.ActiveUIDocument != null && app.ActiveUIDocument.Document.Equals(doc),
            isFamily = doc.IsFamilyDocument, isLinked = doc.IsLinked, isReadOnly = doc.IsReadOnly,
            isWorkshared = doc.IsWorkshared, isModified = doc.IsModified };
    }

    private object Selection(UIApplication app, Document doc, Dictionary<string, object> args)
    {
        if (app.ActiveUIDocument == null || !app.ActiveUIDocument.Document.Equals(doc))
            throw new ToolException("DOCUMENT_NOT_ACTIVE", "get_selection requiere el documento activo.");
        int limit = args.Bounded("limit", 100, 1, 200);
        int afterId = args.Bounded("afterId", 0, 0, int.MaxValue);
        CheckRevision(doc, args);
        var ids = app.ActiveUIDocument.Selection.GetElementIds().Where(id => id.IntegerValue > afterId)
            .OrderBy(id => id.IntegerValue).Take(limit + 1).ToList();
        return Page(doc, ids, limit);
    }

    private object FindElements(Document doc, Dictionary<string, object> args, bool types)
    {
        int limit = args.Bounded("limit", 100, 1, 200);
        int afterId = args.Bounded("afterId", 0, 0, int.MaxValue);
        CheckRevision(doc, args);
        string categoryName = args.Text("category");
        if (!types && categoryName.Length == 0) throw new ToolException("CATEGORY_REQUIRED", "find_elements requiere una categoría OST_*.");
        int viewId = args.Integer("viewId");
        if (viewId != 0 && !(doc.GetElement(new ElementId(viewId)) is View))
            throw new ToolException("VIEW_NOT_FOUND", "viewId no identifica una vista de este documento.");
        using (var collector = viewId == 0 ? new FilteredElementCollector(doc) : new FilteredElementCollector(doc, new ElementId(viewId)))
        {
            if (types) collector.WhereElementIsElementType();
            else collector.WhereElementIsNotElementType();
            if (categoryName.Length > 0)
            {
                if (!Enum.TryParse(categoryName, out BuiltInCategory category) || !Enum.IsDefined(typeof(BuiltInCategory), category))
                    throw new ToolException("INVALID_CATEGORY", "Usa un nombre BuiltInCategory, por ejemplo OST_Walls.");
                collector.OfCategory(category);
            }
            int typeId = args.Integer("typeId");
            if (typeId != 0)
            {
                if (!(doc.GetElement(new ElementId(typeId)) is ElementType)) throw new ToolException("TYPE_NOT_FOUND", "typeId no es un tipo de este documento.");
                var rule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ELEM_TYPE_PARAM), new ElementId(typeId));
                collector.WherePasses(new ElementParameterFilter(rule));
            }
            if (args.TryGetValue("parameterFilter", out var rawFilter))
            {
                var filter = rawFilter as Dictionary<string, object> ?? throw new ToolException("INVALID_ARGUMENT", "parameterFilter debe ser objeto.");
                if (!Enum.TryParse(filter.Text("builtInParameter"), out BuiltInParameter parameter) || !Enum.IsDefined(typeof(BuiltInParameter), parameter))
                    throw new ToolException("INVALID_PARAMETER", "builtInParameter no es válido.");
                var rule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(parameter), filter.Text("equals"), false);
                collector.WherePasses(new ElementParameterFilter(rule));
            }
            string contains = args.Text("nameContains");
            var ids = collector.ToElementIds().Where(id => id.IntegerValue > afterId).OrderBy(id => id.IntegerValue);
            // Native filters run first; wrappers are only created for optional name matching and returned rows.
            var selected = ids.Where(id => contains.Length == 0 || (doc.GetElement(id).Name ?? "").IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(limit + 1).ToList();
            return Page(doc, selected, limit);
        }
    }

    private object Page(Document doc, List<ElementId> ids, int limit)
    {
        bool more = ids.Count > limit;
        var page = ids.Take(limit).ToList();
        return new { documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision,
            elements = page.Select(id => ElementInfo(doc.GetElement(id))).ToArray(), hasMore = more,
            nextAfterId = more && page.Count > 0 ? (int?)page[page.Count - 1].IntegerValue : null };
    }

    private static object ElementInfo(Element element) => new { elementId = element.Id.IntegerValue, className = element.GetType().Name,
        uniqueId = element.UniqueId, name = element.Name, category = element.Category?.Name,
        categoryId = element.Category?.Id.IntegerValue, typeId = element.GetTypeId().IntegerValue,
        familyName = (element as ElementType)?.FamilyName };

    private object ReadParameters(Document doc, Dictionary<string, object> args)
    {
        CheckRevision(doc, args);
        var rawIds = args.Array("elementIds");
        var rawSelectors = args.Array("parameters");
        if (rawIds.Length == 0 || rawIds.Length > 200 || rawSelectors.Length == 0 || rawSelectors.Length > 50)
            throw new ToolException("INVALID_ARGUMENT", "Máximo 200 elementos y 50 parámetros; ambas listas son obligatorias.");
        if ((long)rawIds.Length * rawSelectors.Length > 2000)
            throw new ToolException("RESULT_LIMIT", "Máximo 2000 valores por consulta. Divide el lote.");
        var rows = new List<object>();
        foreach (var rawId in rawIds)
        {
            int id = StrictInteger(rawId);
            var element = doc.GetElement(new ElementId(id));
            if (element == null) { rows.Add(new { elementId = id, errorCode = "ELEMENT_NOT_FOUND" }); continue; }
            var parameters = new List<object>();
            foreach (var rawSelector in rawSelectors)
            {
                string selector = rawSelector as string ?? throw new ToolException("INVALID_ARGUMENT", "Los selectores deben ser cadenas.");
                try { parameters.Add(ParameterInfo(ResolveParameter(element, selector), selector)); }
                catch (ToolException ex) { parameters.Add(new { selector, errorCode = ex.Code, message = ex.Message }); }
            }
            rows.Add(new { elementId = id, parameters });
        }
        return new { documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision, elements = rows };
    }

    private static Parameter ResolveParameter(Element element, string selector)
    {
        Parameter? parameter = null;
        if (selector.StartsWith("bip:", StringComparison.Ordinal))
        {
            if (Enum.TryParse(selector.Substring(4), out BuiltInParameter bip) && Enum.IsDefined(typeof(BuiltInParameter), bip))
                parameter = element.get_Parameter(bip);
        }
        else if (selector.StartsWith("guid:", StringComparison.Ordinal) && Guid.TryParse(selector.Substring(5), out var guid))
            parameter = element.get_Parameter(guid);
        else if (selector.StartsWith("id:", StringComparison.Ordinal) && int.TryParse(selector.Substring(3), out int id))
            parameter = element.Parameters.Cast<Parameter>().FirstOrDefault(p => p.Id.IntegerValue == id);
        else if (selector.StartsWith("name:", StringComparison.Ordinal))
        {
            var matches = element.GetParameters(selector.Substring(5));
            if (matches.Count > 1) throw new ToolException("AMBIGUOUS_PARAMETER", "Nombre repetido. Usa bip:, guid: o id:.");
            parameter = matches.FirstOrDefault();
        }
        else throw new ToolException("INVALID_PARAMETER_SELECTOR", "Usa bip:NOMBRE, guid:GUID, id:ID o name:Nombre exacto.");
        return parameter ?? throw new ToolException("PARAMETER_NOT_FOUND", "Parámetro no encontrado en el elemento indicado.");
    }

    private static object ParameterInfo(Parameter parameter, string selector)
    {
        object? value = RawValue(parameter);
        string? unitId = null;
        if (parameter.StorageType == StorageType.Double)
        {
            try { unitId = parameter.GetUnitTypeId().TypeId; }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { unitId = "internal"; }
        }
        return new { selector, parameterId = parameter.Id.IntegerValue, name = parameter.Definition.Name,
            storageType = parameter.StorageType.ToString(), hasValue = parameter.HasValue,
            value, valueUnits = parameter.StorageType == StorageType.Double ? "internal" : null,
            displayValue = parameter.AsValueString(), displayUnitId = unitId, isReadOnly = parameter.IsReadOnly };
    }

    private static object? RawValue(Parameter parameter)
    {
        if (!parameter.HasValue) return null;
        switch (parameter.StorageType)
        {
            case StorageType.String: return parameter.AsString();
            case StorageType.Integer: return parameter.AsInteger();
            case StorageType.Double: return parameter.AsDouble();
            case StorageType.ElementId: return parameter.AsElementId().IntegerValue;
            default: return null;
        }
    }

    private object SetParameters(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        if (doc.IsReadOnly || doc.IsLinked) throw new ToolException("DOCUMENT_READ_ONLY", "El documento no admite modificaciones.");
        if (doc.IsModifiable) throw new ToolException("DOCUMENT_BUSY", "Hay otra transacción abierta en este documento.");
        bool dryRun = args.Boolean("dryRun", true);
        if (!dryRun && (request.OperationId.Length == 0 || !Guid.TryParse(request.OperationId, out _)))
            throw new ToolException("OPERATION_ID_REQUIRED", "La escritura requiere un operationId GUID único.");
        if (!dryRun && !args.ContainsKey("expectedRevision"))
            throw new ToolException("REVISION_REQUIRED", "La escritura requiere expectedRevision de una consulta o previsualización reciente.");
        CheckRevision(doc, args);
        var changes = args.Array("changes");
        if (changes.Length == 0 || changes.Length > 500) throw new ToolException("INVALID_ARGUMENT", "El lote admite de 1 a 500 cambios.");
        var prepared = new List<PreparedChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawChange in changes)
        {
            var change = rawChange as Dictionary<string, object> ?? throw new ToolException("INVALID_ARGUMENT", "Cada cambio debe ser objeto.");
            int id = change.Integer("elementId");
            var element = doc.GetElement(new ElementId(id)) ?? throw new ToolException("ELEMENT_NOT_FOUND", "Elemento no encontrado: " + id);
            string selector = change.Text("parameter");
            var parameter = ResolveParameter(element, selector);
            if (parameter.IsReadOnly) throw new ToolException("PARAMETER_READ_ONLY", "Parámetro de solo lectura: " + selector);
            if (!seen.Add(id + ":" + parameter.Id.IntegerValue)) throw new ToolException("DUPLICATE_CHANGE", "El lote modifica dos veces el mismo parámetro.");
            if (!change.TryGetValue("value", out var rawValue) || rawValue == null)
                throw new ToolException("INVALID_VALUE", "value es obligatorio y no admite null.");
            object value = ConvertValue(doc, parameter, rawValue, change.Text("unit"));
            object? previous = RawValue(parameter);
            if (change.TryGetValue("expectedValue", out var expected) && !Equivalent(previous, expected))
                throw new ToolException("VALUE_CONFLICT", "El valor actual no coincide con expectedValue (siempre en unidades internas).");
            prepared.Add(new PreparedChange { ElementId = id, Selector = selector, Parameter = parameter, Value = value, Previous = previous });
        }
        if (dryRun) return new { dryRun = true, documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision,
            changes = prepared.Select(c => new { elementId = c.ElementId, parameter = c.Selector, previousValue = c.Previous,
                proposedValue = c.Value, storageType = c.Parameter.StorageType.ToString(), valueUnits = "internal" }).ToArray() };

        CheckDeadline(request);
        using (var transaction = new Transaction(doc, "MCP: actualizar parámetros"))
        {
            if (transaction.Start() != TransactionStatus.Started) throw new ToolException("TRANSACTION_FAILED", "No se pudo iniciar la transacción.");
            var failures = new RollBackFailures();
            transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
            try
            {
                foreach (var change in prepared)
                {
                    CheckDeadline(request);
                    SetValue(change.Parameter, change.Value);
                }
                CheckDeadline(request);
                var status = transaction.Commit();
                if (status != TransactionStatus.Committed)
                    throw new ToolException("TRANSACTION_ROLLED_BACK", "El lote no fue confirmado. " + string.Join("; ", failures.Messages));
            }
            catch
            {
                if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                throw;
            }
        }
        return new { dryRun = false, operationId = request.OperationId, documentId = sessions.Get(doc).Id,
            revision = sessions.Get(doc).Revision, updated = prepared.Count, atomic = true };
    }

    private object CreateWallRectangle(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        if (app.ActiveUIDocument == null || !app.ActiveUIDocument.Document.Equals(doc))
            throw new ToolException("DOCUMENT_NOT_ACTIVE", "La creacion requiere el documento activo.");
        if (doc.IsReadOnly || doc.IsLinked || doc.IsFamilyDocument)
            throw new ToolException("DOCUMENT_READ_ONLY", "Se requiere un proyecto editable, no un vinculo o una familia.");
        if (doc.IsModifiable) throw new ToolException("DOCUMENT_BUSY", "Hay otra transaccion abierta.");
        bool dryRun = args.Boolean("dryRun", true);
        if (!dryRun && !Guid.TryParse(request.OperationId, out _))
            throw new ToolException("OPERATION_ID_REQUIRED", "La creacion requiere un operationId GUID unico.");
        if (!dryRun && !args.ContainsKey("expectedRevision"))
            throw new ToolException("REVISION_REQUIRED", "La creacion requiere expectedRevision de una previsualizacion reciente.");
        CheckRevision(doc, args);
        var level = doc.GetElement(new ElementId(args.Integer("levelId"))) as Level
            ?? throw new ToolException("LEVEL_NOT_FOUND", "levelId no identifica un nivel del proyecto.");
        var type = doc.GetElement(new ElementId(args.Integer("wallTypeId"))) as WallType
            ?? throw new ToolException("TYPE_NOT_FOUND", "wallTypeId no identifica un tipo de muro.");
        if (type.Kind != WallKind.Basic) throw new ToolException("UNSUPPORTED_WALL_TYPE", "Esta herramienta requiere un muro basico.");
        ForgeTypeId unit;
        switch (args.Text("unit"))
        {
            case "meters": unit = UnitTypeId.Meters; break;
            case "millimeters": unit = UnitTypeId.Millimeters; break;
            case "feet": unit = UnitTypeId.Feet; break;
            default: throw new ToolException("INVALID_UNIT", "Usa meters, millimeters o feet.");
        }
        double ReadLength(string key, double? fallback = null)
        {
            if (!args.TryGetValue(key, out var raw))
            {
                if (fallback.HasValue) return fallback.Value;
                throw new ToolException("INVALID_ARGUMENT", "Falta " + key);
            }
            if (raw == null || raw is string || raw is bool) throw new ToolException("INVALID_ARGUMENT", key + " requiere un numero.");
            double number = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            if (double.IsNaN(number) || double.IsInfinity(number)) throw new ToolException("INVALID_ARGUMENT", key + " debe ser finito.");
            return UnitUtils.ConvertToInternalUnits(number, unit);
        }
        double x = ReadLength("originX", 0), y = ReadLength("originY", 0);
        double width = ReadLength("width"), depth = ReadLength("depth"), height = ReadLength("height");
        double maxSide = UnitUtils.ConvertToInternalUnits(100, UnitTypeId.Meters);
        double maxHeight = UnitUtils.ConvertToInternalUnits(50, UnitTypeId.Meters);
        if (width <= Math.Max(app.Application.ShortCurveTolerance, 2 * type.Width) || depth <= Math.Max(app.Application.ShortCurveTolerance, 2 * type.Width)
            || width > maxSide || depth > maxSide || height <= app.Application.ShortCurveTolerance || height > maxHeight)
            throw new ToolException("INVALID_DIMENSIONS", "Los lados deben superar dos espesores de muro y ser de hasta 100 m; altura positiva de hasta 50 m.");
        var corners = new[] { new XYZ(x, y, level.Elevation), new XYZ(x + width, y, level.Elevation),
            new XYZ(x + width, y + depth, level.Elevation), new XYZ(x, y + depth, level.Elevation) };
        if (corners.Any(p => !XYZ.IsWithinLengthLimits(p) || !XYZ.IsWithinLengthLimits(p + XYZ.BasisZ * height)))
            throw new ToolException("INVALID_COORDINATES", "El recinto excede los limites geometricos de Revit.");
        if (dryRun) return new { dryRun = true, documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision,
            wallCount = 4, levelId = level.Id.IntegerValue, level = level.Name, wallTypeId = type.Id.IntegerValue, wallType = type.Name,
            unit = args.Text("unit"), width = UnitUtils.ConvertFromInternalUnits(width, unit),
            depth = UnitUtils.ConvertFromInternalUnits(depth, unit), height = UnitUtils.ConvertFromInternalUnits(height, unit),
            originX = UnitUtils.ConvertFromInternalUnits(x, unit), originY = UnitUtils.ConvertFromInternalUnits(y, unit) };

        var ids = new List<ElementId>();
        CheckDeadline(request);
        using (var transaction = new Transaction(doc, "MCP: crear recinto de cuatro muros"))
        {
            if (transaction.Start() != TransactionStatus.Started) throw new ToolException("TRANSACTION_FAILED", "No se pudo iniciar la transaccion.");
            var failures = new RollBackFailures();
            transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    CheckDeadline(request);
                    var curve = Line.CreateBound(corners[i], corners[(i + 1) % 4]);
                    ids.Add(Wall.Create(doc, curve, type.Id, level.Id, height, 0, false, false).Id);
                }
                CheckDeadline(request);
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new ToolException("TRANSACTION_ROLLED_BACK", "El recinto fue revertido. " + string.Join("; ", failures.Messages));
            }
            catch
            {
                if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                throw;
            }
        }
        string? viewWarning = null;
        if (args.Boolean("showElements", true))
        {
            // A display failure after commit must not turn a successful creation into a retryable error.
            try { app.ActiveUIDocument.Selection.SetElementIds(ids); app.ActiveUIDocument.ShowElements(ids); }
            catch (Exception ex) { viewWarning = ex.Message; }
        }
        return new { dryRun = false, operationId = request.OperationId, documentId = sessions.Get(doc).Id,
            revision = sessions.Get(doc).Revision, created = ids.Count, atomic = true,
            elements = ids.Select(id => ElementInfo(doc.GetElement(id))).ToArray(), viewWarning };
    }

    private static object ConvertValue(Document doc, Parameter parameter, object rawValue, string unit)
    {
        switch (parameter.StorageType)
        {
            case StorageType.String:
                return rawValue is string text ? text : throw new ToolException("INVALID_VALUE", "El parámetro requiere texto.");
            case StorageType.Integer:
                return StrictInteger(rawValue);
            case StorageType.ElementId:
                int id = StrictInteger(rawValue);
                if (id != -1 && doc.GetElement(new ElementId(id)) == null)
                    throw new ToolException("INVALID_ELEMENT_REFERENCE", "La referencia no existe en este documento (solo -1 permite vaciarla).");
                return id;
            case StorageType.Double:
                if (rawValue is string || rawValue is bool) throw new ToolException("INVALID_VALUE", "El parámetro requiere un número.");
                double value = Convert.ToDouble(rawValue, CultureInfo.InvariantCulture);
                if (double.IsNaN(value) || double.IsInfinity(value)) throw new ToolException("INVALID_VALUE", "El número debe ser finito.");
                if (unit == "internal") return value;
                if (unit.Length == 0) throw new ToolException("UNIT_REQUIRED", "Para Double indica unit=internal o un displayUnitId Forge de lectura.");
                var unitId = new ForgeTypeId(unit);
                if (!UnitUtils.GetValidUnits(parameter.Definition.GetSpecTypeId()).Any(valid => valid.Equals(unitId)))
                    throw new ToolException("INVALID_UNIT", "La unidad no corresponde a la magnitud del parámetro.");
                return UnitUtils.ConvertToInternalUnits(value, unitId);
            default: throw new ToolException("UNSUPPORTED_STORAGE", "Tipo de parámetro no modificable.");
        }
    }

    private static void SetValue(Parameter parameter, object value)
    {
        bool changed;
        switch (parameter.StorageType)
        {
            case StorageType.String: changed = parameter.Set((string)value); break;
            case StorageType.Integer: changed = parameter.Set((int)value); break;
            case StorageType.Double: changed = parameter.Set((double)value); break;
            case StorageType.ElementId: changed = parameter.Set(new ElementId((int)value)); break;
            default: throw new ToolException("UNSUPPORTED_STORAGE", "Tipo de parámetro no modificable.");
        }
        if (!changed && !Equivalent(RawValue(parameter), value))
            throw new ToolException("PARAMETER_SET_FAILED", "Revit no aceptó el valor para " + parameter.Definition.Name);
    }

    private static int StrictInteger(object value) => new Dictionary<string, object> { ["value"] = value }.Integer("value");

    private static bool Equivalent(object? a, object? b)
    {
        if (a == null || b == null) return a == b;
        if (a is string || b is string || a is bool || b is bool) return Equals(a, b);
        try { return Convert.ToDecimal(a, CultureInfo.InvariantCulture) == Convert.ToDecimal(b, CultureInfo.InvariantCulture); }
        catch (Exception) { return false; }
    }

    private void CheckRevision(Document doc, Dictionary<string, object> args)
    {
        if (args.ContainsKey("expectedRevision") && args.Integer("expectedRevision") != sessions.Get(doc).Revision)
            throw new ToolException("REVISION_CONFLICT", "El documento cambió. Vuelve a consultar antes de continuar.");
    }

    private static void CheckDeadline(BridgeRequest request)
    {
        if (DateTime.UtcNow.Ticks >= request.DeadlineUtcTicks) throw new ToolException("DEADLINE_EXCEEDED", "El lote excedió el plazo y fue revertido.");
    }

    private sealed class PreparedChange
    {
        public int ElementId;
        public string Selector = "";
        public Parameter Parameter = null!;
        public object Value = null!;
        public object? Previous;
    }

    private sealed class RollBackFailures : IFailuresPreprocessor
    {
        public readonly List<string> Messages = new List<string>();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            foreach (var failure in accessor.GetFailureMessages()) Messages.Add(failure.GetDescriptionText());
            return Messages.Count == 0 ? FailureProcessingResult.Continue : FailureProcessingResult.ProceedWithRollBack;
        }
    }
}
