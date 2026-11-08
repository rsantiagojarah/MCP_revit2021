# Familias, materiales y parámetros — versión 1.2.0

Esta ampliación incorpora 23 herramientas y eleva el catálogo de 95 a 118. Se mantiene el complemento .NET Framework 4.8 dentro de Revit 2021 y el servidor externo .NET 10 con el SDK oficial MCP.

Todas las escrituras comienzan con `dryRun=true`. Para aplicar se envían los mismos argumentos con `dryRun=false`, un `operationId` GUID nuevo y, para documentos, la `expectedRevision` obtenida en la previsualización. Una escritura de modelo usa una transacción y revierte si Revit rechaza sus cambios. Una previsualización no simula restricciones geométricas, ciclos de fórmulas ni todas las condiciones nativas.

## Parámetros

| Herramienta | Uso |
|---|---|
| `create_shared_parameter` | Crea una definición compartida dentro del proyecto, inicialmente sin categorías. |
| `create_project_parameter` | Crea la definición y la vincula a categorías como tipo o ejemplar. |
| `bind_project_parameter` | Vincula una definición compartida existente a categorías adicionales. |
| `list_project_parameters` | Consulta definiciones, GUID y vinculaciones. |
| `create_family_parameter` | Crea un parámetro de familia normal o compartido, de tipo o ejemplar. |

Los parámetros de proyecto nuevos son **parámetros compartidos vinculados al proyecto**, con GUID explícito. No se ofrece creación de parámetros de proyecto no compartidos. Se usan los tipos `ParameterType` de Revit 2021, como `Text`, `Length`, `Area`, `Volume`, `Number`, `Integer`, `YesNo` y `Material`; el tipo especial `FamilyType` no está admitido en esta herramienta.

Ejemplo de argumentos específicos para `create_project_parameter`:

```json
{
  "name": "CodigoPartida",
  "dataType": "Text",
  "guid": "d760053e-b3c9-4501-b44a-5e282d2dccd3",
  "group": "PG_DATA",
  "categories": ["OST_Walls", "OST_Floors"],
  "isInstance": true
}
```

Se agregan `instanceId`, `documentId` y los controles de escritura. El GUID identifica una definición estable; no debe inventarse uno diferente cada vez que se use el mismo parámetro en otros proyectos. Los nombres y GUID existentes se rechazan al crear. Para agregar categorías se usa `bind_project_parameter`, que conserva las anteriores y rechaza cambiar entre tipo y ejemplar para evitar pérdida de valores.

La creación usa un archivo temporal propio de definiciones y restaura `SharedParametersFilename` en `finally`. No edita el archivo de parámetros compartidos del usuario. La definición y el GUID quedan almacenados dentro del documento; no se entrega automáticamente un archivo TXT de biblioteca compartida.

## Creación de familias

1. `list_family_templates` descubre plantillas RFT instaladas. `new_family_document` crea y guarda un RFA nuevo desde una plantilla y devuelve su `documentId`. Permanece abierto en segundo plano.
2. `create_family_type` crea el tipo actual. `create_family_parameter` añade parámetros normales o compartidos; `shared=true` requiere un GUID explícito.
3. `create_family_extrusion` crea sólidos o vacíos mediante perfiles XY, profundidad positiva y desfase Z. `combine_family_forms` combina sólidos y vacíos intersectantes usando el motor de Revit.
4. `create_family_reference_plane`, `create_family_dimension` y `create_family_alignment` definen referencias, cotas etiquetadas o bloqueadas y alineaciones bloqueadas. Las referencias deben ser geométricamente compatibles.
5. `associate_family_parameter` conecta parámetros de elementos con parámetros de familia; por ejemplo `bip:EXTRUSION_END_PARAM` con una altura, o `bip:MATERIAL_ID_PARAM` con un material.
6. `set_family_parameter_values` asigna valores por lote al tipo actual o a `typeName`. Todo Double requiere unidad explícita: `internal`, `meters`, `millimeters`, `feet` o un Forge ID compatible.
7. `set_family_formula` asigna una fórmula nativa sin signo igual; una cadena vacía elimina la fórmula. Revit controla unidades, dependencias y ciclos.
8. `save_document` guarda el RFA. `load_family` lo carga en un proyecto y `create_family_instances` coloca ejemplares compatibles.

`list_family_types`, `list_family_parameters` y `list_family_reference_planes` permiten consultar el estado. `get_geometry_summary` con `includeReferences=true` incluye referencias de caras y, para las planas, origen en metros y normal; sirven para elegir las caras correctas al restringir la familia.

Este módulo implementa familias con extrusiones, vacíos y restricciones paramétricas. No implementa todos los comandos del editor: quedan fuera barridos, revoluciones, mezclas, creación adaptativa y flujos especializados de familias hospedadas. No agrega restricciones automáticas a un perfil: deben declararse con planos, cotas y alineaciones. Una familia nueva parte de una plantilla RFT compatible, igual que en el flujo habitual de Revit.

## Cuantificación de materiales

| Herramienta | Uso |
|---|---|
| `create_material_takeoff` | Crea un cómputo de materiales nativo por categoría o multicategoría. |
| `get_material_quantities` | Devuelve área y volumen nativos por par elemento/material y totales de la página. |
| `configure_schedule` | Configura columnas, unidades, agrupaciones, orden, filtros y totales. |
| `get_schedule_data` | Lee las celdas que presenta Revit, incluidos grupos y totales. |

