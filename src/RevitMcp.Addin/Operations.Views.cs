using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private static ViewFamilyType ViewTypeFor(Document doc, ViewFamily family)
    {
        using (var types = new FilteredElementCollector(doc))
            return types.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == family)
                ?? throw new ToolException("VIEW_TYPE_NOT_FOUND", "No existe un tipo de vista para " + family);
    }

    private bool TryViews(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "create_plan_view" || name == "create_3d_view" || name == "create_section_view")
        {
            ViewFamily family = name == "create_3d_view" ? ViewFamily.ThreeDimensional : name == "create_section_view" ? ViewFamily.Section
                : args.Text("kind") == "ceiling" ? ViewFamily.CeilingPlan : args.Text("kind") == "structural" ? ViewFamily.StructuralPlan : ViewFamily.FloorPlan;
            var type = ViewTypeFor(doc, family);
            var level = name == "create_plan_view" ? Need<Level>(doc, args.Integer("levelId")) : null;
            BoundingBoxXYZ? box = null;
            if (name == "create_section_view")
            {
                var direction = VectorArg(args, "direction");
                if (direction.GetLength() < 1e-8 || Math.Abs(direction.Normalize().Z) > 1e-6) throw new ToolException("INVALID_DIRECTION", "La seccion requiere una direccion horizontal no nula.");
                double width = LengthArg(args, "width"), height = LengthArg(args, "height"), depth = LengthArg(args, "depth");
                if (Math.Min(width, Math.Min(height, depth)) < app.Application.ShortCurveTolerance) throw new ToolException("INVALID_DIMENSIONS", "Dimensiones de seccion demasiado pequenas.");
                var transform = Transform.Identity;
                transform.Origin = PointArg(args, "origin"); transform.BasisY = XYZ.BasisZ; transform.BasisZ = direction.Normalize(); transform.BasisX = XYZ.BasisZ.CrossProduct(transform.BasisZ).Normalize();
                box = new BoundingBoxXYZ { Transform = transform, Min = new XYZ(-width / 2, 0, 0), Max = new XYZ(width / 2, height, depth) };
            }
            result = Transactional(doc, args, request, new { kind = family.ToString(), levelId = level?.Id.IntegerValue, name = args.Text("name") }, () => {
                View view = name == "create_3d_view" ? (View)View3D.CreateIsometric(doc, type.Id) : name == "create_section_view"
                    ? ViewSection.CreateSection(doc, type.Id, box!) : ViewPlan.Create(doc, type.Id, level!.Id);
                if (args.ContainsKey("name")) view.Name = args.Text("name");
                return ViewInfo(view);
            }); return true;
        }
        if (name == "duplicate_view")
        {
            var view = Need<View>(doc, args.Integer("viewId"));
            var option = EnumArg<ViewDuplicateOption>(args.Text("option"));
            if (!view.CanViewBeDuplicated(option)) throw new ToolException("VIEW_CANNOT_DUPLICATE", "La vista no admite esa modalidad de duplicacion.");
            result = Transactional(doc, args, request, new { viewId = view.Id.IntegerValue, option = option.ToString(), name = args.Text("name") }, () => {
                var duplicate = (View)doc.GetElement(view.Duplicate(option));
                if (args.ContainsKey("name")) duplicate.Name = args.Text("name");
                return ViewInfo(duplicate);
            }); return true;
        }
        if (name == "configure_view")
        {
            var view = Need<View>(doc, args.Integer("viewId"));
            int templateId = args.Integer("templateId", -1);
            if (args.ContainsKey("templateId") && templateId != -1 && !Need<View>(doc, templateId).IsTemplate) throw new ToolException("INVALID_TEMPLATE", "templateId debe ser una plantilla o -1.");
            ViewDetailLevel? detail = args.ContainsKey("detailLevel") ? EnumArg<ViewDetailLevel>(args.Text("detailLevel")) : (ViewDetailLevel?)null;
            DisplayStyle? display = args.ContainsKey("displayStyle") ? EnumArg<DisplayStyle>(args.Text("displayStyle")) : (DisplayStyle?)null;
            BoundingBoxXYZ? section = null;
            if (args.ContainsKey("sectionMin") || args.ContainsKey("sectionMax"))
            {
                if (!(view is View3D) || !args.ContainsKey("sectionMin") || !args.ContainsKey("sectionMax")) throw new ToolException("INVALID_SECTION_BOX", "Se requieren vista 3D, sectionMin y sectionMax.");
                var min = PointArg(args, "sectionMin"); var max = PointArg(args, "sectionMax");
                if (min.X >= max.X || min.Y >= max.Y || min.Z >= max.Z) throw new ToolException("INVALID_SECTION_BOX", "Los maximos deben superar a los minimos.");
                section = new BoundingBoxXYZ { Min = min, Max = max };
            }
            result = Transactional(doc, args, request, args, () => {
                if (args.ContainsKey("templateId")) view.ViewTemplateId = new ElementId(templateId);
                if (args.ContainsKey("name")) view.Name = args.Text("name");
                if (args.ContainsKey("scale")) view.Scale = args.Integer("scale");
                if (detail.HasValue) view.DetailLevel = detail.Value;
                if (display.HasValue) view.DisplayStyle = display.Value;
                if (section != null) { ((View3D)view).SetSectionBox(section); ((View3D)view).IsSectionBoxActive = true; }
                return ViewInfo(view);
            }); return true;
        }
        if (name == "create_sheet")
        {
            ElementId title = args.ContainsKey("titleBlockTypeId") ? Need<FamilySymbol>(doc, args.Integer("titleBlockTypeId")).Id : ElementId.InvalidElementId;
            if (title != ElementId.InvalidElementId && NeedElement(doc, title.IntegerValue).Category?.Id.IntegerValue != (int)BuiltInCategory.OST_TitleBlocks)
                throw new ToolException("INCOMPATIBLE_TYPE", "El tipo debe pertenecer a cajetines OST_TitleBlocks.");
            result = Transactional(doc, args, request, new { name = args.Text("name"), number = args.Text("number"), titleBlockTypeId = title.IntegerValue }, () => {
                var sheet = ViewSheet.Create(doc, title); sheet.Name = args.Text("name"); sheet.SheetNumber = args.Text("number");
                return ReadItem(doc, sheet);
            }); return true;
        }
        if (name == "place_view_on_sheet")
        {
            var sheet = Need<ViewSheet>(doc, args.Integer("sheetId")); var view = Need<View>(doc, args.Integer("viewId")); var point = PointArg(args, "point");
            if (!(view is ViewSchedule) && !Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id)) throw new ToolException("VIEW_CANNOT_PLACE", "La vista no puede colocarse en este plano.");
            result = Transactional(doc, args, request, new { sheetId = sheet.Id.IntegerValue, viewId = view.Id.IntegerValue, point = args["point"], unit = args.Text("unit", "meters") }, () => {
                Element placed = view is ViewSchedule ? (Element)ScheduleSheetInstance.Create(doc, sheet.Id, view.Id, point) : Viewport.Create(doc, sheet.Id, view.Id, point);
                return ElementInfo(placed);
            }); return true;
        }
        if (name == "create_schedule" || name == "add_schedule_fields")
        {
            var schedule = name == "add_schedule_fields" ? Need<ViewSchedule>(doc, args.Integer("scheduleId")) : null;
            var category = name == "create_schedule" ? new ElementId(CategoryArg(args)) : ElementId.InvalidElementId;
            var selectors = args.ContainsKey("fields") ? args.Array("fields").Cast<string>().ToList() : new List<string>();
            // Existing tables can resolve selectors during preview. New tables expose their available fields after creation.
            if (schedule != null) foreach (var selector in selectors) ResolveScheduleField(doc, schedule, selector);
            result = Transactional(doc, args, request, new { scheduleId = schedule?.Id.IntegerValue, categoryId = category.IntegerValue, name = args.Text("name"), fields = selectors }, () => {
                var table = schedule ?? ViewSchedule.CreateSchedule(doc, category);
                if (name == "create_schedule") table.Name = args.Text("name");
                foreach (var selector in selectors) { CheckDeadline(request); table.Definition.AddField(ResolveScheduleField(doc, table, selector)); }
                return new { elementId = table.Id.IntegerValue, table.Name, fieldCount = table.Definition.GetFieldCount() };
            }); return true;
        }
        if (name == "create_text_note")
        {
            var view = Need<View>(doc, args.Integer("viewId")); var point = PointArg(args, "point");
            var typeId = args.ContainsKey("typeId") ? Need<TextNoteType>(doc, args.Integer("typeId")).Id : doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            result = Transactional(doc, args, request, new { viewId = view.Id.IntegerValue, text = args.Text("text"), typeId = typeId.IntegerValue }, () => ElementInfo(TextNote.Create(doc, view.Id, point, args.Text("text"), typeId)));
            return true;
        }
        if (name == "create_tag")
        {
            var view = Need<View>(doc, args.Integer("viewId")); var element = NeedElement(doc, args.Integer("elementId")); var point = PointArg(args, "point");
            var tagType = args.ContainsKey("tagTypeId") ? Need<FamilySymbol>(doc, args.Integer("tagTypeId")) : null;
            result = Transactional(doc, args, request, new { viewId = view.Id.IntegerValue, elementId = element.Id.IntegerValue, tagTypeId = tagType?.Id.IntegerValue }, () => {
                var tag = tagType != null ? IndependentTag.Create(doc, tagType.Id, view.Id, new Reference(element), args.Boolean("leader"), TagOrientation.Horizontal, point)
                    : IndependentTag.Create(doc, view.Id, new Reference(element), args.Boolean("leader"), TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, point);
                return ElementInfo(tag);
            }); return true;
        }
        if (name == "create_dimension")
        {
            var view = Need<View>(doc, args.Integer("viewId")); var line = Line.CreateBound(PointArg(args, "start"), PointArg(args, "end"));
            var references = new ReferenceArray();
            foreach (var stable in args.Array("references").Cast<string>()) references.Append(Reference.ParseFromStableRepresentation(doc, stable));
            var type = args.ContainsKey("typeId") ? Need<DimensionType>(doc, args.Integer("typeId")) : null;
            result = Transactional(doc, args, request, new { viewId = view.Id.IntegerValue, referenceCount = references.Size }, () => ElementInfo(type == null
                ? doc.Create.NewDimension(view, line, references) : doc.Create.NewDimension(view, line, references, type)));
            return true;
        }
        if (name == "hide_elements_in_view" || name == "override_element_graphics")
        {
            var view = Need<View>(doc, args.Integer("viewId")); var ids = IdList(doc, args);
            if (name == "hide_elements_in_view")
            {
                bool hide = args.Boolean("hide");
                if (hide && ids.Any(id => !NeedElement(doc, id.IntegerValue).CanBeHidden(view))) throw new ToolException("CANNOT_HIDE", "Algun elemento no admite ocultacion en esa vista.");
                result = Transactional(doc, args, request, new { viewId = view.Id.IntegerValue, elementIds = ids.Select(i => i.IntegerValue).ToArray(), hide }, () => {
                    var targets = ids.Where(id => NeedElement(doc, id.IntegerValue).IsHidden(view) != hide).ToList();
                    if (targets.Count > 0) { if (hide) view.HideElements(targets); else view.UnhideElements(targets); }
                    return new { changed = targets.Count };
                }); return true;
            }
            Color? color = null;
            if (args.ContainsKey("color")) { var rgb = args.Array("color"); color = new Color((byte)StrictInteger(rgb[0]), (byte)StrictInteger(rgb[1]), (byte)StrictInteger(rgb[2])); }
            ElementId solidId = ElementId.InvalidElementId;
            if (color != null) using (var patterns = new FilteredElementCollector(doc)) solidId = patterns.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(p => p.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;
            result = Transactional(doc, args, request, args, () => {
                foreach (var id in ids)
                {
                    CheckDeadline(request);
                    var settings = args.Boolean("reset") ? new OverrideGraphicSettings() : view.GetElementOverrides(id);
                    if (!args.Boolean("reset"))
                    {
                        if (color != null) { settings.SetProjectionLineColor(color); settings.SetSurfaceForegroundPatternColor(color); if (solidId != ElementId.InvalidElementId) settings.SetSurfaceForegroundPatternId(solidId); }
                        if (args.ContainsKey("transparency")) settings.SetSurfaceTransparency(args.Integer("transparency"));
                    }
                    view.SetElementOverrides(id, settings);
                }
                return new { updated = ids.Count };
            }); return true;
        }
        return false;
    }

    private static SchedulableField ResolveScheduleField(Document doc, ViewSchedule schedule, string selector)
    {
        int? parameterId = null;
        if (selector.StartsWith("bip:")) parameterId = (int)EnumArg<BuiltInParameter>(selector.Substring(4));
        else if (selector.StartsWith("id:") && int.TryParse(selector.Substring(3), out int id)) parameterId = id;
        else if (!selector.StartsWith("name:")) throw new ToolException("INVALID_FIELD_SELECTOR", "Usa bip:, id: o name: para el campo.");
        var matches = schedule.Definition.GetSchedulableFields().Where(f => parameterId.HasValue ? f.ParameterId.IntegerValue == parameterId.Value : f.GetName(doc) == selector.Substring(5)).ToList();
        if (matches.Count != 1) throw new ToolException("SCHEDULE_FIELD_NOT_UNIQUE", "El campo no existe o es ambiguo: " + selector);
        return matches[0];
    }
}
