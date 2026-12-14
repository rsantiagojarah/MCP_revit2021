# Revit MCP 2021

MCP local para Revit 2021 con **141 herramientas** de consulta, modelado con arcos, edición, documentación, MEP, familias paramétricas, cómputos de materiales y archivos. Versión 1.3.0. El complemento usa C# y .NET Framework 4.8; el servidor usa .NET 10 y el SDK oficial MCP. La comunicación con el cliente es por stdio y con Revit por Named Pipes.

**Estado de esta entrega**

- **Versión 1.3 (modelado): 54 comprobaciones reales aprobadas, 0 fallidas** en Revit 2021 con el complemento 1.3.0.0. Añade arcos en muros, vigas, ejes, líneas, suelos y cubiertas; restricción superior de muros; huecos en suelos, cubiertas y patinillos; edición de curvas, partir, esquinas y uniones de geometría; barandillas y muros cortina con rejilla y montantes. Documentos de cada funcionalidad en `02-DOCS/wiki/ftd/`.

- Complemento compilado contra las DLL instaladas de Revit 2021, sin advertencias ni errores.
- Servidor principal compilado y publicado con .NET 10 y el SDK oficial MCP 1.3.0. También existe un modo local con .NET 8 sin paquetes externos.
- Pruebas automáticas de protocolo, cola y comunicación real entre procesos .NET 8 / .NET Framework 4.8. El simulador no carga ni modifica un modelo de Revit.
- SDK .NET 10 instalado en `.tools/dotnet`; NuGet accesible y compilación principal comprobada. Las pruebas cubren también el servidor MCP oficial mediante stdio.
- Complemento instalado y consultas comprobadas sobre el proyecto activo de Revit 2021: documentos, niveles, tipos de muro, muros y selección.
- Creación real mediante MCP comprobada: cuatro muros de 20 cm, recinto de 4 x 3 m entre ejes y altura de 2,70 m en Nivel 1. La repetición recuperó los mismos IDs sin duplicar elementos.
- **15/15 pruebas automáticas aprobadas**, incluidas las condiciones de escritura de todo el catálogo, la consulta de estado mientras otra escritura está en curso y los esquemas de autoría de familias y tablas.
- **68 comprobaciones reales de la versión 1.2 aprobadas, 0 fallidas**: familia paramétrica con fórmulas, cotas y alineaciones, sólidos/vacíos, parámetros compartidos y vinculaciones, áreas/volúmenes y cómputos con filtros, agrupaciones, totales y precisión. Se verificó la DLL 1.2.0.0 cargada en la instancia de ensayo. [Guía y evidencia](docs/FAMILIAS_MATERIALES_PARAMETROS.md).
- La validación histórica de la versión 1.1 obtuvo **94 comprobaciones reales aprobadas, 0 fallidas y 5 omitidas por requisitos del modelo de ensayo**. Incluyó elementos arquitectónicos, estructurales y MEP, documentación, archivos y exportaciones DWG, IFC, PNG y CSV.
- Las cinco comprobaciones omitidas necesitan familias de zapatas aisladas, accesorios MEP, dispositivos eléctricos o un modelo compartido con central. El informe y sus límites están en [docs/VALIDACION_AMPLIACION.md](docs/VALIDACION_AMPLIACION.md).
- La validación inicial de 12 casos sobre el recinto de cuatro muros se conserva en `artifacts/live-created-rectangle.json` y `artifacts/live-validation.json`.

La configuración principal es la recomendada para continuar el desarrollo. El modo local queda disponible para comprobaciones sin descargas.

**Inicio con el paquete ya preparado**

Desde PowerShell, situado en esta carpeta:

```powershell
# 1. Con Revit cerrado, instalar el complemento para tu usuario.
.\scripts\Install-Addin.ps1

# 2. Abrir Revit 2021 y un documento.
#    Complementos > MCP 2021 > Estado MCP muestra la instancia y la carpeta de registros.

# 3. Comprobar que el servidor descubre el complemento.
.\scripts\Start-Mcp.ps1 -Diagnose
```

Incorpora el contenido de `artifacts/package/mcp.config.json` a la configuración MCP de tu cliente. Ese archivo incluye la ruta absoluta del servidor. El cliente debe poder iniciar servidores locales por stdio.

El cliente arranca el servidor automáticamente. No hace falta abrir otra consola para mantenerlo ejecutándose. `Start-Mcp.ps1` sin `-Diagnose` sirve para una ejecución manual por stdio y espera mensajes MCP; no es una interfaz de chat.

