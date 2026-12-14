using System.Text.Json;
using RevitMcp.Server;

// Offline tests for the v1.3 modeling features. One partial file per feature:
// ModelingTests.<Feature>.cs. They check catalog schemas and the server gate; Revit behaviour is
// proven live by scripts/validate_<feature>.py.
internal static partial class ModelingTests
{
    internal const string Instance = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    internal const string Document = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    internal static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    internal static JsonElement Schema(string tool) =>
        (ToolCatalog.Find(tool) ?? throw new Exception("Tool missing from catalog: " + tool)).GetProperty("inputSchema");

    /// <summary>Arguments with the routing ids already filled in.</summary>
    internal static Dictionary<string, object?> Args(params (string Key, object? Value)[] values)
    {
        var result = new Dictionary<string, object?> { ["instanceId"] = Instance, ["documentId"] = Document };
        foreach (var (key, value) in values) result[key] = value;
        return result;
    }

    internal static void Accepts(string tool, Dictionary<string, object?> args) =>
        InputValidator.Validate(JsonSerializer.SerializeToElement(args), Schema(tool));

    internal static void Rejects(string tool, Dictionary<string, object?> args, string why)
    {
        bool rejected = false;
        try { InputValidator.Validate(JsonSerializer.SerializeToElement(args), Schema(tool)); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, tool + " accepted invalid input: " + why);
    }

    internal static double[] P(double x, double y, double z = 0) => new[] { x, y, z };
    internal static Dictionary<string, object?> Seg(double[] start, double[] end, double[]? mid = null)
    {
        var segment = new Dictionary<string, object?> { ["start"] = start, ["end"] = end };
        if (mid != null) segment["mid"] = mid;
        return segment;
    }
}
