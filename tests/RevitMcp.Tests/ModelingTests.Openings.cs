internal static partial class ModelingTests
{
    private static List<Dictionary<string, object?>> Square(double size = 1) => new() {
        Seg(P(0, 0), P(size, 0)), Seg(P(size, 0), P(size, size)), Seg(P(size, size), P(0, size)), Seg(P(0, size), P(0, 0)) };

    private static List<Dictionary<string, object?>> Circle() => new() {
        Seg(P(1, 0), P(-1, 0), P(0, 1)), Seg(P(-1, 0), P(1, 0), P(0, -1)) };

    private static Dictionary<string, object?> Write(Dictionary<string, object?> args, bool apply = false)
    {
        args["dryRun"] = !apply;
        if (apply) { args["operationId"] = "11111111-1111-1111-1111-111111111111"; args["expectedRevision"] = 1; }
        return args;
    }

    internal static Task Openings()
    {
        // create_host_opening: single form, arcs, flags.
        Accepts("create_host_opening", Args(("hostId", 10), ("boundary", Square())));
        Accepts("create_host_opening", Args(("hostId", 10), ("boundary", Circle()), ("perpendicular", false), ("unit", "millimeters")));
        Accepts("create_host_opening", Write(Args(("hostId", 10), ("boundary", Square())), apply: true));
        // Batch form.
        var batch = new List<object> {
            new Dictionary<string, object?> { ["hostId"] = 10, ["boundary"] = Square() },
            new Dictionary<string, object?> { ["hostId"] = 11, ["boundary"] = Circle(), ["perpendicular"] = false } };
        Accepts("create_host_opening", Args(("openings", batch)));
        Rejects("create_host_opening", Args(("openings", new List<object>())), "empty batch");
        Rejects("create_host_opening", Args(("openings", Enumerable.Range(1, 51).Select(i =>
            (object)new Dictionary<string, object?> { ["hostId"] = i, ["boundary"] = Square() }).ToList())), "51 openings");
        Rejects("create_host_opening", Args(("openings", new List<object> { new Dictionary<string, object?> { ["hostId"] = 1 } })), "batch item without boundary");
        Rejects("create_host_opening", Args(("openings", new List<object> { new Dictionary<string, object?> { ["hostId"] = 1, ["boundary"] = Square(), ["extra"] = 1 } })), "extra prop in batch item");
        // Invalid single forms.
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", new List<object>())), "empty boundary");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", new List<object> { Seg(P(0, 0), P(1, 0)) })), "single segment boundary");
        Rejects("create_host_opening", Args(("hostId", 0), ("boundary", Square())), "hostId 0");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", Square()), ("perpendicular", "yes")), "perpendicular not boolean");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", Square()), ("unit", "inches")), "bad unit");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", Square()), ("extra", 1)), "extra property");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", new List<object> { Seg(P(0, 0), new[] { 1.0, 2.0 }), Seg(P(1, 2), P(0, 0)) })), "2D point");
        Rejects("create_host_opening", Args(("hostId", 10), ("boundary", Square()), ("operationId", "not a guid!")), "bad operationId");

        // create_shaft_opening.
        Accepts("create_shaft_opening", Args(("bottomLevelId", 5), ("topLevelId", 6), ("boundary", Circle())));
        Accepts("create_shaft_opening", Write(Args(("bottomLevelId", 5), ("topLevelId", 6), ("boundary", Square(2)),
            ("bottomOffset", -0.5), ("topOffset", 0.3), ("unit", "meters")), apply: true));
        Rejects("create_shaft_opening", Args(("topLevelId", 6), ("boundary", Square())), "missing bottomLevelId");
        Rejects("create_shaft_opening", Args(("bottomLevelId", 5), ("boundary", Square())), "missing topLevelId");
        Rejects("create_shaft_opening", Args(("bottomLevelId", 5), ("topLevelId", 6)), "missing boundary");
        Rejects("create_shaft_opening", Args(("bottomLevelId", 5), ("topLevelId", 6), ("boundary", new List<object>())), "empty boundary");
        Rejects("create_shaft_opening", Args(("bottomLevelId", 5), ("topLevelId", 6), ("boundary", Square()), ("topOffset", "alto")), "offset not number");
        Rejects("create_shaft_opening", Args(("bottomLevelId", 5), ("topLevelId", 6), ("boundary", Square()), ("hostId", 1)), "extra property");

        // list_openings (read only, paged).
        Accepts("list_openings", Args());
        Accepts("list_openings", Args(("hostId", 10), ("limit", 50), ("afterId", 100), ("unit", "feet")));
        Rejects("list_openings", Args(("limit", 0)), "limit 0");
        Rejects("list_openings", Args(("limit", 201)), "limit 201");
        Rejects("list_openings", Args(("hostId", -1)), "negative hostId");
        Rejects("list_openings", Args(("dryRun", true)), "read tool must not take dryRun");
        Check(!Schema("list_openings").GetProperty("properties").TryGetProperty("operationId", out _), "list_openings must be read only");
        Check(Schema("create_host_opening").GetProperty("properties").TryGetProperty("expectedRevision", out _), "create_host_opening must be gated");
        return Task.CompletedTask;
    }
}
