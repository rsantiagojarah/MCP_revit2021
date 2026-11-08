# Validación en Revit 2021

Este procedimiento valida el complemento sobre una copia de un modelo de ensayo. Las pruebas automáticas usan un simulador para comprobar protocolo y transporte; no verifican el comportamiento interno del motor de Revit.

**Preparación**

1. Cerrar Revit e instalar con `scripts/Install-Addin.ps1`.
2. Abrir Revit 2021 y un proyecto de prueba con algunos muros, puertas, tipos y parámetros editables.
3. Verificar que Estado MCP muestre una instancia activa.
4. Configurar el cliente con `artifacts/package/mcp.config.json`.
5. Ejecutar `list_revit_instances`, `list_documents` y `get_document_info`. Registrar los IDs y la revisión.

**Consultas**

| Prueba | Resultado esperado |
|---|---|
| Seleccionar varios elementos y llamar `get_selection` | IDs coincidentes con la selección de Revit. |
| Consultar selección de otro documento abierto | `DOCUMENT_NOT_ACTIVE`. |
| Buscar `OST_Walls` y filtrar por tipo | Solo instancias de la categoría y tipo solicitados. |
| Buscar con `viewId` | Solo elementos que el colector de esa vista considere visibles. |
| Filtrar `ALL_MODEL_MARK` por igualdad de texto | Coincide con los valores del modelo. |
| Paginar usando `nextAfterId` | Sin duplicados si el modelo no cambia. |
| Cambiar el modelo entre páginas y enviar `expectedRevision` | `REVISION_CONFLICT`. |
| Leer parámetros por `bip`, GUID, ID y nombre | Valores coincidentes con Propiedades de Revit. |
| Consultar un nombre de parámetro ambiguo | `AMBIGUOUS_PARAMETER`. |
| Cerrar y reabrir un documento | Se asigna otro `documentId`; el anterior se rechaza. |

**Escrituras**

La herramienta `create_wall_rectangle` se valida en un proyecto de ensayo: previsualizar un recinto de 4 x 3 m entre ejes y 2,70 m de altura; comprobar que todavía no existen muros; aplicar con la revisión recibida y un GUID nuevo; comprobar cuatro IDs de muro, nivel, tipo y altura. Repetir exactamente la solicitud debe recuperar los mismos IDs. Un fallo de dimensión, nivel o tipo debe dejar el modelo sin cambios. Comprobar Deshacer desde Revit. Si la DLL se actualizó mientras Revit estaba abierto, reiniciar primero para cargarla.

1. Leer Marca y Comentarios de dos elementos y registrar los valores originales.
2. Previsualizar un lote de cambios. Comprobar que el modelo no cambia y que se devuelve una revisión.
3. Aplicar el lote con un GUID nuevo y esa revisión. Comprobar valores y una única operación en Deshacer.
4. Reenviar exactamente la misma operación. Comprobar que devuelve el resultado original sin crear otra operación de Deshacer.
5. Reutilizar el GUID con otro contenido. Esperar `OPERATION_ID_CONFLICT`.
6. Proponer un lote que incluya un parámetro de solo lectura. Comprobar que no cambia ningún elemento.
7. Probar un fallo durante una modificación o durante el commit. Comprobar que se revierte el lote y que no queda un diálogo de fallos abierto.
8. Modificar el modelo después de la previsualización. Aplicar con la revisión anterior y comprobar `REVISION_CONFLICT`.
9. Leer un parámetro Double; escribir un valor con una unidad Forge compatible. Verificar conversión en Propiedades.
10. Probar una unidad de otra magnitud y un Double sin unidad. Comprobar rechazo sin cambios.
11. Modificar un parámetro de tipo usando explícitamente el ID del tipo y revisar su efecto en las instancias.
12. Usar Deshacer y comprobar que se recuperan los valores originales. No guardar el modelo de ensayo.

**Disponibilidad y varias instancias**

- Abrir dos procesos de Revit y comprobar que se distinguen por `instanceId` y PID.
- Consultar o modificar el documento de una instancia y comprobar que la otra no se ve afectada.
- Dejar Revit ocupado durante más de 25 segundos. Una solicitud que venció en cola debe devolver `DEADLINE_EXCEEDED` y no ejecutarse al liberar Revit.
- Interrumpir la conexión después de iniciar una escritura y consultar `get_operation_status` con el mismo ID al reconectar. Verificar el resultado en el modelo.
- Cerrar Revit y comprobar que la instancia deja de aparecer. Un reinicio debe tener otro `instanceId`; el historial de escritura anterior no se conserva.

**Rendimiento**

Medir al menos 30 consultas repetidas para un modelo pequeño y uno representativo, anotando mediana y percentil 95 de `queueMs`, `apiMs` y `totalMs`. Comparar lecturas agrupadas con consultas individuales y escrituras en lote con operaciones separadas. Separar la latencia del cliente de IA. Las métricas del simulador solo describen el puente; no representan el coste de Revit.

Registrar versión exacta de Revit, tamaño del modelo, operación, cantidad de elementos y cualquier fallo antes de dar por validada esta fase.
