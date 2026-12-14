# Decisiones SDD

## 2026-12-14 — Constitución v1.0.0

Nota de cada commit. Opciones:

1. Frase corta en español, sin gitmoji.
2. La frase empieza con un gitmoji.
3. Valen las dos.

Elegida: 1. Es la nota que el repo ya usa (`Crear MCP para Revit 2021 con familias, parámetros y cómputos`). El guardia queda apagado con `.rsc/.no-gitmoji` y con `gitmoji` en `optOuts` de `.rsc.json`.

Velocidad. La persona la pidió al ratificar. No se fijó un tope en milisegundos: el tiempo de la API de Revit depende del modelo. La regla 14 exige tres cosas comprobables: una consulta no abre transacción de modificación, no espera a una escritura en curso, y un lote no se parte en una llamada por elemento cuando la herramienta de lote ya existe.

## 2026-12-14 — Modelado v1.3: cinco frentes en archivos propios

Opciones: (1) ampliar los archivos existentes por funcion; (2) un archivo por funcionalidad con enganches comunes.
Elegida: 2. Cada funcionalidad vive en `Operations.<Feature>*.cs` y `ToolCatalog.<Feature>*.cs`, con `AddTool` y los esquemas comunes en `ToolCatalog.Shared.cs` y las curvas en `Operations.Curves.cs`. Permitio construir las cinco en paralelo sin conflictos y respeta el limite de 250 lineas.

Tramos con arco: un tramo `{start, end, mid?}`; con `mid` es el arco que pasa por los tres puntos. Es compatible con las peticiones antiguas.

Anclaje de muros a cubiertas o suelos: no se implementa. Revit 2021 no tiene API publica (llego en 2024) y se descarto PostCommand. Se ofrecen niveles y desfases (`set_wall_constraints`), lectura del anclaje (`get_wall_constraints`) y union geometrica (`join_geometry`).

Cambio de recta a arco en un elemento existente: Revit lo ignora en silencio. `set_location_curve` verifica el resultado y revierte con `CURVE_CHANGE_NOT_APPLIED`; para cambiar el tipo de curva se crea un elemento nuevo.
