internal static partial class ModelingTests
{
    // Offline schema checks for F5. Revit behaviour is proven live by scripts/validate_barandillas.py.
    internal static Task RailingsCurtain()
    {
        var path = new object[] { Seg(P(0, 0), P(4, 0)), Seg(P(4, 0), P(6, 2), P(5.5, 0.5)) };
        var railing = new Dictionary<string, object?> { ["path"] = path, ["levelId"] = 11, ["typeId"] = 22, ["baseOffset"] = 0.1 };
        Accepts("create_railings", Args(("railings", new[] { railing }), ("unit", "meters")));
        Rejects("create_railings", Args(("railings", Array.Empty<object>())), "empty railings");
        Rejects("create_railings", Args(("railings", new[] { new Dictionary<string, object?> { ["path"] = path, ["levelId"] = 11 } })), "missing typeId");
        Rejects("create_railings", Args(("railings", new[] { new Dictionary<string, object?> { ["path"] = Array.Empty<object>(), ["levelId"] = 1, ["typeId"] = 2 } })), "empty path");
        Rejects("create_railings", Args(("railings", new[] { new Dictionary<string, object?> { ["path"] = new object[] { Seg(P(0, 0), new double[] { 1, 2 }) }, ["levelId"] = 1, ["typeId"] = 2 } })), "bad point");
        Rejects("create_railings", Args(("railings", new[] { railing }), ("unit", "yards")), "bad unit");

        Accepts("create_stair_railings", Args(("stairsIds", new[] { 5, 6 }), ("typeId", 22), ("placement", "Treads")));
        Accepts("create_stair_railings", Args(("stairsIds", new[] { 5 }), ("typeId", 22), ("placement", "Stringer")));
        Rejects("create_stair_railings", Args(("stairsIds", new[] { 5 }), ("typeId", 22), ("placement", "Left")), "bad placement");
        Rejects("create_stair_railings", Args(("stairsIds", Array.Empty<int>()), ("typeId", 22), ("placement", "Treads")), "no stairs");
        Rejects("create_stair_railings", Args(("stairsIds", new[] { 5 }), ("placement", "Treads")), "missing typeId");

        var segments = new object[] { Seg(P(0, 0), P(5, 0)), Seg(P(5, 0), P(8, 3), P(7.5, 1)) };
        Accepts("create_curtain_walls", Args(("segments", segments), ("levelId", 11), ("wallTypeId", 33), ("height", 3.0), ("baseOffset", 0.0)));
        Rejects("create_curtain_walls", Args(("segments", segments), ("levelId", 11), ("wallTypeId", 33)), "missing height");
        Rejects("create_curtain_walls", Args(("segments", segments), ("levelId", 11), ("wallTypeId", 33), ("height", 0)), "zero height");
        Rejects("create_curtain_walls", Args(("segments", Array.Empty<object>()), ("levelId", 11), ("wallTypeId", 33), ("height", 3)), "no segments");

        Accepts("get_curtain_grid", Args(("wallId", 7)));
        Rejects("get_curtain_grid", Args(("wallId", 0)), "id zero");
        Rejects("get_curtain_grid", Args(), "missing wallId");

        Accepts("add_curtain_grid_lines", Args(("wallId", 7), ("horizontalOffsets", new[] { 1.0, 2.0 }), ("verticalOffsets", new[] { 1.5 })));
        Accepts("add_curtain_grid_lines", Args(("wallId", 7), ("verticalOffsets", new[] { 1.5 })));
        Rejects("add_curtain_grid_lines", Args(("wallId", 7), ("horizontalOffsets", new[] { -1.0 })), "negative offset");
        Rejects("add_curtain_grid_lines", Args(("wallId", 7), ("horizontalOffsets", Array.Empty<double>())), "empty offsets");
        Rejects("add_curtain_grid_lines", Args(("horizontalOffsets", new[] { 1.0 })), "missing wallId");

        Accepts("add_mullions", Args(("wallId", 7), ("mullionTypeId", 44)));
        Accepts("add_mullions", Args(("wallId", 7), ("mullionTypeId", 44), ("gridLineIds", new[] { 8, 9 })));
        Rejects("add_mullions", Args(("wallId", 7)), "missing mullionTypeId");
        Rejects("add_mullions", Args(("wallId", 7), ("mullionTypeId", 44), ("gridLineIds", Array.Empty<int>())), "empty gridLineIds");

        Accepts("set_curtain_panel_type", Args(("wallId", 7), ("panelTypeId", 55)));
        Accepts("set_curtain_panel_type", Args(("wallId", 7), ("panelTypeId", 55), ("panelIds", new[] { 1, 2 })));
        Rejects("set_curtain_panel_type", Args(("wallId", 7)), "missing panelTypeId");

        foreach (var tool in new[] { "create_railings", "create_stair_railings", "create_curtain_walls", "add_curtain_grid_lines", "add_mullions", "set_curtain_panel_type" })
        {
            var properties = Schema(tool).GetProperty("properties");
            Check(properties.TryGetProperty("dryRun", out _) && properties.TryGetProperty("operationId", out _) && properties.TryGetProperty("expectedRevision", out _), tool + " is not gated");
        }
        Check(!Schema("get_curtain_grid").GetProperty("properties").TryGetProperty("dryRun", out _), "get_curtain_grid must be read-only");
        return Task.CompletedTask;
    }
}
