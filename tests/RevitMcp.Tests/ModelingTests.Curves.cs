internal static partial class ModelingTests
{
    internal static Task Curves()
    {
        var line = Seg(P(0, 0), P(5, 0));
        var arc = Seg(P(0, 0), P(10, 0), P(5, 5));
        var arcs = new[] { line, arc };

        // Segments with and without mid, in every tool that draws segments.
        Accepts("create_walls", Args(("segments", arcs), ("levelId", 1), ("wallTypeId", 2), ("height", 3)));
        Accepts("create_beams", Args(("segments", arcs), ("symbolId", 1), ("levelId", 2)));
        Accepts("create_grids", Args(("segments", arcs)));
        Accepts("create_model_lines", Args(("segments", arcs)));
        Accepts("create_detail_lines", Args(("segments", arcs), ("viewId", 3)));

        // Bad segments are rejected.
        foreach (var tool in new[] { "create_grids", "create_model_lines" })
        {
            Rejects(tool, Args(("segments", new[] { Seg(P(0, 0), P(1, 0), new[] { 1.0, 2.0 }) })), tool + " mid with 2 coords");
            Rejects(tool, Args(("segments", new[] { new Dictionary<string, object?> { ["start"] = P(0, 0), ["end"] = P(1, 0), ["radius"] = 3 } })), tool + " extra property");
            Rejects(tool, Args(("segments", new[] { new Dictionary<string, object?> { ["start"] = P(0, 0), ["mid"] = P(1, 1) } })), tool + " missing end");
            Rejects(tool, Args(("segments", Array.Empty<object>())), tool + " empty segments");
        }
        Rejects("create_walls", Args(("segments", new[] { Seg(P(0, 0), P(1, 0), new[] { 1.0 }) }), ("levelId", 1), ("wallTypeId", 2), ("height", 3)), "wall mid with 1 coord");

        // Floor and roof: points form and boundary form, both optional individually.
        var square = new[] { P(0, 0), P(4, 0), P(4, 4), P(0, 4) };
        var boundary = new[] { Seg(P(0, 0), P(4, 0)), Seg(P(4, 0), P(4, 4)), Seg(P(4, 4), P(0, 0), P(4, 0.5)) };
        foreach (var tool in new[] { "create_floor", "create_roof" })
        {
            Accepts(tool, Args(("points", square), ("levelId", 1), ("typeId", 2)));
            Accepts(tool, Args(("boundary", boundary), ("levelId", 1), ("typeId", 2)));
            Rejects(tool, Args(("boundary", Array.Empty<object>()), ("levelId", 1), ("typeId", 2)), tool + " empty boundary");
            Rejects(tool, Args(("boundary", new[] { line }), ("levelId", 1), ("typeId", 2)), tool + " boundary with one segment");
            Rejects(tool, Args(("boundary", new[] { Seg(P(0, 0), P(1, 0), new[] { 1.0, 1.0 }), line }), ("levelId", 1), ("typeId", 2)), tool + " boundary mid with 2 coords");
            Rejects(tool, Args(("points", square)), tool + " missing levelId and typeId");
        }
        return Task.CompletedTask;
    }
}
