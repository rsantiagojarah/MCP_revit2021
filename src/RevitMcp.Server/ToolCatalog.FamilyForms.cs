using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

// Curved family forms (revolution, blend, sweep). Addin counterpart: Operations.FamilyForms.cs.
public static partial class ToolCatalog
{
    private static void AddFamilyFormTools(List<JsonElement> tools)
    {
        JsonObject Common() => new() { ["isSolid"] = BoolSchema("true solido (predeterminado), false vacio."), ["materialId"] = IdSchema("Material opcional."), ["unit"] = UnitSchema() };
        JsonObject Angle(string description) => Number(-360, 360, description);

        var revolution = Common();
        revolution["profile"] = Describe(CurveSegmentsSchema(2, 200), "Contorno cerrado y encadenado en un plano que contiene al eje; tramos rectos o arcos (mid). Una semicircunferencia apoyada en el eje produce una esfera.");
        revolution["axisStart"] = Describe(PointSchema(), "Inicio del eje de revolucion en coordenadas de la familia.");
        revolution["axisEnd"] = Describe(PointSchema(), "Fin del eje de revolucion.");
        revolution["startAngle"] = Angle("Grados; predeterminado 0.");
        revolution["endAngle"] = Angle("Grados; predeterminado 360.");
        AddTool(tools, "create_family_revolution", "Crea una revolucion solida o vacia girando un perfil cerrado alrededor de un eje coplanar: esferas, cupulas, cilindros, toroides o anillos. El perfil no debe cruzar el eje.",
            revolution, new[] { "profile", "axisStart", "axisEnd" }, write: true);

        var blend = Common();
        blend["bottom"] = Describe(CurveSegmentsSchema(2, 200), "Seccion inicial cerrada dibujada como (u,v,0) en el plano elegido; un circulo son dos arcos.");
        blend["top"] = Describe(CurveSegmentsSchema(2, 200), "Seccion final cerrada dibujada como (u,v,0) en el plano elegido.");
        blend["offset"] = Number(-100000, 100000, "Posicion de la seccion inicial sobre la normal del plano; predeterminado 0.");
        blend["plane"] = Text("XY (defecto, secciones horizontales apiladas en Z), XZ (u=x, v=z, avanza en +Y) o YZ (u=y, v=z, avanza en +X).", 2, "^(XY|XZ|YZ)$");
        blend["height"] = Number(.001, 100000, "Distancia entre secciones.");
        AddTool(tools, "create_family_blend", "Crea un fundido que transita de la seccion inferior a la superior: troncos de cono, piramides truncadas o pasos de circulo a poligono. Revit decide la correspondencia de vertices.",
            blend, new[] { "bottom", "top", "height" }, write: true);

        var sweep = Common();
        sweep["path"] = Describe(CurveSegmentsSchema(1, 100), "Camino plano y encadenado, abierto o cerrado, con rectas o arcos, en coordenadas de la familia.");
        sweep["profile"] = Describe(CurveSegmentsSchema(2, 200), "Perfil cerrado dibujado en XY con Z=0 alrededor del origen; Revit lo coloca perpendicular al camino.");
        sweep["profileLocationIndex"] = Integer(0, 99, "Tramo del camino donde se coloca el perfil; predeterminado 0.");
        AddTool(tools, "create_family_sweep", "Crea un barrido que desplaza un perfil cerrado a lo largo de un camino plano: tubos, cables, molduras o asas curvas.",
            sweep, new[] { "path", "profile" }, write: true);
    }
}