La instalación copia únicamente `RevitMcp.Addin.dll` y `RevitMcp.Contracts.dll` a `%LOCALAPPDATA%\RevitMcp2021\addin`, y crea `%APPDATA%\Autodesk\Revit\Addins\2021\RevitMcp2021.addin`. No copia las DLL de Autodesk. Los binarios del servidor permanecen en el proyecto; si mueves la carpeta, regenera la configuración MCP.

El manifiesto de revisión, que apunta al paquete del proyecto, está en `artifacts/install/RevitMcp2021.addin`. Generarlo no instala el complemento.

**Compilar y probar**

Si NuGet responde con HTTP 200 desde tu PowerShell, puedes preparar la variante oficial en un solo paso:

```powershell
.\scripts\Prepare-Official.ps1
```

El script comprueba NuGet, utiliza un SDK .NET 10 existente o descarga el instalador oficial de Microsoft para colocarlo en `.tools/dotnet` dentro del proyecto. Luego restaura los paquetes, compila y ejecuta las pruebas. No necesita permisos de administrador ni cambia el PATH permanente. Conserva un registro en `artifacts/prepare-official.log`. La instalación local sigue el mecanismo [dotnet-install de Microsoft](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-install-script).

Los scripts de compilación y ejecución conservan la ruta del `dotnet.exe` elegido en la configuración generada, para que el cliente también pueda utilizar el runtime local.

Modo principal: Windows x64, Revit 2021, SDK .NET 10, herramientas de desarrollo de .NET Framework 4.8 y acceso a NuGet:

```powershell
.\scripts\Build.ps1
.\scripts\Test.ps1 -SkipBuild
```

Modo local sin descargas: SDK .NET 8 y el runtime de .NET Framework instalado con Revit:

```powershell
.\scripts\Test.ps1 -Offline
```

Este último comando compila el complemento, servidor, simulador y pruebas; publica `artifacts/package`; prepara el manifiesto y ejecuta las pruebas. El modo offline usa los ensamblados del runtime de .NET Framework para verificar la compilación. Para el desarrollo normal utiliza el Developer Pack de .NET Framework 4.8.

Para otra ruta de Revit:

```powershell
.\scripts\Build.ps1 -Offline -RevitInstallDir 'D:\Autodesk\Revit 2021'
```

Las pruebas de integración deben ejecutarse en Windows. Los resultados se guardan en `artifacts/test-results.txt`. Para desactivar la carga del complemento, cierra Revit y ejecuta `scripts/Uninstall-Addin.ps1`.

**Herramientas disponibles**

El [catálogo completo de 141 herramientas](docs/HERRAMIENTAS.md) incluye argumentos, contratos y límites. Los esquemas JSON del servidor están en [docs/tool-catalog.json](docs/tool-catalog.json). La guía [Familias, materiales y parámetros](docs/FAMILIAS_MATERIALES_PARAMETROS.md) describe las 23 herramientas de la versión 1.2 y sus flujos de uso.

| Grupo | Funciones principales |
|---|---|
| Consultas | Documentos, selección, elementos, tipos, parámetros, geometría resumida, conectores, advertencias y vínculos. |
| Edición | Parámetros por lotes, mover, copiar, girar, reflejar, eliminar, fijar, cambiar tipos y agrupar. |
| Modelado | Niveles, rejillas, muros, suelos, cubiertas, familias, vigas, cimentaciones de muro, escaleras, habitaciones y espacios. |
| Documentación | Vistas, secciones, planos, tablas, textos, etiquetas, cotas y gráficos. |
| MEP | Tuberías, conductos, bandejas, tubos eléctricos, conectores, accesorios y circuitos eléctricos. |
| Archivos | Familias, proyectos, guardado, sincronización y exportación DWG, IFC, imagen y CSV. |
| Autoría de familias | RFA nuevos desde RFT, extrusiones sólidas/vacías, cotas etiquetadas, planos, alineaciones, parámetros, fórmulas y tipos. |
| Cuantificación | Cómputos de materiales nativos, áreas y volúmenes, filtros, agrupaciones y totales. |
| Definición de parámetros | Parámetros compartidos y de proyecto por categorías, tipo/ejemplar, además de parámetros de familia normales o compartidos. |

Herramientas de entrada y compatibilidad con la primera versión:

