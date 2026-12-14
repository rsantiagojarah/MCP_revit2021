---
type: constitution
title: MCP Revit 2021 — Constitución
description: Reglas no negociables que obedecen las fases SDD.
tags: [sdd, constitution]
timestamp: 2026-12-14T16:50:00Z
topic: sdd
version: v1.0.0
---

# MCP Revit 2021 — Constitución

> Versión: v1.0.0 · Ratificada: 2026-12-14 · Última enmienda: 2026-12-14
> Reglas no negociables de cada fase SDD. No hay artículos en `02-DOCS/wiki/stack/`. Cada regla apunta al archivo que la hace comprobable.
> Hechos de origen: software en crecimiento, cambios en `main`, arquitectura monolítica modular.

## 1. Stack

1. El producto es C# en dos procesos. El complemento es `net48` x64 y usa las DLL de Revit 2021 de `RevitInstallDir` (`Directory.Build.props`, por defecto `C:\Program Files\Autodesk\Revit 2021`). El servidor es `net10.0`. Los contratos se compilan para los dos. Cambiar el año de Revit o quitar `net48` es una enmienda MAJOR.
2. Las versiones de paquete viven en el `PackageReference` del csproj, sin versión flotante. Hoy: `ModelContextProtocol` 1.3.0 y `Microsoft.Extensions.Hosting` 10.0.0 en `src/RevitMcp.Server/RevitMcp.Server.csproj`.
3. El servidor no referencia la API de Revit. El complemento no habla MCP por stdio. Los contratos no referencian ni la API de Revit ni el SDK MCP. Un diff que cruce ese límite viola esta regla.

## 2. Calidad

4. `Nullable` sigue en `enable` en `Directory.Build.props`. `scripts/Build.ps1` termina con código 0.
5. `scripts/Test.ps1` termina con código 0. No hay un porcentaje de cobertura: el repo no mide cobertura.
6. Un archivo nuevo de `src/` o `tests/` tiene como máximo 250 líneas. Si un archivo ya las supera, puede seguir así hasta que un cambio lo toque; ese cambio lo parte o escribe el motivo en el asunto del commit. Hoy se pasan: `src/RevitMcp.Addin/RevitOperations.cs` y `tests/RevitMcp.Tests/Program.cs`.

## 3. Convenciones

7. Una herramienta se añade o se quita a la vez en el catálogo del servidor y en la operación del complemento. Después, `scripts/Test.ps1` sigue en verde. Un nombre desconocido devuelve error y no tumba el proceso.
8. Una herramienta que modifica el modelo nace con `dryRun` verdadero. Aplicar (`dryRun` falso) exige un `operationId` GUID y `expectedRevision`. Repetir el mismo `operationId` no aplica la escritura dos veces. Lo comprueba `tests/RevitMcp.Tests`.
9. El asunto del commit es una frase corta en español y dice por qué. No lleva gitmoji. El ejemplo vivo es `Crear MCP para Revit 2021 con familias, parámetros y cómputos`. El portero se apaga con `.rsc/.no-gitmoji` y con `gitmoji` dentro de `optOuts` en `.rsc.json`.

## 4. Rama y entrega

10. El cambio entra en `main`. Se abre una rama solo cuando la persona lo pide para ese cambio.
11. El autor de git es la persona. No se añade `Co-Authored-By` de una IA ni un pie de «generado con». Lo vigila la fase `ship`.

## 5. Secretos

12. No se commitea un secreto, un token ni un `.env`. Si una herramienta necesita una credencial, vive en `01-TOOLS/<herramienta>/.env`, que está en gitignore. La revisión de seguridad es la skill `security-audit`.

## 6. Velocidad

13. `get_operation_status` responde mientras una escritura sigue en curso. La prueba de integración en `tests/RevitMcp.Tests/Program.cs` es la comprobación.
14. Una consulta no abre una transacción que modifique el documento. Si ya existe una herramienta por lotes, muchos elementos van en esa llamada y no en una llamada por elemento. Un diff que añade una espera (`Thread.Sleep` o un bucle de reintento) en el camino de una consulta viola esta regla. No hay un tope en milisegundos para la API de Revit: el tiempo depende del modelo.

## 7. Decisiones

15. Cada decisión importante se añade a `02-DOCS/wiki/sdd/decisions.md` con la fecha, las opciones y el porqué. Esta constitución es el registro de mayor rango.

No hay interfaz web. No hay una regla de accesibilidad. El único mando propio es el estado en la cinta de Revit.

## Hecho (la barra que recorre `verify`)

Un cambio se da por terminado solo si todo esto se cumple:

- [ ] `scripts/Build.ps1` termina en 0 y `Nullable` sigue en `enable` (regla 4).
- [ ] `scripts/Test.ps1` termina en 0 (regla 5).
- [ ] Ningún archivo nuevo pasa de 250 líneas sin el motivo en el commit (regla 6).
- [ ] Catálogo y complemento cambian juntos; la escritura al modelo sigue las reglas 7 y 8.
- [ ] El asunto del commit es una frase en español, sin gitmoji, y el autor es la persona (reglas 9 y 11).
- [ ] El cambio está en `main`, salvo que se haya pedido una rama (regla 10).
- [ ] No hay secretos en el diff (regla 12).
- [ ] Una consulta no espera a una escritura, no abre transacción de modificación y no parte un lote en una llamada por elemento (reglas 13 y 14).
- [ ] Las decisiones importantes quedaron en `02-DOCS/wiki/sdd/decisions.md` (regla 15).

## Registro de enmiendas

| Fecha | Versión | Cambio | Porqué |
|-------|---------|--------|--------|
| 2026-12-14 | draft | Borrador generado por `rsc onboard`. | Faltaba la constitución. |
| 2026-12-14 | draft | Entrevista cerrada. Commits en frase española, sin gitmoji. | La persona eligió la frase. |
| 2026-12-14 | v1.0.0 | Ratificación. 15 reglas. La 14 fija la velocidad de ejecución. | La persona dijo sí y pidió una aplicación veloz. |
