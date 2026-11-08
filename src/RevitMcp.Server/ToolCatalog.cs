using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

public static partial class ToolCatalog
{
    public static readonly IReadOnlyList<JsonElement> Tools = Build();
    public static JsonElement? Find(string name) => Tools.Cast<JsonElement?>().FirstOrDefault(t => t!.Value.GetProperty("name").GetString() == name);

    private static IReadOnlyList<JsonElement> Build()
    {
        var tools = new List<JsonElement>();
        JsonObject Instance() => Text("ID devuelto por list_revit_instances.", 32, "^[a-f0-9]{32}$");
        JsonObject Document() => Text("ID de sesión devuelto por list_documents. Cambia al cerrar y reabrir el documento.", 32, "^[a-f0-9]{32}$");
        JsonObject Selector() => Text("bip:ALL_MODEL_MARK, guid:GUID, id:123 o name:Nombre exacto. Los nombres ambiguos se rechazan.", 256, "^(bip:|guid:|id:|name:).+");
        JsonObject Operation() => Text("GUID único. Conservar el mismo ID y argumentos al recuperar una escritura.", 36, "^[a-fA-F0-9-]{32,36}$");
        JsonObject Route(bool document = true)
        {
            var p = new JsonObject { ["instanceId"] = Instance() };
            if (document) p["documentId"] = Document();
            return p;
        }
        void Add(string name, string description, JsonObject properties, string[] required, bool readOnly = true)
        {
            var definition = new JsonObject { ["name"] = name, ["description"] = description,
                ["inputSchema"] = Obj(properties, required), ["annotations"] = new JsonObject {
                    ["readOnlyHint"] = readOnly, ["destructiveHint"] = !readOnly,
                    ["idempotentHint"] = true, ["openWorldHint"] = false } };
            tools.Add(JsonSerializer.SerializeToElement(definition));
        }
        void Paging(JsonObject p)
        {
            p["limit"] = Integer(1, 200, "Tamaño de página; predeterminado 100.");
            p["afterId"] = Integer(0, int.MaxValue, "nextAfterId de la página anterior.");
            p["expectedRevision"] = Integer(0, int.MaxValue, "Revisión de la página anterior; rechaza páginas de un modelo que cambió.");
        }
        Add("list_revit_instances", "Lista complementos vivos de Revit 2021 en este equipo. No requiere interacción con Revit.", new(), Array.Empty<string>());
        Add("list_documents", "Lista documentos abiertos, documentId de sesión, revisión y documento activo.", Route(false), new[] { "instanceId" });
        Add("get_document_info", "Lee información y revisión actual de un documento abierto.", Route(), new[] { "instanceId", "documentId" });
        var selection = Route(); Paging(selection);
        Add("get_selection", "Lee la selección del documento activo con paginación por ID.", selection, new[] { "instanceId", "documentId" });
        var find = Route(); Paging(find);
        find["category"] = Text("Nombre BuiltInCategory: OST_Walls, OST_PipeCurves, OST_Doors, etc.", 100, "^OST_[A-Za-z0-9_]+$");
        find["typeId"] = Integer(1, int.MaxValue, "Filtra por ID de tipo.");
        find["viewId"] = Integer(1, int.MaxValue, "Limita a elementos visibles en una vista.");
        find["nameContains"] = Text("Filtro adicional de nombre sin distinguir mayúsculas.", 200);
        find["parameterFilter"] = Obj(new JsonObject {
            ["builtInParameter"] = Text("Nombre BuiltInParameter de almacenamiento String.", 100),
            ["equals"] = new JsonObject { ["type"] = "string", ["maxLength"] = 1000 }
        }, new[] { "builtInParameter", "equals" });
        Add("find_elements", "Busca instancias por categoría y filtros nativos. Devuelve campos compactos y nextAfterId; no extrae geometría.", find,
            new[] { "instanceId", "documentId", "category" });
        var types = Route(); Paging(types);
        types["category"] = Text("Categoría opcional OST_*.", 100, "^OST_[A-Za-z0-9_]+$");
        types["nameContains"] = Text("Filtro de nombre opcional.", 200);
        Add("list_types", "Lista tipos y sus familias con paginación. Útil antes de filtrar elementos por typeId.", types, new[] { "instanceId", "documentId" });
        var read = Route();
        read["elementIds"] = ArrayOf(Integer(1, int.MaxValue), 1, 200);
        read["parameters"] = ArrayOf(Selector(), 1, 50);
        read["expectedRevision"] = Integer(0, int.MaxValue);
        Add("get_element_parameters", "Lee parámetros explícitos de hasta 200 elementos y 2000 valores. Double devuelve value en unidades internas y displayUnitId para escribir con unidades.",
            read, new[] { "instanceId", "documentId", "elementIds", "parameters" });
        var write = Route();
        write["operationId"] = Operation();
        write["dryRun"] = new JsonObject { ["type"] = "boolean", ["default"] = true, ["description"] = "true previsualiza. false aplica el lote completo en una transacción." };
        write["expectedRevision"] = Integer(0, int.MaxValue, "Obligatorio cuando dryRun=false. Usar la revisión de la previsualización.");
        write["changes"] = ArrayOf(Obj(new JsonObject {
            ["elementId"] = Integer(1, int.MaxValue), ["parameter"] = Selector(),
            ["value"] = new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string", ["maxLength"] = 10000 }, new JsonObject { ["type"] = "number" }) },
            ["unit"] = Text("Obligatorio para Double: internal o Forge displayUnitId compatible con el parámetro.", 150),
            ["expectedValue"] = new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string", ["maxLength"] = 10000 },
                new JsonObject { ["type"] = "number" }, new JsonObject { ["type"] = "null" }), ["description"] = "Valor anterior opcional. Double se compara en unidades internas." }
        }, new[] { "elementId", "parameter", "value" }), 1, 500);
        Add("set_parameters_batch", "Previsualiza o actualiza de 1 a 500 parámetros de forma atómica. Primero dryRun=true; para aplicar usar dryRun=false, expectedRevision y operationId GUID. No guarda el archivo. Si se pierde la respuesta, consultar get_operation_status con el mismo ID; no generar otro ID para reintentar.",
            write, new[] { "instanceId", "documentId", "changes" }, false);
        var rectangle = Route();
        rectangle["levelId"] = Integer(1, int.MaxValue, "Nivel obtenido con find_elements, category=OST_Levels.");
        rectangle["wallTypeId"] = Integer(1, int.MaxValue, "Tipo de muro basico obtenido con list_types, category=OST_Walls.");
        rectangle["width"] = Number(0.001, 1000000, "Distancia entre ejes de muros en X, expresada en unit.");
        rectangle["depth"] = Number(0.001, 1000000, "Distancia entre ejes de muros en Y, expresada en unit.");
        rectangle["height"] = Number(0.001, 1000000, "Altura no conectada, expresada en unit.");
        rectangle["originX"] = Number(-1000000, 1000000, "Origen X en unit; predeterminado 0.");
        rectangle["originY"] = Number(-1000000, 1000000, "Origen Y en unit; predeterminado 0.");
        rectangle["unit"] = Text("Unidad para dimensiones y coordenadas: meters, millimeters o feet.", 20, "^(meters|millimeters|feet)$");
        rectangle["dryRun"] = new JsonObject { ["type"] = "boolean", ["default"] = true };
        rectangle["expectedRevision"] = Integer(0, int.MaxValue, "Obligatoria para aplicar; usar la revision de la previsualizacion.");
        rectangle["operationId"] = Operation();
        rectangle["showElements"] = new JsonObject { ["type"] = "boolean", ["default"] = true,
            ["description"] = "Seleccionar y encuadrar los muros tras crearlos en el documento activo." };
        Add("create_wall_rectangle", "Previsualiza o crea cuatro muros basicos rectangulares en el documento activo, con una transaccion atomica. Dimensiones entre ejes; altura no conectada. Primero dryRun=true. Aplicar con dryRun=false, expectedRevision y operationId GUID; conservar el ID al recuperar una respuesta perdida. No crea suelo, puertas ni guarda el archivo.",
            rectangle, new[] { "instanceId", "documentId", "levelId", "wallTypeId", "width", "depth", "height", "unit" }, false);
        var status = Route(false); status["operationId"] = Operation();
        Add("get_operation_status", "Consulta una escritura en la misma sesión incluso cuando Revit está ocupado. not_found solo se refiere a esta instancia; el historial termina al cerrar Revit.",
            status, new[] { "instanceId", "operationId" });
        AddExtendedTools(tools);
        return tools;
    }

    private static JsonObject Text(string description, int maxLength, string? pattern = null)
    {
        var schema = new JsonObject { ["type"] = "string", ["description"] = description, ["minLength"] = 1, ["maxLength"] = maxLength };
        if (pattern != null) schema["pattern"] = pattern;
        return schema;
    }
    private static JsonObject Integer(int min, int max, string description = "") => new() {
        ["type"] = "integer", ["minimum"] = min, ["maximum"] = max, ["description"] = description };
    private static JsonObject Number(double min, double max, string description) => new() {
        ["type"] = "number", ["minimum"] = min, ["maximum"] = max, ["description"] = description };
    private static JsonObject ArrayOf(JsonObject items, int min, int max) => new() {
        ["type"] = "array", ["items"] = items, ["minItems"] = min, ["maxItems"] = max };
    private static JsonObject Obj(JsonObject properties, string[] required) => new() {
        ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false,
        ["required"] = new JsonArray(required.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()) };
}
