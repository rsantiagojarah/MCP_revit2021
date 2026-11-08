using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevitMcp.Server;

public static partial class ToolCatalog
{
    private static void AddExtendedTools(List<JsonElement> tools)
    {
        JsonObject Id(string description = "ID de un elemento del documento.") => Integer(1, int.MaxValue, description);
        JsonObject Ids() => ArrayOf(Id(), 1, 200);
        JsonObject Bool() => new() { ["type"] = "boolean" };
        JsonObject Point() => ArrayOf(Number(-1000000, 1000000, "Coordenada en unit."), 3, 3);
        JsonObject Points() => ArrayOf(Point(), 1, 200);
        JsonObject Segments() => ArrayOf(Obj(new JsonObject { ["start"] = Point(), ["end"] = Point() }, new[] { "start", "end" }), 1, 100);
        JsonObject Unit() => Text("Unidad de coordenadas y longitudes: meters, millimeters, feet; predeterminado meters.", 20, "^(meters|millimeters|feet)$");
        JsonObject Fields() => ArrayOf(Text("Selector bip:NOMBRE, id:ID o name:Nombre de campo de tabla.", 256), 1, 50);
        JsonObject Connector() => Obj(new JsonObject { ["elementId"] = Id(), ["connectorId"] = Integer(0, int.MaxValue) }, new[] { "elementId", "connectorId" });
        void Add(string name, string description, JsonObject? extra = null, string[]? required = null, bool write = false, bool global = false, bool paged = false)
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

        Add("get_application_info", "Version, documento activo, grupos de funciones y limitaciones del complemento realmente cargado.", global: true);
        Add("get_active_view", "Informacion de la vista activa y sus propiedades principales.");
        Add("get_units", "Unidades de longitud, area, volumen y angulos del proyecto.");
        Add("list_categories", "Categorias disponibles, IDs y nombres BuiltInCategory cuando existen.", paged: true);
        foreach (string kind in new[] { "levels", "grids", "sheets", "families", "materials", "links", "worksets", "rooms", "spaces", "electrical_circuits" })
            Add("list_" + kind, "Lista " + kind + " con sus propiedades principales.", paged: true);
        Add("list_views", "Vistas y plantillas; filtrar por ViewType, isTemplate o texto de nombre.", new JsonObject {
            ["viewType"] = Text("Nombre ViewType como FloorPlan, ThreeD, Section o Schedule.", 50), ["isTemplate"] = Bool(), ["nameContains"] = Text("Parte del nombre.", 200) }, paged: true);
        Add("get_warnings", "Advertencias del documento y elementos relacionados; afterId es un indice de advertencia.", paged: true);
        Add("get_element_details", "Clase, tipo, nivel, ubicacion y bounding box de elementos; no devuelve geometria completa.", new JsonObject {
            ["elementIds"] = Ids(), ["unit"] = Unit() }, new[] { "elementIds" });
        Add("list_element_parameters", "Descubre parametros y selectores estables de hasta 20 elementos; limita a 2000 parametros totales.", new JsonObject {
            ["elementIds"] = ArrayOf(Id(), 1, 20) }, new[] { "elementIds" });
        Add("get_geometry_summary", "Resumen limitado de solidos: volumen, area, caras y referencias estables; no devuelve una malla completa.", new JsonObject {
            ["elementIds"] = ArrayOf(Id(), 1, 10), ["includeReferences"] = Bool() }, new[] { "elementIds" });
        Add("get_connectors", "Conectores de elementos MEP con ID, origen, direccion, dominio, forma y conexiones.", new JsonObject { ["elementIds"] = ArrayOf(Id(), 1, 50), ["unit"] = Unit() }, new[] { "elementIds" });
        Add("list_mep_types", "Tipos de tuberia, conducto, bandeja o tubo electrico; los sistemas se incluyen para pipe/duct.", new JsonObject { ["kind"] = Text("pipe, duct, cable_tray o conduit.", 20, "^(pipe|duct|cable_tray|conduit)$") }, new[] { "kind" });
        Add("get_schedule_fields", "Campos existentes y campos agregables de una tabla de planificacion.", new JsonObject { ["scheduleId"] = Id() }, new[] { "scheduleId" });

        foreach (string name in new[] { "set_selection", "show_elements" })
            Add(name, name == "set_selection" ? "Selecciona elementos del documento activo." : "Encuadra elementos del documento activo.", new JsonObject { ["elementIds"] = Ids() }, new[] { "elementIds" }, write: true);
        Add("set_active_view", "Solicita activar una vista existente del documento activo; el cambio se atiende de forma asincrona.", new JsonObject { ["viewId"] = Id() }, new[] { "viewId" }, write: true);
        foreach (string name in new[] { "move_elements", "copy_elements" })
            Add(name, "Mueve o copia elementos dentro del documento mediante un vector; una transaccion por lote.", new JsonObject { ["elementIds"] = Ids(), ["translation"] = Point(), ["unit"] = Unit() }, new[] { "elementIds", "translation" }, write: true);
        Add("rotate_elements", "Rota elementos alrededor de un eje por un angulo en grados.", new JsonObject { ["elementIds"] = Ids(), ["axisStart"] = Point(), ["axisEnd"] = Point(), ["angleDegrees"] = Number(-36000, 36000, "Angulo en grados."), ["unit"] = Unit() }, new[] { "elementIds", "axisStart", "axisEnd", "angleDegrees" }, write: true);
        Add("mirror_elements", "Refleja elementos respecto a un plano; copy=true conserva los originales.", new JsonObject { ["elementIds"] = Ids(), ["planeOrigin"] = Point(), ["planeNormal"] = Point(), ["copy"] = Bool(), ["unit"] = Unit() }, new[] { "elementIds", "planeOrigin", "planeNormal", "copy" }, write: true);
        Add("delete_elements", "Elimina elementos y las dependencias que Revit determine. La previsualizacion informa dependencias directas; el resultado aplicado devuelve todos los IDs realmente eliminados.", new JsonObject { ["elementIds"] = Ids() }, new[] { "elementIds" }, write: true);
        Add("change_element_type", "Cambia el tipo de elementos compatibles; devuelve IDs nuevos cuando Revit reemplaza un elemento.", new JsonObject { ["elementIds"] = Ids(), ["typeId"] = Id() }, new[] { "elementIds", "typeId" }, write: true);
        Add("set_pinned", "Fija o libera elementos.", new JsonObject { ["elementIds"] = Ids(), ["pinned"] = Bool() }, new[] { "elementIds", "pinned" }, write: true);
        Add("rename_elements", "Renombra elementos que admiten nombre editable, de forma atomica.", new JsonObject { ["changes"] = ArrayOf(Obj(new JsonObject { ["elementId"] = Id(), ["name"] = Text("Nombre nuevo.", 250) }, new[] { "elementId", "name" }), 1, 100) }, new[] { "changes" }, write: true);
        Add("duplicate_type", "Duplica un tipo con un nombre nuevo.", new JsonObject { ["typeId"] = Id(), ["name"] = Text("Nombre del nuevo tipo.", 250) }, new[] { "typeId", "name" }, write: true);

        Add("create_levels", "Crea niveles con cotas absolutas en unit.", new JsonObject { ["levels"] = ArrayOf(Obj(new JsonObject { ["name"] = Text("Nombre unico.", 250), ["elevation"] = Number(-100000, 100000, "Cota absoluta.") }, new[] { "name", "elevation" }), 1, 100), ["unit"] = Unit() }, new[] { "levels" }, write: true);
        Add("create_grids", "Crea ejes rectos horizontales; los puntos de cada segmento deben estar en el mismo plano Z.", new JsonObject { ["segments"] = Segments(), ["names"] = ArrayOf(Text("Nombre de eje.", 100), 1, 100), ["unit"] = Unit() }, new[] { "segments" }, write: true);
        Add("create_walls", "Crea muros basicos por segmentos horizontales en el nivel indicado, con altura y desfase de base.", new JsonObject { ["segments"] = Segments(), ["levelId"] = Id(), ["wallTypeId"] = Id(), ["height"] = Number(.001, 1000000, "Altura."), ["baseOffset"] = Number(-100000, 100000, "Desfase respecto al nivel; predeterminado cero."), ["structural"] = Bool(), ["unit"] = Unit() }, new[] { "segments", "levelId", "wallTypeId", "height" }, write: true);
        foreach (string name in new[] { "create_floor", "create_roof" })
            Add(name, name == "create_floor" ? "Crea un suelo por un contorno exterior simple, horizontal y cerrado implicitamente." : "Crea una cubierta por un contorno exterior simple; slopeDegrees=0 produce cubierta plana.", new JsonObject { ["points"] = ArrayOf(Point(), 3, 200), ["levelId"] = Id(), ["typeId"] = Id(), ["offset"] = Number(-100000, 100000, "Desfase del nivel."), ["slopeDegrees"] = Number(0, 80, "Pendiente de cubierta en grados."), ["unit"] = Unit() }, new[] { "points", "levelId", "typeId" }, write: true);
        Add("create_family_instances", "Inserta familias puntuales cargadas: puertas/ventanas con hostId, mobiliario, equipos, columnas y zapatas. No admite familias de cara o adaptativas.", new JsonObject { ["symbolId"] = Id(), ["levelId"] = Id(), ["hostId"] = Id(), ["points"] = Points(), ["structuralType"] = Text("NonStructural, Column o Footing.", 20, "^(NonStructural|Column|Footing)$"), ["unit"] = Unit() }, new[] { "symbolId", "levelId", "points" }, write: true);
        Add("create_beams", "Crea vigas o arriostramientos con una familia estructural basada en linea.", new JsonObject { ["symbolId"] = Id(), ["levelId"] = Id(), ["segments"] = Segments(), ["structuralType"] = Text("Beam o Brace; predeterminado Beam.", 20, "^(Beam|Brace)$"), ["unit"] = Unit() }, new[] { "symbolId", "levelId", "segments" }, write: true);
        Add("create_wall_foundations", "Crea cimentaciones corridas bajo muros existentes usando un WallFoundationType cargado.", new JsonObject { ["elementIds"] = Ids(), ["typeId"] = Id() }, new[] { "elementIds", "typeId" }, write: true);
        foreach (string spatial in new[] { "rooms", "spaces" })
            Add("create_" + spatial, "Crea " + spatial + " por puntos XY dentro de recintos delimitados; Z viene del nivel. Revit debe encontrar contornos cerrados.", new JsonObject { ["levelId"] = Id(), ["points"] = Points(), ["names"] = ArrayOf(Text("Nombre.", 250), 1, 200), ["numbers"] = ArrayOf(Text("Numero unico.", 100), 1, 200), ["unit"] = Unit() }, new[] { "levelId", "points" }, write: true);
        foreach (string spatial in new[] { "room", "space" })
            Add("create_" + spatial + "_tag", "Crea etiqueta de " + spatial + " en una planta compatible usando un tipo cargado.", new JsonObject { ["viewId"] = Id(), ["elementId"] = Id(), ["point"] = Point(), ["tagTypeId"] = Id(), ["unit"] = Unit() }, new[] { "viewId", "elementId", "point" }, write: true);
        Add("create_group", "Agrupa elementos compatibles; Revit determina dependencias del grupo.", new JsonObject { ["elementIds"] = Ids(), ["name"] = Text("Nombre del nuevo tipo de grupo.", 250) }, new[] { "elementIds" }, write: true);
        Add("ungroup", "Desagrupa una instancia conservando sus miembros.", new JsonObject { ["groupId"] = Id() }, new[] { "groupId" }, write: true);
        Add("create_material", "Crea un material con color y transparencia opcionales; no configura texturas de apariencia.", new JsonObject { ["name"] = Text("Nombre unico.", 250), ["color"] = ArrayOf(Integer(0, 255), 3, 3), ["transparency"] = Integer(0, 100), ["materialClass"] = Text("Clase.", 200) }, new[] { "name" }, write: true);
        Add("configure_material", "Configura color, transparencia y clase de un material existente.", new JsonObject { ["materialId"] = Id(), ["color"] = ArrayOf(Integer(0, 255), 3, 3), ["transparency"] = Integer(0, 100), ["materialClass"] = Text("Clase.", 200) }, new[] { "materialId" }, write: true);
        Add("create_straight_stairs", "Crea escalera de un tramo recto entre dos niveles. La longitud se calcula a partir de huellas y contrahuellas del tipo predeterminado. Requiere un tipo de escalera cargado.", new JsonObject { ["bottomLevelId"] = Id(), ["topLevelId"] = Id(), ["start"] = Point(), ["direction"] = Point(), ["width"] = Number(.001, 100000, "Ancho del tramo en unit."), ["unit"] = Unit() }, new[] { "bottomLevelId", "topLevelId", "start", "direction", "width" }, write: true);
        Add("create_wall_opening", "Crea un hueco rectangular en un muro mediante dos esquinas opuestas en coordenadas de modelo.", new JsonObject { ["wallId"] = Id(), ["corner1"] = Point(), ["corner2"] = Point(), ["unit"] = Unit() }, new[] { "wallId", "corner1", "corner2" }, write: true);
        foreach (string name in new[] { "create_model_lines", "create_detail_lines" })
            Add(name, name == "create_model_lines" ? "Crea lineas de modelo rectas con sus planos de trabajo." : "Crea lineas de detalle rectas en una vista compatible.", new JsonObject { ["segments"] = Segments(), ["viewId"] = Id(), ["unit"] = Unit() }, name == "create_detail_lines" ? new[] { "segments", "viewId" } : new[] { "segments" }, write: true);

        Add("create_plan_view", "Crea planta de piso, techo o estructura para un nivel; kind=plan, ceiling o structural.", new JsonObject { ["levelId"] = Id(), ["kind"] = Text("plan, ceiling o structural.", 20, "^(plan|ceiling|structural)$"), ["name"] = Text("Nombre unico opcional.", 250) }, new[] { "levelId", "kind" }, write: true);
        Add("create_3d_view", "Crea vista 3D isometrica con nombre opcional.", new JsonObject { ["name"] = Text("Nombre unico.", 250) }, write: true);
        Add("create_section_view", "Crea seccion con origen, direccion de vista y dimensiones en unit. La direccion debe ser horizontal; up es Z.", new JsonObject { ["origin"] = Point(), ["direction"] = Point(), ["width"] = Number(.001, 1000000, "Ancho."), ["height"] = Number(.001, 1000000, "Alto."), ["depth"] = Number(.001, 1000000, "Profundidad."), ["name"] = Text("Nombre.", 250), ["unit"] = Unit() }, new[] { "origin", "direction", "width", "height", "depth" }, write: true);
        Add("duplicate_view", "Duplica una vista: Duplicate, WithDetailing o AsDependent.", new JsonObject { ["viewId"] = Id(), ["option"] = Text("Modo.", 30, "^(Duplicate|WithDetailing|AsDependent)$"), ["name"] = Text("Nombre nuevo.", 250) }, new[] { "viewId", "option" }, write: true);
        Add("configure_view", "Configura nombre, escala, plantilla, detalle, estilo y caja de seccion 3D de una vista.", new JsonObject { ["viewId"] = Id(), ["name"] = Text("Nombre.", 250), ["scale"] = Integer(1, 24000), ["templateId"] = Integer(-1, int.MaxValue), ["detailLevel"] = Text("Coarse, Medium o Fine.", 20, "^(Coarse|Medium|Fine)$"), ["displayStyle"] = Text("Wireframe, HLR, Shading, ShadingWithEdges, Rendering o FlatColors.", 30), ["sectionMin"] = Point(), ["sectionMax"] = Point(), ["unit"] = Unit() }, new[] { "viewId" }, write: true);
        Add("create_sheet", "Crea un plano con nombre y numero unicos; titleBlockTypeId omitido crea plano sin cajetin.", new JsonObject { ["name"] = Text("Nombre.", 250), ["number"] = Text("Numero unico.", 100), ["titleBlockTypeId"] = Id() }, new[] { "name", "number" }, write: true);
        Add("place_view_on_sheet", "Coloca una vista como viewport en un plano. La posicion usa unidades de papel; las tablas se colocan como ScheduleSheetInstance.", new JsonObject { ["sheetId"] = Id(), ["viewId"] = Id(), ["point"] = Point(), ["unit"] = Unit() }, new[] { "sheetId", "viewId", "point" }, write: true);
        Add("create_schedule", "Crea tabla de planificacion de una categoria, con campos opcionales identificados por bip:, id: o name:.", new JsonObject { ["category"] = Text("Categoria OST_*.", 100, "^OST_[A-Za-z0-9_]+$"), ["name"] = Text("Nombre.", 250), ["fields"] = Fields() }, new[] { "category", "name" }, write: true);
        Add("add_schedule_fields", "Agrega campos a una tabla existente; los selectores deben resolver un unico campo agregable.", new JsonObject { ["scheduleId"] = Id(), ["fields"] = Fields() }, new[] { "scheduleId", "fields" }, write: true);
        Add("create_text_note", "Crea texto en una vista usando un tipo de texto cargado o el predeterminado.", new JsonObject { ["viewId"] = Id(), ["point"] = Point(), ["text"] = Text("Contenido.", 10000), ["typeId"] = Id(), ["unit"] = Unit() }, new[] { "viewId", "point", "text" }, write: true);
        Add("create_tag", "Etiqueta un elemento visible en una vista, con tipo de etiqueta cargado opcional.", new JsonObject { ["viewId"] = Id(), ["elementId"] = Id(), ["point"] = Point(), ["tagTypeId"] = Id(), ["leader"] = Bool(), ["unit"] = Unit() }, new[] { "viewId", "elementId", "point" }, write: true);
        Add("create_dimension", "Crea cota lineal usando referencias estables de geometria, ejes o niveles obtenidas de Revit.", new JsonObject { ["viewId"] = Id(), ["start"] = Point(), ["end"] = Point(), ["references"] = ArrayOf(Text("Representacion estable de Reference.", 2000), 2, 50), ["typeId"] = Id(), ["unit"] = Unit() }, new[] { "viewId", "start", "end", "references" }, write: true);
        Add("hide_elements_in_view", "Oculta o muestra elementos permanentemente en una vista; hide=false revierte la ocultacion.", new JsonObject { ["viewId"] = Id(), ["elementIds"] = Ids(), ["hide"] = Bool() }, new[] { "viewId", "elementIds", "hide" }, write: true);
        Add("override_element_graphics", "Sobrescribe color de linea/superficie y transparencia en una vista; reset=true limpia los overrides de esos elementos.", new JsonObject { ["viewId"] = Id(), ["elementIds"] = Ids(), ["color"] = ArrayOf(Integer(0, 255), 3, 3), ["transparency"] = Integer(0, 100), ["reset"] = Bool() }, new[] { "viewId", "elementIds" }, write: true);

        foreach (string name in new[] { "create_pipes", "create_ducts" })
            Add(name, "Crea tramos MEP rectos con tipo, sistema y nivel cargados. Dimensiones y puntos en unit; la seleccion de accesorios y recorridos no es automatica.", new JsonObject { ["segments"] = Segments(), ["typeId"] = Id(), ["systemTypeId"] = Id(), ["levelId"] = Id(), ["diameter"] = Number(.000001, 100000, "Diametro opcional."), ["width"] = Number(.000001, 100000, "Ancho de conducto rectangular."), ["height"] = Number(.000001, 100000, "Alto de conducto rectangular."), ["unit"] = Unit() }, new[] { "segments", "typeId", "systemTypeId", "levelId" }, write: true);
        foreach (string name in new[] { "create_cable_trays", "create_conduits" })
            Add(name, "Crea bandejas portacables o tubos electricos por segmentos con tipo y nivel cargados.", new JsonObject { ["segments"] = Segments(), ["typeId"] = Id(), ["levelId"] = Id(), ["diameter"] = Number(.000001, 100000, "Diametro para tubo electrico."), ["width"] = Number(.000001, 100000, "Ancho de bandeja."), ["height"] = Number(.000001, 100000, "Alto de bandeja."), ["unit"] = Unit() }, new[] { "segments", "typeId", "levelId" }, write: true);
        Add("create_electrical_circuit", "Crea un circuito con dispositivos electricos compatibles y tablero opcional. Requiere conectores electricos configurados en las familias.", new JsonObject { ["elementIds"] = Ids(), ["systemType"] = Text("ElectricalSystemType; predeterminado PowerCircuit.", 50), ["panelId"] = Id() }, new[] { "elementIds" }, write: true);
        Add("connect_connectors", "Conecta dos conectores compatibles; la herramienta no enruta automaticamente un sistema completo.", new JsonObject { ["a"] = Connector(), ["b"] = Connector() }, new[] { "a", "b" }, write: true);
        Add("create_mep_fitting", "Crea union, codo, transicion o tee usando conectores compatibles y familias de accesorios cargadas.", new JsonObject { ["kind"] = Text("elbow, union, transition o tee.", 20, "^(elbow|union|transition|tee)$"), ["connectors"] = ArrayOf(Connector(), 2, 3) }, new[] { "kind", "connectors" }, write: true);

        Add("load_family", "Carga una familia RFA local en el proyecto; no sobrescribe silenciosamente una familia ya cargada.", new JsonObject { ["path"] = Text("Ruta absoluta al archivo RFA.", 1000) }, new[] { "path" }, write: true);
        Add("save_document", "Guarda el documento, o SaveAs con path. overwrite=false de forma predeterminada. La escritura de archivos no es una transaccion reversible del modelo.", new JsonObject { ["path"] = Text("Ruta absoluta RVT para Guardar como.", 1000), ["overwrite"] = Bool(), ["compact"] = Bool() }, write: true);
        Add("synchronize_with_central", "Sincroniza un documento compartido con su central. Puede tardar mas que el tiempo de espera; recuperar por operationId. No revierte cambios ya enviados al central.", new JsonObject { ["comment"] = Text("Comentario.", 500), ["relinquish"] = Bool() }, write: true);
        Add("close_document", "Cierra un documento inactivo; saveChanges=false por defecto. El documento activo debe cambiarse o cerrarse manualmente desde Revit.", new JsonObject { ["saveChanges"] = Bool() }, write: true);
        Add("open_document", "Abre y activa un proyecto RVT local. No modifica opciones de trabajo compartido ni recuperacion.", new JsonObject { ["path"] = Text("Ruta absoluta RVT.", 1000) }, new[] { "path" }, write: true, global: true);
        Add("new_project", "Crea un proyecto desde una plantilla RTE o unidades metricas, lo guarda en una ruta RVT nueva y lo abre. No sobrescribe archivos existentes.", new JsonObject { ["path"] = Text("Ruta absoluta RVT nueva.", 1000), ["templatePath"] = Text("Plantilla RTE opcional.", 1000) }, new[] { "path" }, write: true, global: true);
        JsonObject ParameterSpec() => new() {
            ["name"] = Text("Nombre unico del parametro.", 200), ["dataType"] = Text("ParameterType de Revit 2021: Text, Length, Area, Volume, Number, Integer, YesNo, Material, etc.", 80),
            ["group"] = Text("BuiltInParameterGroup; predeterminado PG_DATA.", 80), ["isInstance"] = Bool(),
            ["guid"] = Text("GUID estable de definicion compartida; obligatorio para parametros de proyecto/compartidos.", 36, "^[a-fA-F0-9-]{36}$"), ["description"] = Text("Descripcion.", 1000) };
        Add("list_project_parameters", "Lista parametros compartidos y vinculaciones de proyecto, incluyendo categorias y tipo/ejemplar.");
        Add("create_shared_parameter", "Crea una definicion compartida en el documento sin vincularla a categorias. Usa un archivo temporal propio y restaura la configuracion de parametros compartidos del usuario.", ParameterSpec(), new[] { "name", "dataType", "guid" }, write: true);
        var projectSpec = ParameterSpec(); projectSpec["categories"] = ArrayOf(Text("Categoria OST_*.", 100), 1, 50);
        Add("create_project_parameter", "Crea un parametro de proyecto basado en definicion compartida GUID y lo vincula a categorias como tipo o ejemplar. No crea parametros de proyecto no compartidos.", projectSpec, new[] { "name", "dataType", "guid", "categories", "isInstance" }, write: true);
        Add("bind_project_parameter", "Vincula una definicion compartida existente a categorias. Conserva categorias previas y rechaza cambiar tipo/ejemplar para no perder valores.", new JsonObject { ["parameterId"] = Id(), ["categories"] = ArrayOf(Text("Categoria OST_*.", 100), 1, 50), ["isInstance"] = Bool(), ["group"] = Text("BuiltInParameterGroup; PG_DATA por defecto.", 80) }, new[] { "parameterId", "categories", "isInstance" }, write: true);
        Add("list_family_templates", "Descubre plantillas RFT de la instalacion; paginacion por indice.", new JsonObject { ["nameContains"] = Text("Filtro de ruta/nombre.", 200), ["afterIndex"] = Integer(0, int.MaxValue), ["limit"] = Integer(1, 200) }, global: true);
        Add("new_family_document", "Crea una familia desde una plantilla RFT, guarda un RFA nuevo y devuelve documentId. El documento queda abierto en segundo plano; no sobrescribe archivos.", new JsonObject { ["templatePath"] = Text("Ruta absoluta RFT.", 1000), ["path"] = Text("Ruta absoluta RFA nueva.", 1000) }, new[] { "templatePath", "path" }, write: true, global: true);
        Add("list_family_parameters", "Lista parametros, formulas, asociaciones y valores del tipo actual del documento de familia.");
        Add("list_family_types", "Lista tipos y tipo actual del documento de familia.");
        var familySpec = ParameterSpec(); familySpec["shared"] = Bool();
        Add("create_family_parameter", "Crea parametro de familia normal o compartido (shared=true requiere guid), de tipo o ejemplar.", familySpec, new[] { "name", "dataType", "isInstance" }, write: true);
        Add("create_family_type", "Crea un tipo de familia y lo establece como actual.", new JsonObject { ["name"] = Text("Nombre unico.", 200) }, new[] { "name" }, write: true);
        JsonObject ScalarValue(bool boolean = false) => new() { ["anyOf"] = boolean
            ? new JsonArray(new JsonObject { ["type"] = "string", ["maxLength"] = 4000 }, new JsonObject { ["type"] = "number" }, new JsonObject { ["type"] = "boolean" })
            : new JsonArray(new JsonObject { ["type"] = "string", ["maxLength"] = 4000 }, new JsonObject { ["type"] = "number" }) };
        var value = ScalarValue(true);
        Add("set_family_parameter_values", "Asigna valores por nombre exacto al tipo elegido o actual; revierte el lote si falla la regeneracion. Los Double requieren unit (internal, meters, millimeters, feet o Forge ID). Material usa ID de material.", new JsonObject { ["typeName"] = Text("Tipo opcional; debe existir.", 200), ["changes"] = ArrayOf(Obj(new JsonObject { ["parameter"] = Text("Nombre exacto.", 200), ["value"] = value, ["unit"] = Text("Unidad explicita para Double.", 200) }, new[] { "parameter", "value" }), 1, 100) }, new[] { "changes" }, write: true);
        var formula = Text("Formula Revit sin signo igual, o vacia para eliminarla.", 2000); formula["minLength"] = 0;
        Add("set_family_formula", "Asigna formula nativa Revit a un parametro de familia. formula vacia elimina la formula. Revit valida dependencias, unidades y ciclos.", new JsonObject { ["parameter"] = Text("Nombre exacto.", 200), ["formula"] = formula }, new[] { "parameter", "formula" }, write: true);
        Add("associate_family_parameter", "Asocia un parametro editable de un elemento de la familia a un parametro de familia compatible.", new JsonObject { ["elementId"] = Id(), ["parameter"] = Text("Selector bip:, id:, guid: o name:.", 256), ["familyParameter"] = Text("Nombre exacto de parametro de familia.", 200) }, new[] { "elementId", "parameter", "familyParameter" }, write: true);
        Add("create_family_extrusion", "Crea extrusion solida o vacia con contorno XY cerrado implicitamente en Z=offset y profundidad positiva. No incluye restricciones automaticas del perfil.", new JsonObject { ["points"] = ArrayOf(Point(), 3, 100), ["depth"] = Number(.001, 100000, "Profundidad positiva."), ["offset"] = Number(-100000, 100000, "Cota inicial."), ["isSolid"] = Bool(), ["materialId"] = Id(), ["unit"] = Unit() }, new[] { "points", "depth", "isSolid" }, write: true);
        Add("combine_family_forms", "Combina formas solidas/vacias de una familia; los vacios intersectantes cortan los solidos segun Revit.", new JsonObject { ["elementIds"] = Ids() }, new[] { "elementIds" }, write: true);
        Add("create_family_reference_plane", "Crea plano de referencia nativo para restricciones en una vista de la familia.", new JsonObject { ["viewId"] = Id(), ["start"] = Point(), ["end"] = Point(), ["cutVector"] = Point(), ["name"] = Text("Nombre unico.", 200), ["unit"] = Unit() }, new[] { "viewId", "start", "end", "cutVector", "name" }, write: true);
        Add("list_family_reference_planes", "Lista planos de referencia y referencias estables para cotas y alineaciones.");
        Add("create_family_dimension", "Crea cota lineal etiquetada con un parametro de longitud o bloqueada. Usa referencias estables y una vista de familia.", new JsonObject { ["viewId"] = Id(), ["start"] = Point(), ["end"] = Point(), ["references"] = ArrayOf(Text("Referencia estable.", 2000), 2, 2), ["familyParameter"] = Text("Nombre de parametro de longitud opcional.", 200), ["locked"] = Bool(), ["unit"] = Unit() }, new[] { "viewId", "start", "end", "references" }, write: true);
        Add("create_family_alignment", "Crea alineacion bloqueada entre dos referencias ya geometricamente alineadas en una vista de familia.", new JsonObject { ["viewId"] = Id(), ["references"] = ArrayOf(Text("Referencia estable.", 2000), 2, 2) }, new[] { "viewId", "references" }, write: true);
        Add("create_material_takeoff", "Crea computo nativo de materiales por categoria o multicategoria si se omite category; campos opcionales.", new JsonObject { ["category"] = Text("Categoria OST_* opcional.", 100), ["name"] = Text("Nombre unico.", 250), ["fields"] = Fields() }, new[] { "name" }, write: true);
        Add("get_material_quantities", "Lee area y volumen nativos de materiales por elemento y agregados de esta pagina; area de pintura separada. No suma paginas ni elementos de vinculos. Unidades m2 y m3.", new JsonObject { ["elementIds"] = Ids(), ["category"] = Text("Categoria OST_* alternativa a elementIds.", 100), ["viewId"] = Id(), ["includePaint"] = Bool(), ["limit"] = Integer(1, 200), ["afterId"] = Integer(0, int.MaxValue) });
        var fieldSetting = Obj(new JsonObject { ["fieldId"] = Integer(0, int.MaxValue), ["heading"] = Text("Encabezado.", 200), ["hidden"] = Bool(), ["totals"] = Bool(), ["unitId"] = Text("Forge ID de unidad compatible.", 200), ["accuracy"] = Number(.000000001, 1000000, "Incremento de redondeo en las unidades del campo; p.ej. 0.001 para tres decimales.") }, new[] { "fieldId" });
        var sortSetting = Obj(new JsonObject { ["fieldId"] = Integer(0, int.MaxValue), ["descending"] = Bool(), ["showHeader"] = Bool(), ["showFooter"] = Bool(), ["showFooterTitle"] = Bool(), ["showFooterCount"] = Bool(), ["showBlankLine"] = Bool() }, new[] { "fieldId" });
        var filterSetting = Obj(new JsonObject { ["fieldId"] = Integer(0, int.MaxValue), ["operator"] = Text("ScheduleFilterType: Equal, GreaterThan, Contains, HasValue, etc.", 80), ["valueKind"] = Text("string, double, integer, elementId o none.", 20, "^(string|double|integer|elementId|none)$"), ["value"] = ScalarValue(), ["unitId"] = Text("Forge ID para filtros numericos; predeterminado internal.", 200) }, new[] { "fieldId", "operator", "valueKind" });
        Add("configure_schedule", "Configura tabla o computo: columnas, unidades, totales, desglose, agrupacion/orden y filtros. sortGroups y filters reemplazan esas listas completas cuando se suministran. IDs de get_schedule_fields.", new JsonObject { ["scheduleId"] = Id(), ["fields"] = ArrayOf(fieldSetting, 0, 50), ["sortGroups"] = ArrayOf(sortSetting, 0, 4), ["filters"] = ArrayOf(filterSetting, 0, 8), ["isItemized"] = Bool(), ["showGrandTotal"] = Bool(), ["grandTotalTitle"] = Text("Titulo total.", 200), ["showTitle"] = Bool(), ["showHeaders"] = Bool() }, new[] { "scheduleId" }, write: true);
        Add("get_schedule_data", "Lee celdas de la tabla/computo tal como Revit las presenta, con encabezados, grupos y totales. Paginacion de filas; hasta 4000 celdas por llamada.", new JsonObject { ["scheduleId"] = Id(), ["startRow"] = Integer(0, int.MaxValue), ["limit"] = Integer(1, 200) }, new[] { "scheduleId" });
        foreach (string format in new[] { "dwg", "ifc", "image", "schedule_csv" })
            Add("export_" + format, "Exporta " + format + " a una carpeta local. Requiere nombre de salida nuevo; no sobrescribe archivos. IFC depende del exportador disponible en Revit.", new JsonObject { ["directory"] = Text("Carpeta absoluta de destino.", 1000), ["name"] = Text("Nombre base sin extension.", 200), ["viewIds"] = Ids(), ["scheduleId"] = Id(), ["pixelSize"] = Integer(64, 16000) }, format == "schedule_csv" ? new[] { "directory", "name", "scheduleId" } : format is "dwg" or "image" ? new[] { "directory", "name", "viewIds" } : new[] { "directory", "name" }, write: true);
    }
}
