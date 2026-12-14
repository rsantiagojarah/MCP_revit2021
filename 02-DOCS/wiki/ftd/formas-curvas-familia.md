---
author: Ronald Jara
branch: master
status: done
---

# Formas curvas en familias

## Intent
Las familias solo admitian extrusiones de poligonos rectos en planta. Esta funcion permite modelar formas curvas: revoluciones, fundidos y barridos, y extrusiones con arcos y en planos verticales.

## Scope
- `create_family_extrusion`: contorno `boundary` con arcos (alternativo a `points`) y `plane` XY, XZ o YZ. Devuelve la caja envolvente.
- `create_family_revolution` (nueva): perfil cerrado coplanario con el eje, angulos inicial y final en grados.
- `create_family_blend` (nueva): seccion inicial y final, con `plane` XY, XZ o YZ. Orienta cada seccion en sentido antihorario.
- `create_family_sweep` (nueva): camino plano encadenado con rectas o arcos y perfil cerrado dibujado en XY alrededor del origen.
- Fuera de alcance: barridos combinados, formas de masa conceptual, superficies libres.

## Checklist
- [x] Esquemas aceptan y rechazan los casos de las cuatro herramientas, incluido `plane` desconocido. Prueba: `ModelingTests.FamilyForms` (21/21 en `scripts/Test.ps1`).
- [x] Compila contra Revit 2021 sin advertencias. Prueba: `scripts/Test.ps1`.
- [x] Revolucion, fundido y extrusion con arcos se crean en Revit. Prueba: familias del robot y de la pickup en `artifacts/` (local, ignorado por git).
- [x] Extrusion en XZ y YZ extruye hacia +Y y +X desde `offset`. Prueba: caja envolvente en vivo, `min y = offset`.
- [x] Fundido en YZ (loft por secciones) se crea en Revit. Prueba: carroceria de `Pickup_V4_2eee.rfa`, caja envolvente de "morro bajo".
- [x] Barrido se crea en Revit con plano del camino calculado. Prueba: hombros del capo de `Pickup_V3_ec4d.rfa`.
- [ ] Fundido XY con seccion horaria crece hacia arriba tras la normalizacion. Prueba: pendiente en vivo tras reiniciar Revit.

## Evidence
- Revit 2021 rechaza `pathPlane` nulo en `NewSweep` ("Value cannot be null"), aunque la documentacion lo presenta como opcional. El add-in calcula el plano del camino y rechaza caminos no planos con `NOT_PLANAR`.
- Revit 2021 hace crecer `NewBlend` segun la normal del contorno base: una seccion horaria construyo el paragolpes de 0,12 a 0,30 m en lugar de 0,30 a 0,48 m (caja envolvente medida en vivo). El add-in invierte las secciones horarias.

## Next step
Reiniciar Revit y comprobar en vivo el fundido XY con seccion horaria.
