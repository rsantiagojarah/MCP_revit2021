# Validación de la ampliación 1.1.0

La entrega expone 95 herramientas mediante el servidor .NET 10 y el SDK oficial MCP. El complemento se compiló contra las DLL instaladas de Autodesk Revit 2021 con cero errores y cero advertencias. Se comprobó mediante MCP que la instancia de ensayo cargó el complemento 1.1.0.0.

## Resultados

| Comprobación | Resultado |
|---|---|
| Pruebas automáticas de protocolo, esquemas, cola, escrituras e integración entre procesos | 14/14 aprobadas |
| Casos de integración en un modelo real de Revit 2021 | 94 aprobados, 0 fallidos, 5 omitidos |
| Descubrimiento mediante `tools/list` del servidor publicado | 95 herramientas |
| Exportación DWG, IFC, PNG y CSV | Archivos generados |
| Guardado, cierre de documento inactivo y reapertura | Aprobados |

Los 94 casos son comprobaciones de comportamiento, no una correspondencia de un caso por herramienta. Incluyen creación, lectura y edición de elementos, previsualizaciones y operaciones de archivo. No equivalen a validar todas las combinaciones de argumentos o todos los tipos de proyecto.

## Evidencia local

- [Resultado automático](../artifacts/test-results.txt).
- [Informe detallado de integración](../artifacts/native-validation/extended-results.json), con argumentos, resultados y métricas.
- [Modelo RVT de ensayo](../artifacts/native-validation/Model_20261108_000917.rvt).
- [DWG](../artifacts/native-validation/exports/mcp_dwg.dwg), [IFC](../artifacts/native-validation/exports/mcp_ifc.ifc), [imagen PNG](../artifacts/native-validation/exports/mcp_image%20-%20Vista%203D%20-%20MCP%20Test%203D.png) y [tabla CSV](../artifacts/native-validation/exports/mcp_schedule_csv.csv).
- [Catálogo y contratos](HERRAMIENTAS.md) y [esquemas JSON](tool-catalog.json).

La imagen se inspeccionó visualmente y contiene el modelo de ensayo. El IFC tiene las marcas de inicio y cierre STEP; esto no sustituye una comprobación de interoperabilidad en otro programa. El CSV contiene las columnas Marca y Comentarios; las celdas están vacías porque esos parámetros no tienen valores en los elementos del ensayo.

La primera exportación IFC superó el tiempo de espera anterior del transporte. Se recuperó su resultado satisfactorio mediante `get_operation_status`, sin repetir la exportación. La evidencia se conserva en [ifc-recovered-status.json](../artifacts/native-validation/ifc-recovered-status.json). Después se ampliaron los plazos para operaciones largas y se separó la conexión de consulta de estado; las pruebas automáticas comprueban que esta consulta responde durante una escritura en curso. No se repitió el caso IFC completo tras ese ajuste de plazos.

## Casos omitidos y requisitos

| Caso | Requisito que faltaba |
|---|---|
| `create_family_instances:footing` | Familia de zapata aislada compatible. La cimentación corrida de muro sí se creó. |
| `create_mep_fitting` | Accesorio compatible cargado y reglas de enrutamiento adecuadas. La conexión directa de dos tuberías sí se comprobó. |
| `electrical_device_fixture` | Familia adecuada de dispositivo eléctrico para preparar el ensayo. |
| `create_electrical_circuit` | Dispositivos y conectores eléctricos compatibles en el modelo. |
| `synchronize_with_central` | Modelo compartido con central de ensayo. |

Estas funciones están implementadas y compiladas; su comportamiento real en esos escenarios sigue pendiente. No se usó un modelo central de producción.

## Reproducción y límites

Ejecutar `scripts/Test.ps1 -SkipBuild` verifica el paquete compilado. `scripts/validate_extended.py` modifica exclusivamente el modelo indicado por `artifacts/native-validation/context.json`, cuya ruta debe estar dentro de esa carpeta. Para una nueva ejecución completa se necesita preparar un modelo de ensayo nuevo, actualizar los identificadores de instancia y documento y usar una carpeta de resultados nueva: los nombres de vistas y prefijos de exportación del ensayo pueden colisionar si se repiten sobre el mismo modelo. El informe actual recoge también las comprobaciones de recuperación y los casos completados después de la ejecución inicial del script.

El modelo final quedó guardado y abierto. Al cerrar y reabrir un documento cambia su `documentId`; el archivo `context.json` contiene el identificador posterior a la reapertura, mientras que las operaciones históricas del informe conservan el identificador que usaron originalmente.

Quedan por medir el rendimiento y comportamiento en modelos grandes, proyectos con familias especializadas y trabajo compartido. La API utilizada de Revit 2021 no incluye creación nativa de cielos rasos ni exportación PDF nativa. No se implementa enrutamiento MEP automático ni toda la API de Revit.