| Herramienta | Uso |
|---|---|
| `list_revit_instances` | Descubre instancias activas del complemento. |
| `list_documents` | Devuelve documentos abiertos, ID de sesión y revisión. |
| `get_document_info` | Lee información y revisión actual del documento. |
| `get_selection` | Lee la selección del documento activo, paginada. |
| `find_elements` | Busca instancias por categoría, tipo, vista, nombre o igualdad de un parámetro de texto. |
| `list_types` | Lista tipos y familias con paginación. |
| `get_element_parameters` | Lee parámetros explícitos de varios elementos. |
| `set_parameters_batch` | Previsualiza o aplica cambios de parámetros en una transacción atómica. |
| `create_wall_rectangle` | Previsualiza o crea cuatro muros básicos en un rectángulo en el proyecto activo. |
| `get_operation_status` | Recupera el resultado de una escritura por su identificador. |

El flujo empieza con `list_revit_instances` y `list_documents`. Las demás herramientas requieren los IDs devueltos, sin seleccionar automáticamente la primera instancia ni el documento activo. Los `documentId` identifican una apertura del documento; cambia el ID al cerrarlo y volverlo a abrir. `get_selection` exige que ese documento esté activo.

Los resultados MCP incluyen texto JSON y, cuando el protocolo lo admite, `structuredContent`. Su estructura es `data` más `metrics`; los errores usan `isError=true` y un objeto `error` con código y mensaje.

**Ejemplo: consultar muros**

Sustituye los IDs de ejemplo por los de tu sesión. Argumentos para `find_elements`:

```json
{
  "instanceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "documentId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "category": "OST_Walls",
  "limit": 100
}
```

Si `hasMore=true`, usa `nextAfterId` como `afterId` e incluye la revisión recibida como `expectedRevision` para la página siguiente. Si el documento cambió, vuelve a consultar desde el principio. Una selección puede cambiar sin modificar la revisión del modelo; evita cambiarla durante su paginación.

El filtro opcional `parameterFilter` admite `builtInParameter` y `equals` para parámetros de almacenamiento String. Ejemplo: `{"builtInParameter":"ALL_MODEL_MARK","equals":"M-01"}`. No interpreta filtros numéricos como texto.

Argumentos para `get_element_parameters`:

```json
{
  "instanceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "documentId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "elementIds": [123456],
  "parameters": ["bip:ALL_MODEL_MARK", "bip:ALL_MODEL_INSTANCE_COMMENTS"]
}
```

Selectores admitidos:

- `bip:ALL_MODEL_MARK`: nombre estable de `BuiltInParameter`.
- `guid:xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx`: GUID de un parámetro compartido.
- `id:12345`: ID de un parámetro del elemento.
- `name:Comentarios`: nombre exacto y dependiente del idioma; se rechaza si es ambiguo.

Para modificar parámetros de tipo, consulta el tipo y utiliza su `elementId` explícitamente. No se redirigen automáticamente las escrituras desde una instancia hacia su tipo.

**Ejemplo: previsualizar y aplicar un lote**

Primero invoca `set_parameters_batch` con:

```json
{
  "instanceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "documentId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "dryRun": true,
  "changes": [
    { "elementId": 123456, "parameter": "bip:ALL_MODEL_MARK", "value": "M-01" }
  ]
}
```

La previsualización valida elementos, parámetros, tipos y unidades, y devuelve la revisión. No abre una transacción; algunas restricciones de Revit solo pueden comprobarse al aplicar el lote.

Para aplicar, envía los mismos cambios con `dryRun=false`, `expectedRevision` igual a la revisión obtenida y un nuevo `operationId` GUID. Puedes generarlo en PowerShell con `[guid]::NewGuid().ToString()`.

```json
{
  "instanceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "documentId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "dryRun": false,
  "expectedRevision": 0,
  "operationId": "4e2d2fde-0e1a-4f71-8a01-f58e3dd46792",
  "changes": [
    { "elementId": 123456, "parameter": "bip:ALL_MODEL_MARK", "value": "M-01" }
  ]
}
```

El lote completo se revierte si falla un cambio. También se revierte ante errores o advertencias del procesador de fallos de Revit para evitar diálogos sin atender. La herramienta no guarda el archivo ni sincroniza con el modelo central. El usuario puede revisar los cambios y usar Deshacer en Revit.

Para `Double`, `value` se lee en unidades internas de Revit. Al escribir debes indicar `unit`: `internal` o un identificador Forge compatible, como el `displayUnitId` que devuelve la lectura. Se comprueba que la unidad corresponda a la magnitud. `expectedValue`, cuando se utiliza, compara siempre el valor anterior en unidades internas. Los parámetros Integer y ElementId requieren números enteros; los String requieren texto.

