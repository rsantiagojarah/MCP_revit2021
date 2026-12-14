"""Export the live MCP tool definitions to repository documentation."""
import json
import pathlib

from mcp_client import McpClient


ROOT = pathlib.Path(__file__).resolve().parents[1]


def main():
    with McpClient(ROOT) as client:
        tools = client.request("tools/list")["tools"]
    folder = ROOT / "docs"
    (folder / "tool-catalog.json").write_text(json.dumps(tools, ensure_ascii=False, indent=2), encoding="utf-8")
    lines = ["# Herramientas MCP para Revit 2021", "",
        f"El servidor anuncia **{len(tools)} herramientas**. El archivo [tool-catalog.json](tool-catalog.json) contiene sus esquemas JSON completos.", "",
        "Todas usan `instanceId`; las que trabajan sobre un documento requieren su `documentId` de sesión. Las escrituras se previsualizan con `dryRun=true` y se aplican con `dryRun=false`, un `operationId` GUID nuevo y `expectedRevision` cuando requieren documento. Conserva el mismo ID y los mismos argumentos para recuperar una respuesta perdida.", "",
        "Las operaciones de modelo usan transacciones; archivos, activación de vistas y apertura/cierre tienen efectos externos y se identifican con `atomic=false`. La previsualización valida entradas y referencias, pero no simula todas las restricciones del motor de Revit.", "",
        "Las coordenadas y longitudes de herramientas nuevas aceptan `meters`, `millimeters` o `feet`; por defecto `meters`. La edición genérica de parámetros Double conserva su contrato: `unit=internal` o una unidad Forge compatible devuelta por la lectura. Los nombres `bip:` son independientes del idioma de Revit; `name:` usa el nombre exacto descubierto en ese documento.", "",
        "En tablas, un BuiltInParameter puede aparecer como campo de instancia, tipo o analítico. Si un selector `bip:` es ambiguo, consulta `get_schedule_fields` y utiliza un selector `name:` único de su lista `available`.", "",
        "| Herramienta | Efecto | Argumentos específicos obligatorios | Descripción |", "|---|---|---|---|"]
    for tool in tools:
        required = [key for key in tool["inputSchema"].get("required", []) if key not in ("instanceId", "documentId")]
        effect = "Lectura" if tool["annotations"]["readOnlyHint"] else "Cambio con previsualización"
        description = tool.get("description", "").replace("|", "\\|").replace("\n", " ")
        lines.append(f"| `{tool['name']}` | {effect} | {', '.join('`'+key+'`' for key in required) or '—'} | {description} |")
    lines += ["", "**Límites de esta versión**", "",
        "Revit 2021 no ofrece las APIs nativas modernas de creación de techos rasos ni exportación PDF. Tampoco ofrece una API pública para anclar la parte superior o inferior de un muro a una cubierta o suelo (llegó en Revit 2024): set_wall_constraints fija niveles y desfases, get_wall_constraints informa si un muro está anclado, y join_geometry une la geometría. Los tramos de modelado aceptan arcos mediante `mid`; los contornos cerrados se describen con `boundary`. La herramienta de cubierta crea Roof, no Ceiling. La autoría de familias incluye extrusiones, vacíos, combinación de formas, planos de referencia, cotas, alineaciones, parámetros y fórmulas; no cubre barridos, revoluciones, familias adaptativas ni todos los flujos del editor. Los parámetros de proyecto creados se basan en definiciones compartidas GUID. Los recorridos MEP automáticos y el análisis estructural especializado quedan fuera de estas herramientas. Las familias y accesorios que se coloquen deben ser compatibles con el host, sistema, nivel y conectores.", "",
        "Los cómputos son ViewSchedule de materiales nativos. configure_schedule permite filtros, agrupación y totales, pero los campos deben admitir cada operación según Revit. get_material_quantities devuelve áreas y volúmenes nativos, con pintura separada y totales por página; no suma automáticamente vínculos o páginas. get_schedule_data devuelve texto de celdas, mientras que las cantidades numéricas se consultan con get_material_quantities.", "",
        "La sincronización con central requiere un documento compartido real. No se prueba sobre proyectos de producción automáticamente. Las exportaciones pueden tardar; si se interrumpe la espera, consulta `get_operation_status` antes de decidir un reintento.", ""]
    (folder / "HERRAMIENTAS.md").write_text("\n".join(lines), encoding="utf-8")
    print(f"Exportadas {len(tools)} herramientas.")


if __name__ == "__main__":
    main()
