---
author: Ronald Jara
branch: master
status: done
---

# Huecos en suelos, cubiertas y shafts (F3)

## Intent
Hasta ahora solo existia el hueco rectangular en muros. Se anaden huecos de contorno libre (lineas y arcos) en suelos, cubiertas, techos y losas, huecos verticales entre niveles, y una consulta de huecos.

## Scope
- `create_host_opening`: un hueco (`hostId` + `boundary`) o hasta 50 (`openings`) en una transaccion atomica. `perpendicular` (true por defecto): corte perpendicular a la cara del anfitrion; false: corte vertical. Anfitriones validos: Floor (incluye losas de cimentacion), RoofBase, Ceiling. Contorno cerrado y encadenado, proyectado al plano horizontal del nivel del anfitrion (o base de su caja). Devuelve `cutCheck` (volumen antes/despues en m3).
- `create_shaft_opening`: `NewOpening(Level, Level, CurveArray)`; `bottomOffset`/`topOffset` por parametros SCHEDULE_BASE/TOP_LEVEL_OFFSET_PARAM (con WALL_BASE/TOP_OFFSET como alternativa).
- `list_openings`: solo lectura, sin transaccion; kind wall/host/shaft/other, hostId, niveles y desfases del shaft, `boundaryRect` o `boundaryCurves`; paginado limit/afterId.
- Fuera de alcance: huecos en vigas/pilares (eRefFace), editar o borrar huecos existentes, huecos en familias.

## Checklist
- [x] Esquemas aceptan/rechazan: arco, contorno vacio o de un tramo, 51 huecos, props extra, niveles ausentes, limit fuera de rango. Prueba: `ModelingTests.Openings.cs`.
- [x] Mutaciones con dryRun/operationId/expectedRevision. Prueba: test "catalog: every mutation requires identity".
- [x] Compila contra Revit 2021 (0 advertencias). Prueba: build de `scripts/Test.ps1`.
- [ ] Hueco rectangular y circular en suelo reducen el volumen. Prueba: `scripts/validate_huecos.py` (pendiente en vivo).
- [ ] Hueco en cubierta y shaft entre niveles con desfases. Prueba: idem.
- [ ] list_openings reporta kind y arcos. Prueba: idem.

## Evidence
`scripts/Test.ps1`: build sin errores ni advertencias; 20/20 tests passed, incluido "modeling: floor, roof and shaft openings". Miembros de API verificados en RevitAPI.xml: `Creation.Document.NewOpening(Element, CurveArray, bool)` y `(Level, Level, CurveArray)`, `Opening.Host/BoundaryCurves/BoundaryRect/IsRectBoundary`, `BuiltInParameter.HOST_VOLUME_COMPUTED`, `SCHEDULE_BASE_LEVEL_PARAM`, `SCHEDULE_TOP_LEVEL_PARAM`, `SCHEDULE_BASE/TOP_LEVEL_OFFSET_PARAM`, `WALL_BASE/TOP_OFFSET`.

## Next
Validacion en vivo tras el merge: `python scripts/validate_huecos.py --instance ID --document ID --level ID --top-level ID`. Confirmar en Revit que los parametros de desfase del shaft son los esperados y que el volumen del suelo baja.


## Evidencia en vivo (2026-12-14)

- Revit 2021 (21.0.0.383) con el complemento 1.3.0.0 cargado, proyecto nuevo desde `DefaultMetric.rte` dedicado a esta validacion.
- Resultado: **16/16 PASS, 0 FAIL, 0 SKIP**. Informe: `artifacts/live-v13/final/huecos/`.
- Suite automatica: `scripts/Test.ps1` 20/20, compilacion con 0 advertencias.
