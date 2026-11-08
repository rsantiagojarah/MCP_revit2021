using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private bool TryRead(UIApplication app, Document doc, Dictionary<string, object> args, string name, out object? result)
    {
        result = null;
        switch (name)
        {
            case "get_active_view":
                RequireActive(app, doc);
                result = ViewInfo(app.ActiveUIDocument.ActiveView); return true;
            case "get_units":
                var units = doc.GetUnits();
                result = new { units = new[] { SpecTypeId.Length, SpecTypeId.Area, SpecTypeId.Volume, SpecTypeId.Angle }.Select(spec => new {
                    specId = spec.TypeId, unitId = units.GetFormatOptions(spec).GetUnitTypeId().TypeId, accuracy = units.GetFormatOptions(spec).Accuracy }).ToArray() }; return true;
            case "list_categories":
                var categories = doc.Settings.Categories.Cast<Category>().Where(c => Math.Abs((long)c.Id.IntegerValue) > args.Integer("afterId"))
                    .OrderBy(c => Math.Abs((long)c.Id.IntegerValue)).ToList();
                int catLimit = args.Bounded("limit", 100, 1, 200);
                result = new { categories = categories.Take(catLimit).Select(c => new { categoryId = c.Id.IntegerValue, name = c.Name,
                    builtInCategory = Enum.GetName(typeof(BuiltInCategory), c.Id.IntegerValue), categoryType = c.CategoryType.ToString(), allowsBoundParameters = c.AllowsBoundParameters }).ToArray(),
                    hasMore = categories.Count > catLimit, nextAfterId = categories.Count > catLimit ? (long?)Math.Abs((long)categories[catLimit - 1].Id.IntegerValue) : null }; return true;
            case "list_worksets":
                if (!doc.IsWorkshared) { result = new { worksets = new object[0], isWorkshared = false }; return true; }
                using (var worksets = new FilteredWorksetCollector(doc))
                {
                    int limit = args.Bounded("limit", 100, 1, 200), after = args.Integer("afterId");
                    var items = worksets.OfKind(WorksetKind.UserWorkset).Where(w => w.Id.IntegerValue > after).OrderBy(w => w.Id.IntegerValue).Take(limit + 1).ToList();
                    result = new { worksets = items.Take(limit).Select(w => new { worksetId = w.Id.IntegerValue, w.Name, w.IsOpen, w.IsEditable, w.Owner }).ToArray(),
                        isWorkshared = true, hasMore = items.Count > limit, nextAfterId = items.Count > limit ? (int?)items[limit - 1].Id.IntegerValue : null };
                    return true;
                }
            case "get_warnings":
                int warningOffset = args.Integer("afterId"), warningLimit = args.Bounded("limit", 100, 1, 200);
                var warnings = doc.GetWarnings().Skip(warningOffset).Take(warningLimit + 1).ToList();
                result = new { warnings = warnings.Take(warningLimit).Select(w => new { description = w.GetDescriptionText(), severity = w.GetSeverity().ToString(),
                    elementIds = w.GetFailingElements().Select(id => id.IntegerValue).ToArray(), additionalElementIds = w.GetAdditionalElements().Select(id => id.IntegerValue).ToArray() }).ToArray(),
                    hasMore = warnings.Count > warningLimit, nextAfterId = warnings.Count > warningLimit ? (int?)(warningOffset + warningLimit) : null }; return true;
            case "get_element_details":
                var unit = CoordinateUnit(args);
                result = new { unit = args.Text("unit", "meters"), elements = IdList(doc, args).Select(id => ElementDetails(doc, NeedElement(doc, id.IntegerValue), unit)).ToArray() }; return true;
            case "list_element_parameters":
                var parameterRows = new List<object>();
                int parameterCount = 0;
                foreach (var id in IdList(doc, args))
                {
                    var element = NeedElement(doc, id.IntegerValue);
                    var parameters = new List<object>();
                    foreach (Parameter parameter in element.Parameters)
                    {
                        if (++parameterCount > 2000) throw new ToolException("RESULT_LIMIT", "Mas de 2000 parametros; reduce elementIds.");
                        string selector = parameter.IsShared ? "guid:" + parameter.GUID : "id:" + parameter.Id.IntegerValue;
                        if (parameter.Id.IntegerValue < 0 && Enum.IsDefined(typeof(BuiltInParameter), parameter.Id.IntegerValue)) selector = "bip:" + (BuiltInParameter)parameter.Id.IntegerValue;
                        parameters.Add(ParameterInfo(parameter, selector));
                    }
                    parameterRows.Add(new { elementId = id.IntegerValue, parameters });
                }
                result = new { elements = parameterRows }; return true;
            case "get_geometry_summary":
                result = new { elements = IdList(doc, args).Select(id => GeometrySummary(doc, NeedElement(doc, id.IntegerValue), args.Boolean("includeReferences"))).ToArray() }; return true;
            case "get_connectors":
                var connectorUnit = CoordinateUnit(args);
                result = new { unit = args.Text("unit", "meters"), elements = IdList(doc, args).Select(id => new { elementId = id.IntegerValue,
                    connectors = ConnectorItems(NeedElement(doc, id.IntegerValue), connectorUnit).ToArray() }).ToArray() }; return true;
            case "list_mep_types":
                bool pipe = args.Text("kind") == "pipe";
                bool electrical = args.Text("kind") == "cable_tray" || args.Text("kind") == "conduit";
                using (var curves = new FilteredElementCollector(doc))
                using (var systems = new FilteredElementCollector(doc))
                {
                    var curveClass = electrical ? args.Text("kind") == "cable_tray" ? typeof(CableTrayType) : typeof(ConduitType) : pipe ? typeof(PipeType) : typeof(DuctType);
                    result = new { types = curves.OfClass(curveClass).Select(MepTypeInfo).ToArray(),
                        systems = (electrical ? Enumerable.Empty<Element>() : systems.OfClass(pipe ? typeof(PipingSystemType) : typeof(MechanicalSystemType))).Select(e => new { elementId = e.Id.IntegerValue, e.Name,
                            classification = pipe ? ((PipingSystemType)e).SystemClassification.ToString() : ((MechanicalSystemType)e).SystemClassification.ToString() }).ToArray() };
                    return true;
                }
            case "get_schedule_fields":
                var schedule = Need<ViewSchedule>(doc, args.Integer("scheduleId"));
                var definition = schedule.Definition;
                result = new { scheduleId = schedule.Id.IntegerValue, fields = definition.GetFieldOrder().Select(id => {
                    var field = definition.GetField(id); return new { fieldId = id.IntegerValue, parameterId = field.ParameterId.IntegerValue,
                          name = field.GetName(), heading = field.ColumnHeading, hidden = field.IsHidden, canTotal = field.CanTotal(), displayType = field.DisplayType.ToString(), specTypeId = field.GetSpecTypeId().TypeId }; }).ToArray(),
                    available = definition.GetSchedulableFields().Select(f => new { parameterId = f.ParameterId.IntegerValue, name = f.GetName(doc), fieldType = f.FieldType.ToString() }).ToArray() }; return true;
        }

        Type? elementClass = name switch { "list_levels" => typeof(Level), "list_grids" => typeof(Grid), "list_views" => typeof(View),
            "list_sheets" => typeof(ViewSheet), "list_families" => typeof(Family), "list_materials" => typeof(Material), "list_links" => typeof(RevitLinkInstance),
            "list_rooms" => typeof(SpatialElement), "list_spaces" => typeof(SpatialElement), "list_electrical_circuits" => typeof(ElectricalSystem), _ => null };
        if (elementClass == null) return false;
        using (var collector = new FilteredElementCollector(doc))
        {
            IEnumerable<Element> elements = collector.OfClass(elementClass);
            if (name == "list_rooms") elements = elements.Where(e => e is Room);
            if (name == "list_spaces") elements = elements.Where(e => e is Space);
            if (name == "list_views")
            {
                string viewType = args.Text("viewType"), contains = args.Text("nameContains");
                ViewType? filterType = viewType.Length > 0 ? EnumArg<ViewType>(viewType) : (ViewType?)null;
                elements = elements.Cast<View>().Where(v => (!filterType.HasValue || v.ViewType == filterType) &&
                    (!args.ContainsKey("isTemplate") || v.IsTemplate == args.Boolean("isTemplate")) && (contains.Length == 0 || v.Name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            int limit = args.Bounded("limit", 100, 1, 200), after = args.Integer("afterId");
            var page = elements.Where(e => e.Id.IntegerValue > after).OrderBy(e => e.Id.IntegerValue).Take(limit + 1).ToList();
            result = new { documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision,
                items = page.Take(limit).Select(e => ReadItem(doc, e)).ToArray(), hasMore = page.Count > limit,
                nextAfterId = page.Count > limit ? (int?)page[limit - 1].Id.IntegerValue : null };
            return true;
        }
    }

    private static object ReadItem(Document doc, Element element)
    {
        if (element is Level level) return new { elementId = level.Id.IntegerValue, level.Name, elevation = UnitUtils.ConvertFromInternalUnits(level.Elevation, UnitTypeId.Meters), unit = "meters" };
        if (element is SpatialElement spatial) return new { elementId = spatial.Id.IntegerValue, spatial.Name, levelId = spatial.LevelId.IntegerValue,
            number = spatial is Room room ? room.Number : spatial is Space space ? space.Number : "", areaSquareMeters = UnitUtils.ConvertFromInternalUnits(spatial is Room r ? r.Area : spatial is Space s ? s.Area : 0, UnitTypeId.SquareMeters) };
        if (element is ElectricalSystem circuit) return new { elementId = circuit.Id.IntegerValue, circuit.Name, number = circuit.CircuitNumber,
            systemType = circuit.SystemType.ToString(), panelId = circuit.BaseEquipment?.Id.IntegerValue, memberIds = circuit.Elements.Cast<Element>().Select(e => e.Id.IntegerValue).ToArray() };
        if (element is Grid grid) return new { elementId = grid.Id.IntegerValue, grid.Name, isCurved = grid.IsCurved,
            start = Coordinates(grid.Curve.GetEndPoint(0), UnitTypeId.Meters), end = Coordinates(grid.Curve.GetEndPoint(1), UnitTypeId.Meters), unit = "meters" };
        if (element is ViewSheet sheet) return new { elementId = sheet.Id.IntegerValue, sheet.Name, number = sheet.SheetNumber,
            viewIds = sheet.GetAllPlacedViews().Select(id => id.IntegerValue).ToArray() };
        if (element is View view) return ViewInfo(view);
        if (element is Family family) return new { elementId = family.Id.IntegerValue, family.Name, placementType = family.FamilyPlacementType.ToString(),
            symbolIds = family.GetFamilySymbolIds().Select(id => id.IntegerValue).ToArray(), family.IsInPlace };
        if (element is Material material) return new { elementId = material.Id.IntegerValue, material.Name, materialClass = material.MaterialClass,
            color = new[] { material.Color.Red, material.Color.Green, material.Color.Blue }, transparency = material.Transparency };
        if (element is RevitLinkInstance link) return new { elementId = link.Id.IntegerValue, link.Name,
            loaded = link.GetLinkDocument() != null, linkedTitle = link.GetLinkDocument()?.Title, linkedPath = link.GetLinkDocument()?.PathName,
            originMeters = Coordinates(link.GetTotalTransform().Origin, UnitTypeId.Meters) };
        return ElementInfo(element);
    }

    private static object ViewInfo(View view) => new { elementId = view.Id.IntegerValue, view.Name, viewType = view.ViewType.ToString(),
        isTemplate = view.IsTemplate, templateId = view.ViewTemplateId.IntegerValue, scale = view.Scale,
        levelId = view.GenLevel?.Id.IntegerValue, canPrint = view.CanBePrinted };

    private static object ElementDetails(Document doc, Element element, ForgeTypeId unit)
    {
        object? location = null;
        if (element.Location is LocationPoint point) location = new { point = Coordinates(point.Point, unit), rotationRadians = point.Rotation };
        if (element.Location is LocationCurve curve) location = new { start = Coordinates(curve.Curve.GetEndPoint(0), unit), end = Coordinates(curve.Curve.GetEndPoint(1), unit), curveType = curve.Curve.GetType().Name };
        var box = element.get_BoundingBox(null);
        object? boundingBox = box == null ? null : new { min = Coordinates(box.Transform.OfPoint(box.Min), unit), max = Coordinates(box.Transform.OfPoint(box.Max), unit) };
        string? reference = null;
        try { reference = new Reference(element).ConvertToStableRepresentation(doc); } catch (Exception) { }
        return new { elementId = element.Id.IntegerValue, element.UniqueId, element.Name, className = element.GetType().Name,
            categoryId = element.Category?.Id.IntegerValue, typeId = element.GetTypeId().IntegerValue, levelId = element.LevelId.IntegerValue,
            groupId = element.GroupId.IntegerValue, pinned = element.Pinned, location, boundingBox, reference };
    }

    private static object GeometrySummary(Document doc, Element element, bool references)
    {
        int solids = 0, faces = 0;
        double volume = 0, area = 0;
        var faceReferences = new List<string>();
        var planarFaces = new List<object>();
        bool truncated = false;
        void Walk(GeometryElement? geometry, int depth)
        {
            if (geometry == null) return;
            if (depth > 5) { truncated = true; return; }
            foreach (GeometryObject item in geometry)
            {
                if (solids >= 100) { truncated = true; return; }
                if (item is GeometryInstance instance) { Walk(instance.GetSymbolGeometry(), depth + 1); continue; }
                if (!(item is Solid solid) || solid.Faces.Size == 0) continue;
                solids++; faces += solid.Faces.Size; volume += Math.Abs(solid.Volume); area += solid.SurfaceArea;
                if (references) foreach (Face face in solid.Faces)
                {
                    if (faceReferences.Count >= 200) { truncated = true; break; }
                    if (face.Reference != null)
                    {
                        string stable = face.Reference.ConvertToStableRepresentation(doc); faceReferences.Add(stable);
                        if (face is PlanarFace planar) planarFaces.Add(new { reference = stable, originMeters = Coordinates(planar.Origin, UnitTypeId.Meters), normal = new[] { planar.FaceNormal.X, planar.FaceNormal.Y, planar.FaceNormal.Z } });
                    }
                }
            }
        }
        Walk(element.get_Geometry(new Options { ComputeReferences = references, DetailLevel = ViewDetailLevel.Fine }), 0);
        return new { elementId = element.Id.IntegerValue, solids, faces,
            volumeCubicMeters = UnitUtils.ConvertFromInternalUnits(volume, UnitTypeId.CubicMeters),
            surfaceSquareMeters = UnitUtils.ConvertFromInternalUnits(area, UnitTypeId.SquareMeters), faceReferences, planarFaces, truncated };
    }

    private static IEnumerable<object> ConnectorItems(Element element, ForgeTypeId unit)
    {
        var manager = ConnectorManagerFor(element);
        if (manager == null) yield break;
        foreach (Connector connector in manager.Connectors)
        {
            if (connector.ConnectorType == ConnectorType.Logical) continue;
            var refs = connector.AllRefs.Cast<Connector>().Where(c => c.Owner.Id != element.Id).Select(c => new { elementId = c.Owner.Id.IntegerValue, connectorId = c.Id }).ToArray();
            yield return new { connectorId = connector.Id, connectorType = connector.ConnectorType.ToString(), domain = connector.Domain.ToString(),
                shape = connector.Shape.ToString(), origin = Coordinates(connector.Origin, unit), direction = new[] { connector.CoordinateSystem.BasisZ.X, connector.CoordinateSystem.BasisZ.Y, connector.CoordinateSystem.BasisZ.Z },
                connectedTo = refs };
        }
    }

    private static object MepTypeInfo(Element element)
    {
        RoutingPreferenceManager? manager = element is PipeType pipe ? pipe.RoutingPreferenceManager : element is DuctType duct ? duct.RoutingPreferenceManager : null;
        var rules = new Dictionary<string, int[]>();
        if (manager != null) foreach (var group in new[] { RoutingPreferenceRuleGroupType.Elbows, RoutingPreferenceRuleGroupType.Unions, RoutingPreferenceRuleGroupType.Transitions, RoutingPreferenceRuleGroupType.Junctions })
            rules[group.ToString()] = Enumerable.Range(0, manager.GetNumberOfRules(group)).Select(i => manager.GetRule(group, i).MEPPartId.IntegerValue).ToArray();
        return new { elementId = element.Id.IntegerValue, name = element.Name, className = element.GetType().Name, routingRules = rules };
    }
}