Ejemplo de campos de un cómputo:

```json
{
  "category": "OST_GenericModel",
  "name": "Computo de materiales",
  "fields": ["bip:MATERIAL_NAME", "bip:MATERIAL_VOLUME", "bip:MATERIAL_AREA"]
}
```

Después se consultan `get_schedule_fields` y sus `fieldId` para configurar columnas y agrupación. `fields[].totals=true` requiere que Revit permita totalizar ese campo. `fields[].unitId` usa un Forge ID compatible y `fields[].accuracy` fija el incremento de redondeo en esas unidades (por ejemplo `0.001` para tres decimales). Sin precisión explícita se hereda el formato existente o del proyecto, que puede redondear a enteros. `sortGroups` admite hasta cuatro campos y `filters` hasta ocho filtros. Si esas propiedades se suministran, reemplazan sus listas completas; `[]` elimina la configuración correspondiente. `isItemized=false` agrupa los ejemplares. `showGrandTotal=true` muestra el total general.

Los filtros admiten operadores `ScheduleFilterType` nativos y valores de texto, Double, Integer o ElementId. Los filtros Double usan unidades internas salvo que se indique `unitId`. El cómputo puede colocarse en un plano con `place_view_on_sheet` y exportarse con `export_schedule_csv`.

`get_material_quantities` exige exactamente uno entre `elementIds` y `category`. Devuelve `areaM2`, `volumeM3` y, si `includePaint=true`, `paintedAreaM2` separado. Son cantidades nativas del elemento; el área no equivale necesariamente al área de envolvente ni a un metrado contractual. Sus `pageTotals` incluyen solamente la página actual. Para sumar un conjunto completo deben recorrerse las páginas con la revisión indicada y sumarse sus resultados sin duplicados. No se cuantifican automáticamente documentos vinculados.

`get_schedule_data` devuelve texto formateado; úsese `get_material_quantities` cuando se necesitan cantidades numéricas. La salida está limitada a 4000 celdas por llamada y admite paginación de filas.

## Validación

La ejecución final aprobó **68 comprobaciones nativas, sin fallos**, además de **15/15 pruebas automáticas**. La instancia de ensayo cargó el complemento 1.2.0.0 y los archivos finales quedaron guardados.

- [Informe nativo completo](../artifacts/authoring-20261108_004321/results.json).
- [Familia RFA creada](../artifacts/authoring-20261108_004321/MCP_Parametric_Block.rfa).
- [Proyecto RVT de ensayo](../artifacts/authoring-20261108_004321/MCP_Quantities.rvt).
- [Cómputo de materiales CSV](../artifacts/authoring-20261108_004321/MaterialQuantities.csv).
- [Vista 3D exportada](../artifacts/authoring-20261108_004321/Familias_MCP%20-%20Vista%203D%20-%20MCP%20Familias%20y%20Materiales.png).

La cota etiquetada y las alineaciones cambiaron el ancho del sólido a 0.75 m; su fórmula produjo una altura de 1.50 m. El volumen del bloque resultó 0.675 m³. Otro sólido de 1 m³ recibió un corte vacío de 0.25 m³ y quedó en 0.75 m³. Dos ejemplares de la familia sumaron **2.85 m³** en la consulta numérica, la tabla y su CSV. El CSV contiene filas de datos, subtotal y total general; no deben sumarse esas filas juntas como si todas fueran partidas independientes.

También se comprobaron eliminación y restauración de una fórmula, rechazo de fórmulas circulares con reversión de valores y fórmulas, unidades incompatibles, nombres de parámetros duplicados y cambios de vinculación tipo/ejemplar. Los filtros de tabla excluyeron los materiales indicados. La precisión explícita evitó el redondeo a enteros heredado del proyecto. La vista 3D y su guardado se hicieron después del informe de 68 casos; sus operaciones están en [presentation-operations.json](../artifacts/authoring-20261108_004321/presentation-operations.json).

Las pruebas automáticas incluyen esquemas, límites, controles de escritura y comunicación real del servidor con un puente .NET Framework. `scripts/validate_authoring.py --instance ID` ejecuta pruebas nativas sobre RFA y RVT nuevos dentro de `artifacts/authoring_FECHA_HORA`; nunca elige automáticamente una instancia de Revit. Se requiere un complemento 1.2.0.0 cargado. Cada escritura guarda su ID antes de enviarse y el informe conserva los argumentos y resultados. Ante un timeout se detiene para que se resuelva el estado antes de continuar.

El informe de cada ejecución queda en `artifacts/authoring_FECHA_HORA/results.json`. Una prueba fallida no significa que el modelo se haya guardado; los documentos de ensayo permanecen disponibles para revisión.

Referencias del fabricante: [parámetros compartidos y vinculaciones](https://help.autodesk.com/cloudhelp/2024/ENU/Revit-API/files/Revit_API_Developers_Guide/Basic_Interaction_with_Revit_Elements/Parameters/Revit_API_Revit_API_Developers_Guide_Basic_Interaction_with_Revit_Elements_Parameters_Shared_Parameters_html.html), [concepto de cómputo de materiales](https://help.autodesk.com/cloudhelp/2026/ENU/Revit-API-MainReference/files/html/f9d4a1d9-a8fb-5d21-e719-c7ea11c53897.htm). Estas páginas describen versiones posteriores; la compatibilidad de los métodos implementados se comprueba compilando y ejecutando contra las DLL locales de Revit 2021.
