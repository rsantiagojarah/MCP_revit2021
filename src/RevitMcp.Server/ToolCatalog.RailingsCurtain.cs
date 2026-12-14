using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Feature F5 (railings and curtain walls). Owned by this file only. Addin counterpart:
// Operations.RailingsCurtain.cs (railings, dispatcher) and Operations.RailingsCurtain.Curtain.cs.
public static partial class ToolCatalog
{
    private static void AddRailingCurtainTools(List<JsonElement> tools)
    {
        var railing = Obj(new JsonObject {
            ["path"] = Describe(CurveSegmentsSchema(1, 100), "Trayecto encadenado de lineas/arcos (cada start igual al end anterior), abierto o cerrado. Se mueve a la cota del nivel."),
            ["levelId"] = IdSchema("Nivel base de la barandilla."), ["typeId"] = IdSchema("Tipo de barandilla (RailingType)."),
            ["baseOffset"] = Number(-100000, 100000, "Desfase de base sobre el nivel, en unit; predeterminado 0.")
        }, new[] { "path", "levelId", "typeId" });
        AddTool(tools, "create_railings", "Crea barandillas libres sobre un trayecto de lineas y arcos encadenados (Railing.Create con CurveLoop). El trayecto debe ser plano y continuo.",
            new JsonObject { ["railings"] = ArrayOf(railing, 1, 50), ["unit"] = UnitSchema() }, new[] { "railings" }, write: true);

        AddTool(tools, "create_stair_railings", "Crea barandillas en ambos lados de escaleras ya existentes. Las escaleras que ya tienen barandillas se informan y se omiten.",
            new JsonObject { ["stairsIds"] = IdsSchema(50), ["typeId"] = IdSchema("Tipo de barandilla (RailingType)."),
                ["placement"] = Text("Treads (sobre huellas) o Stringer (sobre zanca).", 10, "^(Treads|Stringer)$") },
            new[] { "stairsIds", "typeId", "placement" }, write: true);

        AddTool(tools, "create_curtain_walls", "Crea muros cortina (tipo WallKind.Curtain) sobre tramos horizontales de lineas y arcos. Los muros basicos se crean con create_walls.",
            new JsonObject { ["segments"] = CurveSegmentsSchema(1, 100), ["levelId"] = IdSchema("Nivel base."), ["wallTypeId"] = IdSchema("Tipo de muro cortina."),
                ["height"] = Number(0.001, 100000, "Altura del muro en unit."), ["baseOffset"] = Number(-100000, 100000, "Desfase de base en unit; predeterminado 0."),
                ["unit"] = UnitSchema() },
            new[] { "segments", "levelId", "wallTypeId", "height" }, write: true);

        AddTool(tools, "get_curtain_grid", "Lee la rejilla de un muro cortina: lineas U y V con su orientacion real (horizontal/vertical, calculada de la geometria porque Revit no garantiza que U sea una u otra), posicion (altura sobre la base para horizontales, distancia desde el inicio del muro para verticales, en unit), numero de segmentos, paneles y montantes.",
            new JsonObject { ["wallId"] = IdSchema("Muro cortina."), ["unit"] = UnitSchema() }, new[] { "wallId" });

        AddTool(tools, "add_curtain_grid_lines", "Anade lineas de rejilla a un muro cortina. horizontalOffsets son alturas sobre la base; verticalOffsets son distancias a lo largo del muro desde su inicio (tambien en muros curvos). Debe darse al menos una lista. Los valores deben quedar dentro del muro. La direccion U/V se resuelve por geometria.",
            new JsonObject { ["wallId"] = IdSchema("Muro cortina."),
                ["horizontalOffsets"] = ArrayOf(Number(0, 100000, "Altura sobre la base del muro en unit."), 1, 50),
                ["verticalOffsets"] = ArrayOf(Number(0, 100000, "Distancia desde el inicio del muro en unit."), 1, 50), ["unit"] = UnitSchema() },
            new[] { "wallId" }, write: true);

        AddTool(tools, "add_mullions", "Crea montantes (mullions) sobre las lineas de rejilla de un muro cortina. Sin gridLineIds usa todas las lineas del muro. Los segmentos que ya tienen montante no cambian.",
            new JsonObject { ["wallId"] = IdSchema("Muro cortina."), ["mullionTypeId"] = IdSchema("Tipo de montante (MullionType)."), ["gridLineIds"] = IdsSchema(200) },
            new[] { "wallId", "mullionTypeId" }, write: true);

        AddTool(tools, "set_curtain_panel_type", "Cambia el tipo de paneles de un muro cortina (PanelType o WallType segun Revit). Sin panelIds cambia todos los paneles.",
            new JsonObject { ["wallId"] = IdSchema("Muro cortina."), ["panelTypeId"] = IdSchema("Tipo de panel."), ["panelIds"] = IdsSchema(500) },
            new[] { "wallId", "panelTypeId" }, write: true);
    }
}