**Crear un recinto mediante MCP**

`create_wall_rectangle` recibe `levelId` de `find_elements` con `category=OST_Levels` y `wallTypeId` de `list_types` con `category=OST_Walls`. Requiere un tipo de muro básico y el documento activo. Primero usa `dryRun=true`:

```json
{
  "instanceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "documentId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "levelId": 933,
  "wallTypeId": 16288,
  "width": 4,
  "depth": 3,
  "height": 2.7,
  "originX": 0,
  "originY": 0,
  "unit": "meters",
  "dryRun": true
}
```

Las dimensiones son entre ejes de muros; no representan la luz interior. Unidades admitidas: `meters`, `millimeters`, `feet`. Los lados deben superar dos espesores del tipo de muro y no exceder 100 m; la altura máxima es 50 m. La geometría debe respetar los límites de Revit.

Para aplicar, conserva la geometría de la previsualización, agrega `expectedRevision` y un nuevo `operationId` GUID, y cambia a `dryRun=false`. Los cuatro muros se crean en una sola transacción; cualquier fallo revierte el recinto. Por defecto se seleccionan y encuadran después del commit. No se crea suelo, techo ni puerta, ni se guarda el archivo. Una pérdida de respuesta se recupera con el mismo ID de operación, igual que en la edición de parámetros.

Si Revit sigue abierto con una DLL anterior, `scripts/Install-Addin.ps1 -StageUpdate` prepara los binarios en una carpeta versionada y actualiza el manifiesto para el próximo inicio, sin sobrescribir las DLL cargadas. Guarda tus documentos y reinicia Revit antes de utilizar la nueva herramienta.

Para reproducir la demostración desde un cliente stdio de prueba, `python scripts/create_demo.py` solo previsualiza y `python scripts/create_demo.py --apply` aplica el recinto al proyecto activo. Requiere el nivel `Nivel 1` y el tipo `Por defecto - 20 cm`; se pueden indicar otros con `--level` y `--wall-type`. Si hay varias instancias, exige `--instance`. El script guarda el ID de operación antes de enviar la escritura y conserva el resultado en `artifacts/demo-operation.json`; las ejecuciones posteriores consultan ese ID para evitar duplicados. Las comprobaciones de elementos creados se guardan en `artifacts/live-created-rectangle.json`. Este cliente usa MCP por stdio y no automatiza la interfaz de Revit.

**Reintentos y recuperación**

Si se pierde la respuesta de una escritura, el servidor devuelve `OUTCOME_UNKNOWN`. Consulta `get_operation_status` con el mismo `instanceId` y `operationId`:

- `pending_or_running`: espera y consulta otra vez.
- `completed`: incluye la respuesta original, tanto si tuvo éxito como si falló.
- `not_found`: no hay registro de ese ID en esa instancia. Comprueba que se trate de la misma sesión antes de decidir el siguiente paso.

Los reintentos con el mismo ID y contenido recuperan el resultado sin volver a ejecutar la escritura. Reutilizar el ID con otro contenido produce `OPERATION_ID_CONFLICT`. El historial conserva hasta 1024 escrituras por sesión y no expulsa silenciosamente entradas; al llenarse se rechazan nuevas escrituras. El historial es de memoria: no permite determinar resultados de una sesión de Revit que ya terminó.

Una solicitud que vence en la cola no se ejecutará después. Cancelar la espera MCP no fuerza la interrupción de una transacción ya iniciada; si hay incertidumbre, se consulta su ID de operación. El complemento comprueba el plazo antes de cada cambio y antes del commit para poder revertir el lote.

**Límites y rendimiento**

- Páginas de hasta 200 elementos; consultas de hasta 200 elementos, 50 selectores y 2000 valores en total.
- Escrituras de hasta 500 cambios. No se permite modificar dos veces el mismo parámetro en un lote.
- Mensajes del puente de hasta 2 MiB; resultados JSON del complemento limitados también por su serializador.
- Cola de hasta 64 solicitudes; historial de hasta 1024 escrituras; hasta 8 conexiones al complemento.
- Plazo habitual de Revit de 25 segundos y transporte de hasta 35 segundos. Las operaciones largas de archivos disponen de 110 y 125 segundos respectivamente. La consulta de estado usa una conexión independiente para poder recuperar el resultado mientras otra llamada continúa.
- Consultas con filtros nativos; respuestas compactas; conexión persistente por instancia; una transacción por lote.
- Las llamadas a la API se ejecutan en el hilo de Revit mediante `ExternalEvent`. Se procesan como máximo cuatro solicitudes por evento con un presupuesto entre solicitudes de 40 ms. Una llamada individual de la API puede superar ese presupuesto.
- No se mantienen cachés de elementos o parámetros. La geometría se devuelve resumida, sin mallas completas; añadir cachés queda sujeto a mediciones sobre modelos reales.

