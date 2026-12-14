---
title: Restricciones de muros (F2)
author: Ronald Jara
branch: master
status: done
---

# Restricciones de muros

## Intent
Hoy los muros solo reciben altura no conectada. Se quiere crearlos ya restringidos a un nivel superior, y poder leer y cambiar sus restricciones (nivel base, desfases, nivel superior, altura no conectada).

## Scope
- `create_walls` acepta `topLevelId` y `topOffset` (en `unit`). `height` sigue siendo obligatorio en el esquema y solo se usa si no hay `topLevelId`.
- Nueva herramienta de escritura `set_wall_constraints`: `elementIds` (1..200), `baseLevelId`, `baseOffset`, `topLevelId`, `topOffset`, `unconnectedHeight`, `topConstraint` (`level` | `unconnected`), `unit`. Una transaccion atomica; el dryRun lista antes/despues por muro.
- Nueva herramienta de lectura `get_wall_constraints`: nivel y desfase de base, restriccion superior, altura real (caja del muro) y banderas `topAttached`/`bottomAttached`.
- Fuera de alcance: anclar muros a cubiertas o suelos. La API de Revit 2021 (RevitAPI.xml) no tiene `Wall.AddAttachment` ni `Wall.DetachFromTop/Bottom` (son de Revit 2024+). No se usa PostCommand ni UI. La union geometrica muro con suelo o cubierta la cubre `join_geometry` de otra funcionalidad.

Reglas de combinacion en `set_wall_constraints`: sin ningun cambio es error; `topLevelId` + `unconnectedHeight` sin `topConstraint` es ambiguo; `topConstraint=level` con `unconnectedHeight` o `unconnected` con `topLevelId`/`topOffset` es error; nivel superior + desfase debe quedar sobre base + desfase. Se rechazan muros apilados y miembros de apilados; si Revit declara el parametro de solo lectura (p. ej. parte superior anclada) se devuelve `PARAMETER_READ_ONLY`.

Miembros de la API usados (verificados en RevitAPI.xml 2021): `BuiltInParameter.WALL_HEIGHT_TYPE`, `WALL_TOP_OFFSET`, `WALL_BASE_CONSTRAINT`, `WALL_BASE_OFFSET`, `WALL_USER_HEIGHT_PARAM`, `WALL_TOP_IS_ATTACHED`, `WALL_BOTTOM_IS_ATTACHED`; `Wall.IsStackedWall`, `Wall.IsStackedWallMember`; `Parameter.IsReadOnly`, `Parameter.Set(ElementId)`.

## Checklist
- [x] Esquema de `create_walls` con `topLevelId`/`topOffset` y `height` aun requerido. Prueba: `ModelingTests.WallConstraints` (acepta/rechaza).
- [x] Esquema de `set_wall_constraints` (limites 1..200, enum, tipos, propiedades desconocidas, compuerta operationId). Prueba: `ModelingTests.WallConstraints` y `catalog: every mutation requires identity...`.
- [x] Esquema de `get_wall_constraints` solo lectura. Prueba: `ModelingTests.WallConstraints`.
- [x] Add-in compila contra la API de Revit 2021 sin advertencias. Prueba: `scripts/Test.ps1`.
- [ ] Comportamiento en Revit (crear con nivel superior, leer, cambiar desfases, pasar a no conectada y volver, rechazo de tope bajo la base). Prueba: `scripts/validate_muros.py` (pendiente, la ejecuta el lead).
- [x] Limitacion de anclaje documentada aqui y en las descripciones de las herramientas.

## Evidence
`scripts/Test.ps1` en el worktree f2-muros: compilacion 0 advertencias, 0 errores; `20/20 tests passed` (incluye `PASS modeling: wall top constraints`).

## Next
Validacion en vivo tras el merge: `python scripts/validate_muros.py --instance ID --document ID --level ID --top-level ID` sobre un modelo de pruebas. Supuestos a confirmar en vivo: que `WALL_HEIGHT_TYPE = ElementId.InvalidElementId` pase el muro a no conectado, y la lectura de `WALL_USER_HEIGHT_PARAM`.


## Evidencia en vivo (2026-12-14)

- Revit 2021 (21.0.0.383) con el complemento 1.3.0.0 cargado, proyecto nuevo desde `DefaultMetric.rte` dedicado a esta validacion.
- Resultado: **8/8 PASS, 0 FAIL, 0 SKIP**. Informe: `artifacts/live-v13/final/muros/muros-results.json`.
- Suite automatica: `scripts/Test.ps1` 20/20, compilacion con 0 advertencias.
