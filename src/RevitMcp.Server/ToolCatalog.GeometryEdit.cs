using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Feature F4 (edit existing geometry and joins). Owned by this file only.
// Addin counterpart: Operations.GeometryEdit*.cs.
public static partial class ToolCatalog
{
    private static void AddGeometryEditTools(List<JsonElement> tools)
    {
        JsonObject Segment() => (JsonObject)CurveSegmentsSchema(1, 1)["items"]!.DeepClone();
        JsonObject Pair() => Obj(new JsonObject { ["first"] = IdSchema("Primer elemento."), ["second"] = IdSchema("Segundo elemento.") }, new[] { "first", "second" });

        AddTool(tools, "set_location_curve",
            "Reemplaza la curva de ubicacion de elementos guiados por curva (muros, vigas/arriostramientos, lineas de modelo y de detalle, tuberias, conductos, bandejas, tubos). Sirve para extender, recortar o redibujar; segment recto o con mid para arco. Los muros se mantienen horizontales a su cota actual. No admite ejes (grids). Lote de 1 a 100.",
            new JsonObject {
                ["items"] = ArrayOf(Obj(new JsonObject { ["elementId"] = IdSchema(), ["segment"] = Segment() }, new[] { "elementId", "segment" }), 1, 100),
                ["unit"] = UnitSchema() },
            new[] { "items" }, write: true);

        AddTool(tools, "split_elements",
            "Parte muros, vigas/arriostramientos, lineas de modelo/detalle (rectas o arco), tuberias y conductos en el punto proyectado sobre su curva. Rechaza puntos demasiado cerca de los extremos. Devuelve el id original (primer tramo, desde el inicio) y el id nuevo (segundo tramo). Puertas y ventanas alojadas permanecen en el tramo original.",
            new JsonObject {
                ["items"] = ArrayOf(Obj(new JsonObject { ["elementId"] = IdSchema(), ["point"] = PointSchema() }, new[] { "elementId", "point" }), 1, 100),
                ["unit"] = UnitSchema() },
            new[] { "items" }, write: true);

        AddTool(tools, "trim_extend_corner",
            "Para cada par de muros o vigas rectos, prolonga o recorta ambos hasta la interseccion de sus rectas en planta formando una esquina. Se mueve el extremo mas cercano a la interseccion (se conserva el tramo mas largo). Rechaza rectas paralelas. Los pares se resuelven en orden y un elemento puede aparecer en varios pares.",
            new JsonObject { ["pairs"] = ArrayOf(Pair(), 1, 50), ["unit"] = UnitSchema() },
            new[] { "pairs" }, write: true);

        AddTool(tools, "join_geometry", "Une la geometria de pares de elementos (JoinGeometryUtils). Los pares ya unidos se omiten con una nota.",
            new JsonObject { ["pairs"] = ArrayOf(Pair(), 1, 100) }, new[] { "pairs" }, write: true);
        AddTool(tools, "unjoin_geometry", "Separa la geometria de pares de elementos unidos. Los pares no unidos se omiten con una nota.",
            new JsonObject { ["pairs"] = ArrayOf(Pair(), 1, 100) }, new[] { "pairs" }, write: true);
        AddTool(tools, "switch_join_order", "Invierte cual elemento corta al otro en pares unidos. Rechaza pares no unidos.",
            new JsonObject { ["pairs"] = ArrayOf(Pair(), 1, 100) }, new[] { "pairs" }, write: true);
        AddTool(tools, "get_joined_elements", "Elementos unidos geometricamente a cada elemento y cual de los dos corta al otro. Solo lectura.",
            new JsonObject { ["elementIds"] = IdsSchema() }, new[] { "elementIds" });

        AddTool(tools, "set_wall_join_allowed",
            "Permite o impide la union automatica de muros en su extremo inicial, final o ambos (WallUtils).",
            new JsonObject {
                ["elementIds"] = IdsSchema(),
                ["end"] = Text("start, end o both.", 5, "^(start|end|both)$"),
                ["allowed"] = BoolSchema("true permite la union; false la impide.") },
            new[] { "elementIds", "end", "allowed" }, write: true);
    }
}
