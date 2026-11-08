using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private bool TryQuantities(Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null; string op = request.Operation;
        if (op == "get_material_quantities")
        {
            if (args.ContainsKey("elementIds") == args.ContainsKey("category")) throw new ToolException("INVALID_SCOPE", "Usa elementIds o category, exactamente uno.");
            int after = args.Integer("afterId"), limit = args.Bounded("limit", 100, 1, 200);
            List<ElementId> ids;
            if (args.ContainsKey("elementIds"))
            {
                if (args.ContainsKey("viewId")) throw new ToolException("INVALID_SCOPE", "viewId solo se admite con category.");
                ids = IdList(doc, args).Where(i => i.IntegerValue > after).OrderBy(i => i.IntegerValue).Take(limit + 1).ToList();
            }
            else
            {
                int viewId = args.Integer("viewId"); if (viewId > 0) Need<View>(doc, viewId);
                using (var collector = viewId > 0 ? new FilteredElementCollector(doc, new ElementId(viewId)) : new FilteredElementCollector(doc))
                    ids = collector.OfCategory(CategoryArg(args)).WhereElementIsNotElementType().ToElementIds().Where(i => i.IntegerValue > after).OrderBy(i => i.IntegerValue).Take(limit + 1).ToList();
            }
            bool more = ids.Count > limit; ids = ids.Take(limit).ToList();
            var rows = new List<object>(); var errors = new List<object>(); var totals = new Dictionary<int, double[]>(); var counts = new Dictionary<int, HashSet<int>>();
            foreach (var id in ids)
            {
                CheckDeadline(request); var element = NeedElement(doc, id.IntegerValue);
                try
                {
                    var body = element.GetMaterialIds(false); var paint = args.Boolean("includePaint") ? element.GetMaterialIds(true) : new List<ElementId>();
                    foreach (var materialId in body.Union(paint))
                    {
                        var material = Need<Material>(doc, materialId.IntegerValue);
                        double area = body.Contains(materialId) ? UnitUtils.ConvertFromInternalUnits(element.GetMaterialArea(materialId, false), UnitTypeId.SquareMeters) : 0;
                        double volume = body.Contains(materialId) ? UnitUtils.ConvertFromInternalUnits(element.GetMaterialVolume(materialId), UnitTypeId.CubicMeters) : 0;
                        double painted = paint.Contains(materialId) ? UnitUtils.ConvertFromInternalUnits(element.GetMaterialArea(materialId, true), UnitTypeId.SquareMeters) : 0;
                        rows.Add(new { elementId = id.IntegerValue, materialId = materialId.IntegerValue, materialName = material.Name, areaM2 = area, volumeM3 = volume, paintedAreaM2 = painted });
                        if (!totals.TryGetValue(materialId.IntegerValue, out var sum)) { sum = new double[3]; totals[materialId.IntegerValue] = sum; counts[materialId.IntegerValue] = new HashSet<int>(); }
                        sum[0] += area; sum[1] += volume; sum[2] += painted; counts[materialId.IntegerValue].Add(id.IntegerValue);
                        if (rows.Count > 2000) throw new ToolException("RESULT_LIMIT", "Mas de 2000 pares elemento/material; reduce limit.");
                    }
                }
                catch (ToolException) { throw; }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex) { errors.Add(new { elementId = id.IntegerValue, message = ex.Message }); }
            }
            result = new { revision = sessions.Get(doc).Revision, processedElementCount = ids.Count, rows, errors,
                pageTotals = totals.Select(t => new { materialId = t.Key, materialName = Need<Material>(doc, t.Key).Name, elementCount = counts[t.Key].Count, areaM2 = t.Value[0], volumeM3 = t.Value[1], paintedAreaM2 = t.Value[2] }).ToArray(),
                totalsScope = "current_page_only", hasMore = more, nextAfterId = more ? (int?)ids.Last().IntegerValue : null };
            return true;
        }
        if (op == "create_material_takeoff")
        {
            if (doc.IsFamilyDocument) throw new ToolException("PROJECT_REQUIRED", "Los computos requieren un proyecto.");
            var category = args.ContainsKey("category") ? new ElementId(CategoryArg(args)) : ElementId.InvalidElementId;
            var fields = args.ContainsKey("fields") ? args.Array("fields").Cast<string>().ToList() : new List<string>();
            result = Transactional(doc, args, request, args, () => {
                var schedule = ViewSchedule.CreateMaterialTakeoff(doc, category); schedule.Name = args.Text("name");
                foreach (var field in fields) schedule.Definition.AddField(ResolveScheduleField(doc, schedule, field));
                return new { elementId = schedule.Id.IntegerValue, name = schedule.Name, isMaterialTakeoff = schedule.Definition.IsMaterialTakeoff };
            }); return true;
        }
        if (op != "configure_schedule" && op != "get_schedule_data") return false;
        var table = Need<ViewSchedule>(doc, args.Integer("scheduleId")); var definition = table.Definition;
        if (op == "get_schedule_data")
        {
            var body = table.GetTableData().GetSectionData(SectionType.Body);
            int start = Math.Max(args.Integer("startRow"), body.FirstRowNumber), limit = args.Bounded("limit", 100, 1, 200);
            int columns = body.NumberOfColumns;
            if (columns > 100) throw new ToolException("RESULT_LIMIT", "Mas de 100 columnas en la tabla.");
            limit = Math.Min(limit, 4000 / Math.Max(1, columns));
            int end = body.NumberOfRows == 0 ? start : Math.Min(body.LastRowNumber + 1, start + limit); var rows = new List<object>();
            for (int row = start; row < end; row++)
            {
                CheckDeadline(request); var cells = new List<string>();
                for (int column = body.FirstColumnNumber; column <= body.LastColumnNumber; column++) cells.Add(table.GetCellText(SectionType.Body, row, column));
                rows.Add(new { rowIndex = row, cells });
            }
            result = new { revision = sessions.Get(doc).Revision, scheduleId = table.Id.IntegerValue, isMaterialTakeoff = definition.IsMaterialTakeoff,
                totalRows = body.NumberOfRows, columnCount = columns, rows, hasMore = body.NumberOfRows > 0 && end <= body.LastRowNumber, nextStartRow = body.NumberOfRows > 0 && end <= body.LastRowNumber ? (int?)end : null }; return true;
        }
        // Resolve IDs and validate native capabilities during preview; all setters run only inside the transaction.
        var settings = args.ContainsKey("fields") ? args.Array("fields").Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        foreach (var setting in settings)
        {
            var field = ScheduleFieldById(definition, setting.Integer("fieldId"));
            if (setting.Boolean("totals") && !field.CanTotal()) throw new ToolException("FIELD_CANNOT_TOTAL", "El campo no admite totales: " + field.GetName());
            if (setting.ContainsKey("unitId") && !UnitUtils.IsValidUnit(field.GetSpecTypeId(), new ForgeTypeId(setting.Text("unitId")))) throw new ToolException("INVALID_UNIT", "Unidad incompatible con el campo.");
            if (setting.ContainsKey("accuracy") && (!field.CanTotal() || NumberArg(setting, "accuracy") <= 0)) throw new ToolException("INVALID_ACCURACY", "La precision requiere un campo numerico y un incremento positivo.");
        }
        var sorts = new List<ScheduleSortGroupField>();
        foreach (var raw in args.ContainsKey("sortGroups") ? args.Array("sortGroups") : new object[0])
        {
            var sort = (Dictionary<string, object>)raw; var field = ScheduleFieldById(definition, sort.Integer("fieldId"));
            if (!definition.CanSortByField(field.FieldId)) throw new ToolException("FIELD_CANNOT_SORT", "El campo no permite agrupacion/orden.");
            sorts.Add(new ScheduleSortGroupField(field.FieldId, sort.Boolean("descending") ? ScheduleSortOrder.Descending : ScheduleSortOrder.Ascending) {
                ShowHeader = sort.Boolean("showHeader"), ShowFooter = sort.Boolean("showFooter"), ShowFooterTitle = sort.Boolean("showFooterTitle"), ShowFooterCount = sort.Boolean("showFooterCount"), ShowBlankLine = sort.Boolean("showBlankLine") });
        }
        var filters = new List<ScheduleFilter>();
        foreach (var raw in args.ContainsKey("filters") ? args.Array("filters") : new object[0])
        {
            var filter = (Dictionary<string, object>)raw; var field = ScheduleFieldById(definition, filter.Integer("fieldId")); var kind = EnumArg<ScheduleFilterType>(filter.Text("operator"));
            string valueKind = filter.Text("valueKind");
            if (valueKind != "none" && !filter.ContainsKey("value")) throw new ToolException("VALUE_REQUIRED", "El filtro requiere value.");
            switch (valueKind)
            {
                case "none": filters.Add(new ScheduleFilter(field.FieldId, kind)); break;
                case "string": if (!(filter["value"] is string)) throw new ToolException("INVALID_VALUE", "El filtro requiere texto."); filters.Add(new ScheduleFilter(field.FieldId, kind, (string)filter["value"])); break;
                case "integer": filters.Add(new ScheduleFilter(field.FieldId, kind, StrictInteger(filter["value"]))); break;
                case "elementId": filters.Add(new ScheduleFilter(field.FieldId, kind, NeedElement(doc, StrictInteger(filter["value"])).Id)); break;
                case "double":
                    double value = Numeric(filter["value"]); string unit = filter.Text("unitId", "internal");
                    if (unit != "internal") { var unitId = new ForgeTypeId(unit); if (!UnitUtils.IsValidUnit(field.GetSpecTypeId(), unitId)) throw new ToolException("INVALID_UNIT", "Unidad incompatible para el filtro."); value = UnitUtils.ConvertToInternalUnits(value, unitId); }
                    filters.Add(new ScheduleFilter(field.FieldId, kind, value)); break;
                default: throw new ToolException("INVALID_FILTER", "valueKind no valido.");
            }
        }
        result = Transactional(doc, args, request, args, () => {
            foreach (var setting in settings)
            {
                var field = ScheduleFieldById(definition, setting.Integer("fieldId"));
                if (setting.ContainsKey("heading")) field.ColumnHeading = setting.Text("heading");
                if (setting.ContainsKey("hidden")) field.IsHidden = setting.Boolean("hidden");
                if (setting.ContainsKey("totals")) field.DisplayType = setting.Boolean("totals") ? ScheduleFieldDisplayType.Totals : ScheduleFieldDisplayType.Standard;
                if (setting.ContainsKey("unitId") || setting.ContainsKey("accuracy"))
                {
                    var format = field.GetFormatOptions();
                    if (format.UseDefault) format = doc.GetUnits().GetFormatOptions(field.GetSpecTypeId());
                    format.UseDefault = false;
                    if (setting.ContainsKey("unitId")) format.SetUnitTypeId(new ForgeTypeId(setting.Text("unitId")));
                    if (setting.ContainsKey("accuracy")) format.Accuracy = NumberArg(setting, "accuracy");
                    field.SetFormatOptions(format);
                }
            }
            if (args.ContainsKey("sortGroups")) definition.SetSortGroupFields(sorts);
            if (args.ContainsKey("filters")) definition.SetFilters(filters);
            if (args.ContainsKey("isItemized")) definition.IsItemized = args.Boolean("isItemized");
            if (args.ContainsKey("showGrandTotal")) { definition.ShowGrandTotal = args.Boolean("showGrandTotal"); definition.ShowGrandTotalTitle = true; }
            if (args.ContainsKey("grandTotalTitle")) definition.GrandTotalTitle = args.Text("grandTotalTitle");
            if (args.ContainsKey("showTitle")) definition.ShowTitle = args.Boolean("showTitle");
            if (args.ContainsKey("showHeaders")) definition.ShowHeaders = args.Boolean("showHeaders");
            doc.Regenerate(); return new { scheduleId = table.Id.IntegerValue, fieldCount = definition.GetFieldCount(), filterCount = definition.GetFilterCount(), sortGroupCount = definition.GetSortGroupFieldCount(), isItemized = definition.IsItemized, showGrandTotal = definition.ShowGrandTotal };
        }); return true;
    }

    private static ScheduleField ScheduleFieldById(ScheduleDefinition definition, int id)
    {
        var fieldId = new ScheduleFieldId(id);
        if (!definition.IsValidFieldId(fieldId)) throw new ToolException("SCHEDULE_FIELD_NOT_FOUND", "fieldId no pertenece a la tabla: " + id);
        return definition.GetField(fieldId);
    }
}
