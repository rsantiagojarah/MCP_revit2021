using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Feature F3 (floor, roof and shaft openings). Owned by this file only.
public static partial class ToolCatalog
{
    private const string PerpendicularText = "true (predeterminado): el contorno se corta perpendicular a la cara del anfitrion (en una cubierta inclinada el corte sigue la normal de la cara); false: corte vertical.";

    private static void AddOpeningTools(List<JsonElement> tools)
    {
        AddTool(tools, "create_host_opening",
            "Crea huecos de contorno cerrado (lineas y arcos) en suelos, cubiertas, techos o losas de cimentacion. Un hueco: hostId + boundary. Varios: openings (1 a 50) en una sola transaccion atomica; no mezclar ambas formas. El contorno se proyecta al plano horizontal del nivel del anfitrion (o a la base de su caja si no tiene nivel). Devuelve los huecos creados y cutCheck con el volumen del anfitrion antes y despues.",
            new JsonObject {
                ["hostId"] = IdSchema("Suelo, cubierta, techo o losa de cimentacion anfitrion (forma de un solo hueco)."),
                ["boundary"] = Describe(CurveSegmentsSchema(2, 200), "Contorno cerrado y encadenado: el fin de cada tramo es el inicio del siguiente y el ultimo cierra con el primero. Tramos rectos o arcos (mid)."),
                ["perpendicular"] = BoolSchema(PerpendicularText),
                ["openings"] = Describe(ArrayOf(Obj(new JsonObject {
                    ["hostId"] = IdSchema("Anfitrion de este hueco."),
                    ["boundary"] = CurveSegmentsSchema(2, 200),
                    ["perpendicular"] = BoolSchema(PerpendicularText)
                }, new[] { "hostId", "boundary" }), 1, 50), "Lote de huecos (forma de varios); excluye hostId y boundary de primer nivel. perpendicular de primer nivel es el valor por defecto del lote."),
                ["unit"] = UnitSchema()
            }, write: true);

        AddTool(tools, "create_shaft_opening",
            "Crea un hueco vertical (shaft) entre dos niveles que corta suelos, techos y cubiertas intermedios. El contorno es cerrado (lineas y arcos) y se dibuja a la cota del nivel inferior. El nivel superior, con su desfase, debe quedar por encima del inferior. bottomOffset se mide desde el nivel inferior y topOffset desde el superior.",
            new JsonObject {
                ["bottomLevelId"] = IdSchema("Nivel inferior."),
                ["topLevelId"] = IdSchema("Nivel superior."),
                ["boundary"] = Describe(CurveSegmentsSchema(2, 200), "Contorno cerrado y encadenado de lineas y arcos."),
                ["bottomOffset"] = Number(-1000000, 1000000, "Desfase de la base respecto al nivel inferior, en unit; predeterminado 0."),
                ["topOffset"] = Number(-1000000, 1000000, "Desfase de la cima respecto al nivel superior, en unit; predeterminado 0."),
                ["unit"] = UnitSchema()
            }, new[] { "bottomLevelId", "topLevelId", "boundary" }, write: true);

        AddTool(tools, "list_openings",
            "Lista huecos del documento (o solo los de hostId) con kind (wall, host, shaft u other), anfitrion, niveles y desfases del shaft, y contorno (boundaryRect si es rectangular, boundaryCurves si no). Paginado por afterId.",
            new JsonObject { ["hostId"] = IdSchema("Limita a los huecos de este anfitrion."), ["unit"] = UnitSchema() }, paged: true);
    }
}
