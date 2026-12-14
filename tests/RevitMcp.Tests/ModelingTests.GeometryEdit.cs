internal static partial class ModelingTests
{
    internal static Task GeometryEdit()
    {
        var line = Seg(P(0, 0), P(5, 0));
        var arc = Seg(P(0, 0), P(4, 0), P(2, 1));
        var control = new (string, object?)[] { ("dryRun", false), ("operationId", Guid.NewGuid().ToString()), ("expectedRevision", 1) };

        // set_location_curve
        Accepts("set_location_curve", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10, ["segment"] = line } })));
        Accepts("set_location_curve", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10, ["segment"] = arc } }), ("unit", "millimeters")));
        Rejects("set_location_curve", Args(("items", Array.Empty<object>())), "empty items");
        Rejects("set_location_curve", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10 } })), "missing segment");
        Rejects("set_location_curve", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 0, ["segment"] = line } })), "id 0");
        Rejects("set_location_curve", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 1, ["segment"] = Seg(P(0, 0), new[] { 1.0, 2.0 }) } })), "bad point");
        Rejects("set_location_curve", Args(("items", Enumerable.Range(1, 101).Select(i => new Dictionary<string, object?> { ["elementId"] = i, ["segment"] = line }).ToArray())), "101 items");

        // split_elements
        Accepts("split_elements", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10, ["point"] = P(2, 0) } })));
        Rejects("split_elements", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10 } })), "missing point");
        Rejects("split_elements", Args(("items", new[] { new Dictionary<string, object?> { ["elementId"] = 10, ["point"] = new[] { 1.0 } } })), "short point");
        Rejects("split_elements", Args(), "missing items");

        // trim_extend_corner and joins share the pair shape
        var pairs = new[] { new Dictionary<string, object?> { ["first"] = 1, ["second"] = 2 } };
        foreach (var tool in new[] { "trim_extend_corner", "join_geometry", "unjoin_geometry", "switch_join_order" })
        {
            Accepts(tool, Args(("pairs", pairs)));
            Rejects(tool, Args(("pairs", Array.Empty<object>())), tool + " empty pairs");
            Rejects(tool, Args(("pairs", new[] { new Dictionary<string, object?> { ["first"] = 1 } })), tool + " missing second");
            Rejects(tool, Args(("pairs", new[] { new Dictionary<string, object?> { ["first"] = 1, ["second"] = 2, ["extra"] = 3 } })), tool + " unknown key");
        }
        Rejects("trim_extend_corner", Args(("pairs", Enumerable.Range(1, 51).Select(i => new Dictionary<string, object?> { ["first"] = i, ["second"] = i + 1 }).ToArray())), "51 pairs");

        // get_joined_elements is read-only
        Accepts("get_joined_elements", Args(("elementIds", new[] { 1, 2 })));
        Rejects("get_joined_elements", Args(("elementIds", Array.Empty<int>())), "empty ids");
        Check(!Schema("get_joined_elements").GetProperty("properties").TryGetProperty("dryRun", out _), "get_joined_elements must not have dryRun");

        // set_wall_join_allowed
        foreach (var end in new[] { "start", "end", "both" }) Accepts("set_wall_join_allowed", Args(("elementIds", new[] { 3 }), ("end", end), ("allowed", true)));
        Rejects("set_wall_join_allowed", Args(("elementIds", new[] { 3 }), ("end", "middle"), ("allowed", true)), "bad end");
        Rejects("set_wall_join_allowed", Args(("elementIds", new[] { 3 }), ("end", "both")), "missing allowed");
        Rejects("set_wall_join_allowed", Args(("elementIds", new[] { 3 }), ("end", "both"), ("allowed", "yes")), "allowed not bool");

        // every mutation is gated
        foreach (var tool in new[] { "set_location_curve", "split_elements", "trim_extend_corner", "join_geometry", "unjoin_geometry", "switch_join_order", "set_wall_join_allowed" })
        {
            var props = Schema(tool).GetProperty("properties");
            Check(props.TryGetProperty("dryRun", out _) && props.TryGetProperty("operationId", out _) && props.TryGetProperty("expectedRevision", out _), tool + " is not gated");
            Check(!RevitMcp.Server.ToolCatalog.Find(tool)!.Value.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean(), tool + " must not be read-only");
        }
        return Task.CompletedTask;
    }
}
