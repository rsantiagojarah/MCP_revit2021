using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private bool TryEdit(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "set_active_view")
        {
            RequireActive(app, doc);
            var view = Need<View>(doc, args.Integer("viewId"));
            if (view.IsTemplate) throw new ToolException("INVALID_VIEW", "No se puede activar una plantilla.");
            result = Effect(doc, args, request, ViewInfo(view), () => { app.ActiveUIDocument.RequestViewChange(view); return new { requestedViewId = view.Id.IntegerValue, asynchronous = true }; });
            return true;
        }
        if (name == "duplicate_type")
        {
            var type = Need<ElementType>(doc, args.Integer("typeId"));
            string newName = args.Text("name");
            result = Transactional(doc, args, request, new { typeId = type.Id.IntegerValue, newName }, () => ElementInfo(type.Duplicate(newName)));
            return true;
        }
        if (name == "rename_elements")
        {
            var changes = args.Array("changes").Cast<Dictionary<string, object>>().Select(c => new { Element = NeedElement(doc, c.Integer("elementId")), Name = c.Text("name") }).ToList();
            if (changes.Select(c => c.Element.Id.IntegerValue).Distinct().Count() != changes.Count) throw new ToolException("DUPLICATE_ID", "Elemento repetido en el lote.");
            result = Transactional(doc, args, request, new { changes = changes.Select(c => new { elementId = c.Element.Id.IntegerValue, previous = c.Element.Name, name = c.Name }).ToArray() }, () => {
                foreach (var change in changes) { CheckDeadline(request); change.Element.Name = change.Name; }
                return ResultElements(doc, changes.Select(c => c.Element.Id));
            }); return true;
        }
        if (!(new[] { "set_selection", "show_elements", "move_elements", "copy_elements", "rotate_elements", "mirror_elements", "delete_elements", "change_element_type", "set_pinned" }).Contains(name)) return false;
        var ids = IdList(doc, args);
        var rawIds = ids.Select(id => id.IntegerValue).ToArray();
        if (name == "set_selection" || name == "show_elements")
        {
            RequireActive(app, doc);
            result = Effect(doc, args, request, new { elementIds = rawIds }, () => {
                if (name == "set_selection") app.ActiveUIDocument.Selection.SetElementIds(ids);
                else app.ActiveUIDocument.ShowElements(ids);
                return new { elementIds = rawIds };
            }); return true;
        }
        if (name == "set_pinned")
        {
            bool pinned = args.Boolean("pinned");
            result = Transactional(doc, args, request, new { elementIds = rawIds, pinned }, () => {
                foreach (var id in ids) { CheckDeadline(request); NeedElement(doc, id.IntegerValue).Pinned = pinned; }
                return new { elementIds = rawIds, pinned };
            }); return true;
        }
        if (name == "delete_elements")
        {
            var related = ids.SelectMany(id => NeedElement(doc, id.IntegerValue).GetDependentElements(null)).Select(id => id.IntegerValue).Distinct().Take(2000).ToArray();
            result = Transactional(doc, args, request, new { requestedElementIds = rawIds, directDependentIds = related, note = "El resultado de Revit determina la cascada definitiva." },
                () => new { deletedElementIds = doc.Delete(ids).Select(id => id.IntegerValue).ToArray() }); return true;
        }
        if (name == "change_element_type")
        {
            var type = Need<ElementType>(doc, args.Integer("typeId"));
            foreach (var id in ids) if (!NeedElement(doc, id.IntegerValue).GetValidTypes().Contains(type.Id))
                throw new ToolException("INCOMPATIBLE_TYPE", "El tipo no es compatible con el elemento " + id.IntegerValue);
            result = Transactional(doc, args, request, new { elementIds = rawIds, typeId = type.Id.IntegerValue }, () => {
                var changed = new List<ElementId>();
                foreach (var id in ids)
                {
                    CheckDeadline(request);
                    var replacement = NeedElement(doc, id.IntegerValue).ChangeTypeId(type.Id);
                    changed.Add(replacement == ElementId.InvalidElementId ? id : replacement);
                }
                return ResultElements(doc, changed);
            }); return true;
        }
        if (name == "move_elements" || name == "copy_elements")
        {
            var translation = PointArg(args, "translation");
            result = Transactional(doc, args, request, new { elementIds = rawIds, translation = args["translation"], unit = args.Text("unit", "meters") }, () => {
                if (name == "copy_elements") return ResultElements(doc, ElementTransformUtils.CopyElements(doc, ids, translation));
                ElementTransformUtils.MoveElements(doc, ids, translation); return ResultElements(doc, ids);
            }); return true;
        }
        if (name == "rotate_elements")
        {
            var axis = Line.CreateBound(PointArg(args, "axisStart"), PointArg(args, "axisEnd"));
            double angle = NumberArg(args, "angleDegrees") * Math.PI / 180;
            result = Transactional(doc, args, request, new { elementIds = rawIds, angleDegrees = NumberArg(args, "angleDegrees") }, () => {
                ElementTransformUtils.RotateElements(doc, ids, axis, angle); return ResultElements(doc, ids);
            }); return true;
        }
        var normal = VectorArg(args, "planeNormal");
        if (normal.GetLength() < 1e-9) throw new ToolException("INVALID_PLANE", "La normal no puede ser cero.");
        var plane = Plane.CreateByNormalAndOrigin(normal.Normalize(), PointArg(args, "planeOrigin"));
        bool copy = args.Boolean("copy");
        result = Transactional(doc, args, request, new { elementIds = rawIds, copy }, () => {
            var targets = copy ? ElementTransformUtils.CopyElements(doc, ids, XYZ.Zero).ToList() : ids;
            ElementTransformUtils.MirrorElements(doc, targets, plane, false);
            return ResultElements(doc, targets);
        }); return true;
    }
}
