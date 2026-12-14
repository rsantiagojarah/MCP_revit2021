internal static partial class ModelingTests
{
    internal static Task FamilyForms()
    {
        var circle = new[] { Seg(P(1, 0), P(-1, 0), P(0, 1)), Seg(P(-1, 0), P(1, 0), P(0, -1)) };
        Accepts("create_family_extrusion", Args(("boundary", circle), ("depth", 1.0), ("isSolid", true)));
        Accepts("create_family_extrusion", Args(("points", new[] { P(0, 0), P(1, 0), P(1, 1) }), ("depth", 1.0), ("isSolid", true)));
        Rejects("create_family_extrusion", Args(("boundary", new[] { Seg(P(0, 0), P(1, 0)) }), ("depth", 1.0), ("isSolid", true)), "boundary with one segment");
        Accepts("create_family_extrusion", Args(("boundary", circle), ("depth", 1.0), ("isSolid", true), ("plane", "XZ")));
        Accepts("create_family_extrusion", Args(("boundary", circle), ("depth", 1.0), ("isSolid", true), ("plane", "YZ")));
        Rejects("create_family_extrusion", Args(("boundary", circle), ("depth", 1.0), ("isSolid", true), ("plane", "ZZ")), "unknown plane");

        var half = new[] { Seg(P(0, 0, -1), P(0, 0, 1), P(1, 0, 0)), Seg(P(0, 0, 1), P(0, 0, -1)) };
        Accepts("create_family_revolution", Args(("profile", half), ("axisStart", P(0, 0, -1)), ("axisEnd", P(0, 0, 1)), ("startAngle", 0.0), ("endAngle", 360.0)));
        Rejects("create_family_revolution", Args(("profile", half), ("axisStart", P(0, 0, -1))), "missing axisEnd");
        Rejects("create_family_revolution", Args(("profile", half), ("axisStart", P(0, 0)), ("axisEnd", P(0, 0, 1)), ("endAngle", 400.0)), "angle above 360");

        Accepts("create_family_blend", Args(("bottom", circle), ("top", circle), ("height", 0.5), ("offset", 1.0)));
        Rejects("create_family_blend", Args(("bottom", circle), ("top", circle)), "missing height");
        Accepts("create_family_blend", Args(("bottom", circle), ("top", circle), ("height", 0.5), ("plane", "YZ")));
        Rejects("create_family_blend", Args(("bottom", circle), ("top", circle), ("height", 0.5), ("plane", "XX")), "unknown blend plane");
        Rejects("create_family_blend", Args(("bottom", circle), ("top", circle), ("height", 0.0)), "zero height");

        Accepts("create_family_sweep", Args(("path", new[] { Seg(P(0, 0), P(2, 0), P(1, 1)) }), ("profile", circle), ("profileLocationIndex", 0)));
        Rejects("create_family_sweep", Args(("path", Array.Empty<object>()), ("profile", circle)), "empty path");
        Rejects("create_family_sweep", Args(("path", new[] { Seg(P(0, 0), P(2, 0)) }), ("profile", circle), ("extra", 1)), "unknown property");
        foreach (var tool in new[] { "create_family_revolution", "create_family_blend", "create_family_sweep" })
            Check(Schema(tool).GetProperty("properties").GetProperty("dryRun").GetProperty("default").GetBoolean(), tool + " must default to dryRun");
        return Task.CompletedTask;
    }
}
