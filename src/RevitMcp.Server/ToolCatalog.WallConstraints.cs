using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Feature F2 (wall constraints). Owned by this file only.
public static partial class ToolCatalog
{
    private const string AttachmentLimit = " Limitacion: la API de Revit 2021 no ofrece anclar la parte superior o inferior de un muro a cubiertas o suelos (Wall.AddAttachment es de Revit 2024+); "
        + "las banderas topAttached y bottomAttached solo se leen. Para cortar el muro con suelos o cubiertas usar join_geometry.";

    // Adds top-constraint properties to create_walls (built in ToolCatalog.Extended.cs).
    private static void ExtendCreateWallsSchema(JsonObject properties)
    {
        properties["height"] = Number(.001, 1000000, "Altura no conectada. Solo se usa si no se indica topLevelId; con topLevelId la altura la fija el nivel superior.");
        properties["topLevelId"] = IdSchema("Nivel superior opcional (restriccion superior 'hasta nivel'). Su cota mas topOffset debe quedar por encima de la base del muro.");
        properties["topOffset"] = Number(-100000, 100000, "Desfase respecto al nivel superior, en unit; predeterminado cero. Requiere topLevelId.");
    }

    private static JsonObject WallLevelOffsets() => new() {
        ["baseLevelId"] = IdSchema("Nuevo nivel base."),
        ["baseOffset"] = Number(-100000, 100000, "Nuevo desfase de base en unit."),
        ["topLevelId"] = IdSchema("Nivel superior (implica topConstraint=level)."),
        ["topOffset"] = Number(-100000, 100000, "Desfase respecto al nivel superior en unit; solo con restriccion por nivel."),
        ["unconnectedHeight"] = Number(.001, 1000000, "Altura no conectada en unit (implica topConstraint=unconnected)."),
        ["topConstraint"] = Text("level: hasta un nivel (conserva el actual o usa topLevelId). unconnected: altura libre (conserva la altura actual o usa unconnectedHeight).", 12, "^(level|unconnected)$"),
        ["unit"] = UnitSchema()
    };

    private static void AddWallConstraintTools(List<JsonElement> tools)
    {
        var edit = WallLevelOffsets();
        edit["elementIds"] = Describe(IdsSchema(), "IDs de muros (1 a 200). No se admiten muros apilados.");
        AddTool(tools, "set_wall_constraints",
            "Cambia en una sola transaccion nivel base, desfase de base, restriccion superior (nivel o no conectada), desfase superior y altura no conectada de muros existentes. "
            + "Indica al menos un cambio; topLevelId y unconnectedHeight a la vez exigen topConstraint. La previsualizacion lista el estado antes y despues de cada muro." + AttachmentLimit,
            edit, new[] { "elementIds" }, write: true);
        var read = new JsonObject { ["elementIds"] = Describe(IdsSchema(), "IDs de muros (1 a 200)."), ["unit"] = UnitSchema() };
        AddTool(tools, "get_wall_constraints",
            "Lee de cada muro: nivel y desfase de base, restriccion superior (nivel y desfase, o altura no conectada), altura real, y banderas topAttached/bottomAttached, en unit." + AttachmentLimit,
            read, new[] { "elementIds" });
    }
}
