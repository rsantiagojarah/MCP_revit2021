---
title: Barandillas y muros cortina (F5)
author: Ronald Jara
branch: master
status: done
---

# Barandillas y muros cortina

## Intent

Que un agente pueda crear barandillas (libres y sobre escaleras) y muros cortina, y controlar su rejilla, montantes y paneles desde el MCP, con previsualizacion previa y sin salir de las reglas de escritura del proyecto.

## Scope

Siete herramientas nuevas:

- `create_railings`: barandillas libres sobre un trayecto encadenado de lineas y arcos (abierto o cerrado), 1 a 50 por llamada.
- `create_stair_railings`: barandillas sobre escaleras (`Treads` o `Stringer`); informa y omite las que ya tienen.
- `create_curtain_walls`: muros cortina rectos o curvos con un tipo `WallKind.Curtain`.
- `get_curtain_grid` (solo lectura): lineas U y V con orientacion real y posicion, paneles y montantes.
- `add_curtain_grid_lines`: lineas horizontales (altura sobre la base) y verticales (distancia a lo largo del muro, tambien en arcos).
- `add_mullions`: montantes en todas o en algunas lineas de rejilla.
- `set_curtain_panel_type`: cambia el tipo de los paneles.

Fuera de alcance: rampas, bordes de muro cortina, rejillas automaticas por patron, edicion de barandillas existentes.

Archivos: `Operations.RailingsCurtain.cs`, `Operations.RailingsCurtain.Curtain.cs`, `ToolCatalog.RailingsCurtain.cs`, `ModelingTests.RailingsCurtain.cs`, `scripts/validate_barandillas.py`.

## Checklist

- [x] Las siete herramientas estan en el catalogo con esquema estricto. Prueba: `ModelingTests.RailingsCurtain` (acepta/rechaza por herramienta).
- [x] Toda escritura exige dryRun, operationId y expectedRevision; `get_curtain_grid` no. Prueba: bucle de gating en `RailingsCurtain` y el test global "catalog: every mutation requires identity".
- [x] Los miembros de la API existen en Revit 2021. Prueba: busqueda en `RevitAPI.xml` y compilacion del add-in net48 con 0 advertencias.
- [x] Compilacion y suite completas. Prueba: 20/20 (ver Evidence).
- [ ] `create_railings` crea barandilla recta + arco en Revit 2021. Prueba prevista: `validate_barandillas.py`.
- [ ] `create_curtain_walls` crea muro recto y curvo. Prueba prevista: mismo script.
- [ ] `add_curtain_grid_lines` coloca lineas en ambas direcciones, tambien en el muro curvo, y `get_curtain_grid` las reporta en la posicion pedida. Prueba prevista: mismo script.
- [ ] `add_mullions` crea montantes visibles en `get_curtain_grid`. Prueba prevista: mismo script.
- [ ] `create_stair_railings` y `set_curtain_panel_type` funcionan en un modelo con escaleras y paneles. Prueba prevista: script (stairs) y prueba manual (paneles; el script no cubre `set_curtain_panel_type`).

## Decisiones y limites

- U/V no se asume horizontal/vertical: cada linea se clasifica por su geometria (`FullCurve`). Al anadir una linea se verifica la direccion obtenida; si sale al reves se borra y se repite con U/V invertido (una vez por direccion, luego se recuerda).
- Altura y cota base del muro se leen de nivel + `WALL_BASE_OFFSET` y `WALL_USER_HEIGHT_PARAM`; si la altura no esta definida se usa el cuadro delimitador.
- `baseOffset` de barandilla se aplica con `STAIRS_RAILING_HEIGHT_OFFSET` ("Base Offset" segun la documentacion de la API).
- `AddMullions` se llama por cada segmento existente con `oneSegmentOnly=true`; los segmentos que ya tienen montante no cambian (comportamiento de Revit).
- Cambiar el tipo de un panel puede reemplazar el elemento; los IDs previos pueden dejar de existir (se omiten).

## Evidence

Salida observada de `scripts/Test.ps1` en el worktree `f5-barandillas`:

```
PASS modeling: railings and curtain walls
PASS integration: .NET 10.0.14 -> actual .NET 4.8 bridge, two instances, recovery
PASS stdio: real server process round trip
20/20 tests passed.
```

Compilacion: 0 advertencias, 0 errores. Archivos nuevos: 97, 178 y 48 lineas (limite 250).

## Next

- Validacion en vivo pendiente: la ejecuta el responsable tras la fusion con `python scripts/validate_barandillas.py --instance ID --document ID --level ID`.
- Regenerar `docs/tool-catalog.json` y `docs/HERRAMIENTAS.md` con `scripts/export_tool_catalog.py` (archivos compartidos, fuera de esta feature).
- Pasar `status` a `done` solo con el informe PASS del script.


## Evidencia en vivo (2026-12-14)

- Revit 2021 (21.0.0.383) con el complemento 1.3.0.0 cargado, proyecto nuevo desde `DefaultMetric.rte` dedicado a esta validacion.
- Resultado: **6/6 PASS, 0 FAIL, 0 SKIP**. Informe: `artifacts/live-v13/final/barandillas2/`.
- Suite automatica: `scripts/Test.ps1` 20/20, compilacion con 0 advertencias.
- Hallazgo en vivo: Revit crea dos barandillas por defecto con cada escalera. `create_stair_railings` las detecta y rechaza duplicarlas (`NO_VALID_HOST`); el script comprueba ese rechazo, borra las barandillas existentes y crea las nuevas (PASS).
