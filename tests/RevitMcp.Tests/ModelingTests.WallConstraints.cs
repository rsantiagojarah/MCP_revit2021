internal static partial class ModelingTests
{
    private static Dictionary<string, object?> Walls(params (string Key, object? Value)[] values)
    {
        var all = new List<(string, object?)> { ("elementIds", new[] { 10, 11 }), ("dryRun", true) };
        all.AddRange(values);
        return Args(all.ToArray());
    }

    internal static Task WallConstraints()
    {
        var create = new[] { ("segments", (object?)new[] { Seg(P(0, 0), P(4, 0)) }), ("levelId", 5), ("wallTypeId", 6), ("height", 2.7) };
        Accepts("create_walls", Args(create.Append(("topLevelId", (object?)7)).Append(("topOffset", -0.5)).ToArray()));
        Accepts("create_walls", Args(create));
        Rejects("create_walls", Args(create.Append(("topLevelId", (object?)0)).ToArray()), "topLevelId 0");
        Rejects("create_walls", Args(create.Append(("topOffset", (object?)"1")).ToArray()), "topOffset as text");
        Rejects("create_walls", Args(create.Where(p => p.Item1 != "height").ToArray()), "height still required");

        Accepts("set_wall_constraints", Walls(("topLevelId", 7), ("topOffset", 0.2), ("baseLevelId", 5), ("baseOffset", 0), ("unit", "meters")));
        Accepts("set_wall_constraints", Walls(("topConstraint", "unconnected"), ("unconnectedHeight", 3.0)));
        Accepts("set_wall_constraints", Walls(("topConstraint", "level")));
        Rejects("set_wall_constraints", Walls(("topConstraint", "attached")), "unknown topConstraint");
        Rejects("set_wall_constraints", Walls(("unconnectedHeight", 0)), "zero height");
        Rejects("set_wall_constraints", Walls(("baseLevelId", 0)), "level id 0");
        Rejects("set_wall_constraints", Walls(("baseOffset", "x")), "offset as text");
        Rejects("set_wall_constraints", Walls(("unit", "inches")), "unknown unit");
        Rejects("set_wall_constraints", Walls(("bogus", 1)), "unknown property");
        Rejects("set_wall_constraints", Args(("dryRun", true)), "elementIds required");
        Rejects("set_wall_constraints", Args(("elementIds", new int[0]), ("dryRun", true)), "empty elementIds");
        Rejects("set_wall_constraints", Args(("elementIds", Enumerable.Range(1, 201).ToArray()), ("dryRun", true)), "more than 200 ids");

        Accepts("get_wall_constraints", Args(("elementIds", new[] { 10 }), ("unit", "millimeters")));
        Rejects("get_wall_constraints", Args(("elementIds", new int[0])), "empty elementIds");
        Rejects("get_wall_constraints", Args(("elementIds", new[] { 10 }), ("dryRun", false)), "read tool has no dryRun");

        Check(Schema("set_wall_constraints").GetProperty("properties").TryGetProperty("operationId", out _), "set_wall_constraints must be gated by operationId");
        Check(!Schema("get_wall_constraints").GetProperty("properties").TryGetProperty("operationId", out _), "get_wall_constraints must be read-only");
        return Task.CompletedTask;
    }
}
