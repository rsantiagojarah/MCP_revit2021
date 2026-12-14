using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

// F4: geometry joins (JoinGeometryUtils) and wall end joins (WallUtils).
internal sealed partial class RevitOperations
{
    private object JoinOperation(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        string operation = request.Operation;
        var pairs = ItemList(args, "pairs", 100).Select(p => {
            int a = p.Integer("first"), b = p.Integer("second");
            if (a == b) throw new ToolException("DUPLICATE_ID", "Un par requiere dos elementos distintos.");
            var first = NeedElement(doc, a); var second = NeedElement(doc, b);
            bool joined = JoinGeometryUtils.AreElementsJoined(doc, first, second);
            if (operation == "switch_join_order" && !joined)
                throw new ToolException("NOT_JOINED", "Los elementos " + a + " y " + b + " no estan unidos.");
            string status = operation == "join_geometry" ? (joined ? "skipped_already_joined" : "will_join")
                : operation == "unjoin_geometry" ? (joined ? "will_unjoin" : "skipped_not_joined") : "will_switch";
            return new { First = first, Second = second, Status = status };
        }).ToList();
        var plan = new { pairs = pairs.Select(p => new { first = p.First.Id.IntegerValue, second = p.Second.Id.IntegerValue, status = p.Status }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            var report = new List<object>();
            foreach (var pair in pairs)
            {
                CheckDeadline(request);
                string status = pair.Status;
                if (!status.StartsWith("skipped"))
                {
                    try
                    {
                        if (operation == "join_geometry") JoinGeometryUtils.JoinGeometry(doc, pair.First, pair.Second);
                        else if (operation == "unjoin_geometry") JoinGeometryUtils.UnjoinGeometry(doc, pair.First, pair.Second);
                        else JoinGeometryUtils.SwitchJoinOrder(doc, pair.First, pair.Second);
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                    {
                        throw new ToolException("JOIN_FAILED", "Revit no pudo aplicar " + operation + " a " + pair.First.Id.IntegerValue + " y " + pair.Second.Id.IntegerValue + ": " + ex.Message);
                    }
                    status = status == "will_join" ? "joined" : status == "will_unjoin" ? "unjoined" : "switched";
                }
                bool joinedNow = JoinGeometryUtils.AreElementsJoined(doc, pair.First, pair.Second);
                report.Add(new { first = pair.First.Id.IntegerValue, second = pair.Second.Id.IntegerValue, status, joined = joinedNow,
                    firstCutsSecond = joinedNow ? (bool?)JoinGeometryUtils.IsCuttingElementInJoin(doc, pair.First, pair.Second) : null });
            }
            return new { pairs = report };
        });
    }

    private object GetJoinedElements(Document doc, Dictionary<string, object> args)
    {
        var rows = IdList(doc, args).Select(id => {
            var element = NeedElement(doc, id.IntegerValue);
            var joined = JoinGeometryUtils.GetJoinedElements(doc, element).Select(other => {
                var target = NeedElement(doc, other.IntegerValue);
                return new { elementId = other.IntegerValue, category = target.Category?.Name, name = target.Name,
                    elementCutsJoined = JoinGeometryUtils.IsCuttingElementInJoin(doc, element, target) };
            }).ToArray();
            return new { elementId = id.IntegerValue, joined };
        }).ToArray();
        return new { documentId = sessions.Get(doc).Id, revision = sessions.Get(doc).Revision, elements = rows };
    }

    private object SetWallJoinAllowed(Document doc, Dictionary<string, object> args, BridgeRequest request)
    {
        var walls = IdList(doc, args).Select(id => Need<Wall>(doc, id.IntegerValue)).ToList();
        string end = args.Text("end");
        if (end != "start" && end != "end" && end != "both") throw new ToolException("INVALID_ARGUMENT", "end debe ser start, end o both.");
        bool allowed = args.Boolean("allowed");
        var indexes = end == "start" ? new[] { 0 } : end == "end" ? new[] { 1 } : new[] { 0, 1 };
        var plan = new { allowed, end, walls = walls.Select(w => new { elementId = w.Id.IntegerValue,
            startAllowed = WallUtils.IsWallJoinAllowedAtEnd(w, 0), endAllowed = WallUtils.IsWallJoinAllowedAtEnd(w, 1) }).ToArray() };
        return Transactional(doc, args, request, plan, () => {
            foreach (var wall in walls)
            {
                CheckDeadline(request);
                foreach (int index in indexes)
                {
                    if (allowed) WallUtils.AllowWallJoinAtEnd(wall, index); else WallUtils.DisallowWallJoinAtEnd(wall, index);
                }
            }
            return new { allowed, end, walls = walls.Select(w => new { elementId = w.Id.IntegerValue,
                startAllowed = WallUtils.IsWallJoinAllowedAtEnd(w, 0), endAllowed = WallUtils.IsWallJoinAllowedAtEnd(w, 1) }).ToArray() };
        });
    }
}
