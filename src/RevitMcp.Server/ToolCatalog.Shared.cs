using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Schema building blocks shared by every catalog file. Feature files (ToolCatalog.<Feature>.cs)
// register their tools with AddTool so identity, dryRun and revision rules stay uniform.
public static partial class ToolCatalog
{
    private static void AddTool(List<JsonElement> tools, string name, string description, JsonObject? extra = null,
        string[]? required = null, bool write = false, bool global = false, bool paged = false)
    {
        var properties = new JsonObject { ["instanceId"] = Text("Instancia devuelta por list_revit_instances.", 32, "^[a-f0-9]{32}$") };
        var needed = new List<string> { "instanceId" };
        if (!global)
        {
            properties["documentId"] = Text("Documento de sesion devuelto por list_documents.", 32, "^[a-f0-9]{32}$");
            needed.Add("documentId");
            properties["expectedRevision"] = Integer(0, int.MaxValue, "Obligatoria para aplicar cambios; usar la revision de la previsualizacion.");
        }
        if (paged)
        {
            properties["limit"] = Integer(1, 200, "Limite de pagina; predeterminado 100.");
            properties["afterId"] = Integer(0, int.MaxValue, "Cursor de la pagina anterior.");
        }
        if (write)
        {
            properties["operationId"] = Text("GUID unico para aplicar y recuperar el resultado sin duplicar efectos.", 36, "^[a-fA-F0-9-]{32,36}$");
            properties["dryRun"] = new JsonObject { ["type"] = "boolean", ["default"] = true,
                ["description"] = "Por defecto solo valida y previsualiza. false aplica y requiere operationId y, si hay documentId, expectedRevision." };
            description += " Primero dryRun=true; aplicar con dryRun=false y los identificadores de control. La previsualizacion no simula todas las restricciones de Revit.";
        }
        if (extra != null) foreach (var property in extra) properties[property.Key] = property.Value?.DeepClone();
        if (required != null) needed.AddRange(required);
        tools.Add(JsonSerializer.SerializeToElement(new JsonObject { ["name"] = name, ["description"] = description,
            ["inputSchema"] = Obj(properties, needed.ToArray()), ["annotations"] = new JsonObject {
                ["readOnlyHint"] = !write, ["destructiveHint"] = write, ["idempotentHint"] = true, ["openWorldHint"] = false } }));
    }

    private static JsonObject IdSchema(string description = "ID de un elemento del documento.") => Integer(1, int.MaxValue, description);
    private static JsonObject IdsSchema(int max = 200) => ArrayOf(IdSchema(), 1, max);
    private static JsonObject BoolSchema(string description = "") => new() { ["type"] = "boolean", ["description"] = description };
    private static JsonObject PointSchema() => ArrayOf(Number(-1000000, 1000000, "Coordenada en unit."), 3, 3);
    private static JsonObject UnitSchema() => Text("Unidad de coordenadas y longitudes: meters, millimeters, feet; predeterminado meters.", 20, "^(meters|millimeters|feet)$");

    /// <summary>
    /// Straight or arc segments. With "mid" the segment is the circular arc that passes through
    /// start, mid and end; without it, a straight line. Addin counterpart: Operations.Curves.cs.
    /// </summary>
    private static JsonObject CurveSegmentsSchema(int min = 1, int max = 100) => ArrayOf(Obj(new JsonObject {
        ["start"] = PointSchema(), ["end"] = PointSchema(),
        ["mid"] = Describe(PointSchema(), "Punto intermedio opcional: convierte el tramo en arco que pasa por start, mid y end.")
    }, new[] { "start", "end" }), min, max);

    private static JsonObject Describe(JsonObject schema, string description) { schema["description"] = description; return schema; }

    // Lets a feature file extend a schema built in another file without editing it.
    private static JsonObject Also(this JsonObject schema, Action<JsonObject> extend) { extend(schema); return schema; }
}