`metrics.queueMs`, `metrics.apiMs` y `metrics.totalMs` ayudan a distinguir la espera de Revit del tiempo de API y transporte. No hay una promesa de latencia: Revit puede estar ocupado, en edición o mostrando un diálogo. La velocidad de respuesta de la IA se mide aparte.

En la comprobación del proyecto pequeño de ensayo, la creación de cuatro muros y su encuadre tardó aproximadamente 640 ms de extremo a extremo. En 30 consultas `get_document_info`, la mediana fue 5,67 ms y el percentil 95 fue 9,89 ms. Estos resultados describen ese modelo y esa sesión, no el rendimiento de modelos grandes.

**Diagnóstico y configuración**

Los registros rotativos y el registro de instancias están en `%LOCALAPPDATA%\RevitMcp2021`. Cada registro de log rota a los 2 MiB y conserva una copia anterior. No se registran los valores completos enviados a las herramientas.

`REVIT_MCP_STATE_DIR` permite cambiar esa carpeta. Si se utiliza, Revit y el servidor deben heredar el mismo valor. Las pruebas lo apuntan a una carpeta aislada en `artifacts/test-state`.

Los pipes permiten acceso al usuario propietario y rechazan conexiones de red. El servidor usa conexiones locales y no abre puertos HTTP. Los registros de instancias se validan contra el PID y la fecha de inicio del proceso para ignorar sesiones antiguas.

Si el diagnóstico devuelve `[]`, comprueba que el complemento esté instalado, que Revit 2021 esté abierto y que Estado MCP indique que está activo. `DOCUMENT_NOT_FOUND` requiere volver a listar documentos. `REVISION_CONFLICT` requiere volver a consultar el modelo. Los errores `QUEUE_FULL` y `DEADLINE_EXCEEDED` requieren esperar a que Revit pueda atender solicitudes.

**Validación dentro de Revit y límites**

Los resultados de la ampliación están en [docs/VALIDACION_AMPLIACION.md](docs/VALIDACION_AMPLIACION.md). El procedimiento inicial está en [docs/VALIDACION_REVIT.md](docs/VALIDACION_REVIT.md). La validación en modelos grandes, las familias especializadas y la sincronización con central requieren entornos de ensayo adecuados.

Revit 2021 no ofrece creación nativa de cielos rasos ni exportación PDF nativa mediante las APIs utilizadas. Esta entrega tampoco implementa enrutado MEP automático, colocación de familias adaptativas o basadas en caras, todos los comandos del editor de familias ni toda la API analítica estructural. Los parámetros de proyecto nuevos se basan en definiciones compartidas con GUID; no se crean parámetros de proyecto no compartidos. Los totales numéricos de materiales abarcan la página consultada y no incluyen vínculos automáticamente. Las operaciones de archivo no son atómicas; una exportación puede continuar después de un timeout y debe consultarse por su ID antes de reintentarse.

**Código y referencias**

`src/RevitMcp.Addin` contiene la integración con la API; `src/RevitMcp.Server` contiene MCP, esquemas y cliente de pipes; `src/RevitMcp.Contracts` contiene los mensajes, framing y cola. El modo local implementa el subconjunto tools/ping/cancelación para MCP 2024-11-05, 2025-03-26 y 2025-06-18. El modo principal usa el SDK oficial.

Fuentes de compatibilidad: [requisitos de Revit 2021](https://help.autodesk.com/cloudhelp/2021/ENU/Revit-API/files/Revit_API_Developers_Guide/Introduction/Getting_Started/Welcome_to_the_Revit_Platform_API/Revit_API_Revit_API_Developers_Guide_Introduction_Getting_Started_Welcome_to_the_Revit_Platform_API_Development_Requirements_html.html), [External Events de Revit 2021](https://help.autodesk.com/cloudhelp/2021/ENU/Revit-API/files/Revit_API_Developers_Guide/Advanced_Topics/Revit_API_Revit_API_Developers_Guide_Advanced_Topics_External_Events_html.html), [SDK oficial MCP](https://github.com/modelcontextprotocol/csharp-sdk).
