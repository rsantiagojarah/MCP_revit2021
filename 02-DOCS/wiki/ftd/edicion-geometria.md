---
author: Ronald Jara
branch: master
status: done
---

# Edicion de geometria existente y uniones (F4)

## Intent

Hoy solo se pueden mover, copiar, rotar o reflejar elementos completos. Esta feature permite editar la curva de elementos existentes (extender, recortar, redibujar, partir, formar esquinas) y gestionar las uniones de geometria y de muros.

## Scope

Herramientas nuevas (todas las de escritura pasan por dryRun/operationId/expectedRevision):

- `set_location_curve` (`items: [{elementId, segment}]`, 1..100, `unit`): reemplaza `LocationCurve.Curve`. Segmento recto o arco (`mid`). Muros se mantienen horizontales a su cota actual. Admite muros, vigas/arriostramientos, lineas de modelo y detalle, tuberias, conductos, bandejas, tubos. No admite ejes (grids).
- `split_elements` (`items: [{elementId, point}]`): parte muros, vigas/arriostramientos, lineas (recta o arco), tuberias y conductos. Muros/vigas/lineas: `ElementTransformUtils.CopyElement` con traslacion cero y dos curvas nuevas. Tuberias y conductos: `PlumbingUtils.BreakCurve` / `MechanicalUtils.BreakCurve` (solo rectos). Devuelve `elementId` (primer tramo) y `newElementId`.
- `trim_extend_corner` (`pairs: [{first, second}]`, 1..50): prolonga/recorta dos muros o vigas rectos a la interseccion en planta; mueve el extremo mas cercano. Rechaza paralelos.
- `join_geometry`, `unjoin_geometry`, `switch_join_order` (`pairs`, 1..100) via `JoinGeometryUtils`; `get_joined_elements` (`elementIds`, solo lectura).
- `set_wall_join_allowed` (`elementIds`, `end`: start|end|both, `allowed`) via `WallUtils`.

Limites: sin ejes; sin conduits/cable trays en `split_elements` (Revit 2021 no expone API de corte); las puertas/ventanas alojadas quedan en el tramo original (si caen fuera de el, Revit puede avisar o reubicarlas); tuberias/conductos curvos o flexibles no se parten; `trim_extend_corner` solo lineas.

Archivos: `src/RevitMcp.Addin/Operations.GeometryEdit*.cs`, `src/RevitMcp.Server/ToolCatalog.GeometryEdit.cs`, `tests/RevitMcp.Tests/ModelingTests.GeometryEdit.cs`, `scripts/validate_edicion.py`.

## Checklist

- [x] Esquemas del catalogo para las 8 herramientas. Prueba: `ModelingTests.GeometryEdit` (acepta/rechaza entradas validas e invalidas).
- [x] Toda mutacion tiene dryRun/operationId/expectedRevision y no es readOnly; `get_joined_elements` es de solo lectura. Prueba: mismo test.
- [x] Miembros de la API existen en Revit 2021 (`JoinGeometryUtils.*`, `WallUtils.*WallJoinAtEnd`, `PlumbingUtils.BreakCurve`, `MechanicalUtils.BreakCurve`, `LocationCurve.Curve`, `Curve.Project`, `Curve.ComputeNormalizedParameter`, `ElementTransformUtils.CopyElement`). Prueba: busqueda en `RevitAPI.xml` y compilacion del complemento net48.
- [ ] Comportamiento en Revit (extender, arco, partir, esquina, uniones, banderas de union de muro). Prueba: `scripts/validate_edicion.py` en vivo, pendiente.

## Evidence

Salida observada de `scripts\Test.ps1` en el worktree `f4-edicion`:

```
PASS modeling: edit existing geometry and joins
...
20/20 tests passed.
```

Compilacion del complemento (net48) y del servidor (net10) sin errores.

## Next

Validacion en vivo tras el merge: `python scripts/validate_edicion.py --instance ID --document ID --level ID`. Revisar en particular: `CopyElement` con traslacion cero en muros, comportamiento de huecos alojados al partir, y `JoinGeometry` de muro contra suelo.


## Evidencia en vivo (2026-12-14)

- Revit 2021 (21.0.0.383) con el complemento 1.3.0.0 cargado, proyecto nuevo desde `DefaultMetric.rte` dedicado a esta validacion.
- Resultado: **17/17 PASS, 0 FAIL, 0 SKIP**. Informe: `artifacts/live-v13/final/edicion/results.json`.
- Suite automatica: `scripts/Test.ps1` 20/20, compilacion con 0 advertencias.
- Hallazgo en vivo corregido: Revit aceptaba `LocationCurve.Curve` de recta a arco en un muro, confirmaba la transaccion y dejaba la curva sin cambiar. `set_location_curve` ahora verifica tipo y extremos tras regenerar; si no coinciden revierte el lote con `CURVE_CHANGE_NOT_APPLIED`. Casos `set_location_curve:line_to_arc_rejected` y `set_location_curve:arc_to_arc` en PASS.
