---
author: Ronald Jara
branch: master
status: done
---

# Modelado con curvas (arcos)

## Intent
Hasta ahora todo el modelado era con lineas rectas. Esta funcion permite dibujar arcos en muros, vigas, ejes, lineas de modelo y de detalle, y contornos curvos en suelos y cubiertas, sin romper las peticiones antiguas.

## Scope
- `create_walls`, `create_beams`, `create_grids`, `create_model_lines`, `create_detail_lines`: `segments` acepta `mid` opcional (arco por start, mid, end).
- `create_floor`, `create_roof`: nuevo `boundary` (2..200 tramos encadenados y cerrados) alternativo a `points`; exactamente uno de los dos.
- Los planes (dryRun) incluyen `curves` con `kind` (line/arc), extremos, mid y longitud.
- Fuera de alcance: splines, elipses, arcos en MEP, huecos con arcos.

## Checklist
- [x] Esquema acepta arcos en las 5 herramientas de segmentos. Prueba: `ModelingTests.Curves` (Accepts).
- [x] Esquema rechaza mid con 1 o 2 coordenadas, propiedades extra, falta de end, lista vacia. Prueba: `ModelingTests.Curves` (Rejects).
- [x] Suelo y cubierta aceptan `points` o `boundary`; `points` ya no es obligatorio; boundary vacio o de 1 tramo se rechaza. Prueba: `ModelingTests.Curves`.
- [x] Exactamente uno de points/boundary se exige en el add-in (`FloorRoofProfile`, INVALID_ARGUMENT). Prueba: compila; vivo en `validate_curvas.py` (caso points+boundary).
- [x] Compila contra Revit 2021 sin advertencias. Prueba: `scripts/Test.ps1`.
- [ ] Muro, viga, eje, suelo, cubierta y linea de modelo con arco se crean en Revit. Prueba: `scripts/validate_curvas.py` (pendiente).
- [ ] `set_DefinesSlope`/`set_SlopeAngle` funciona en bordes de arco de cubierta. Prueba: caso "create_roof boundary con arco y pendiente" (pendiente; no verificable offline).
- [ ] Lineas de detalle con arco en vista de planta. Prueba: pendiente en vivo (no cubierto por el script).

## Evidence
API de Revit 2021 verificada en `RevitAPI.xml`: `Wall.Create(Document, Curve, ...)`, `Grid.Create(Document, Arc)` y `Grid.Create(Document, Line)` (no hay sobrecarga Curve, se despacha por tipo), `Document.NewFamilyInstance(Curve, FamilySymbol, Level, StructuralType)`, `Document.NewFloor(CurveArray, FloorType, Level, bool)`, `Document.NewFootPrintRoof(CurveArray, ...)`, `Arc.Normal`, `Arc.Center`, `NewModelCurve`/`NewDetailCurve(Curve)`.

Salida observada de `scripts/Test.ps1`: 0 Advertencia(s), 0 Errores en los tres proyectos, y

```
PASS modeling: arc segments and closed boundaries
...
20/20 tests passed.
```

## Next
Validacion en vivo pendiente: tras fusionar, ejecutar `python scripts/validate_curvas.py --instance ID --document ID --level ID` en un documento desechable y completar los items abiertos.


## Evidencia en vivo (2026-12-14)

- Revit 2021 (21.0.0.383) con el complemento 1.3.0.0 cargado, proyecto nuevo desde `DefaultMetric.rte` dedicado a esta validacion.
- Resultado: **7/7 PASS, 0 FAIL, 0 SKIP**. Informe: `artifacts/live-v13/final/curvas/`.
- Suite automatica: `scripts/Test.ps1` 20/20, compilacion con 0 advertencias.
