# Decisiones SDD

## 2026-12-14 — Constitución v1.0.0

Nota de cada commit. Opciones:

1. Frase corta en español, sin gitmoji.
2. La frase empieza con un gitmoji.
3. Valen las dos.

Elegida: 1. Es la nota que el repo ya usa (`Crear MCP para Revit 2021 con familias, parámetros y cómputos`). El guardia queda apagado con `.rsc/.no-gitmoji` y con `gitmoji` en `optOuts` de `.rsc.json`.

Velocidad. La persona la pidió al ratificar. No se fijó un tope en milisegundos: el tiempo de la API de Revit depende del modelo. La regla 14 exige tres cosas comprobables: una consulta no abre transacción de modificación, no espera a una escritura en curso, y un lote no se parte en una llamada por elemento cuando la herramienta de lote ya existe.
