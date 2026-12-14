# REVIEW.md

Acompañante de la constitución v1.0.0 en `02-DOCS/wiki/sdd/constitution.md`.

El resumen de una revisión empieza por el recuento. Ejemplo: `2 hallazgos: 1 bloqueo, 1 nit`.

## Qué es un fallo aquí

- Una escritura al modelo que aplica sin `dryRun` verdadero por defecto, o sin `operationId` y `expectedRevision`.
- Código de la API de Revit dentro del servidor, o MCP stdio dentro del complemento.
- Una herramienta añadida solo en el catálogo o solo en el complemento.
- Un archivo nuevo de más de 250 líneas sin el motivo en el asunto del commit.
- `scripts/Build.ps1` o `scripts/Test.ps1` que no terminan en 0.
- Un secreto, un token o un `.env` en el diff.
- Un `Co-Authored-By` de una IA o un pie de «generado con».
- Un asunto de commit con gitmoji, o que no dice el porqué en una frase en español.
- Una consulta que abre una transacción de modificación, espera a una escritura en curso, añade una espera artificial, o parte un lote en una llamada por elemento.

## Rutas que no se revisan

`artifacts/`, `**/bin/`, `**/obj/`, `.tools/`, `.rsc/` y los enlaces de skills que instala rsc.

## Tope de nits

3. El resto se descarta.

## Siempre con una persona

Estos cambios no se dan por buenos sin que la persona los mire:

- `scripts/Install-Addin.ps1` y `scripts/Uninstall-Addin.ps1`
- Una operación que borra elementos, guarda, sincroniza o exporta el modelo (`src/RevitMcp.Addin/Operations.Files.cs` y las operaciones de borrado)

Eso está escrito aquí para el revisor. No está copiado a `.rsc/sello-config.json`: crear ese archivo enciende el sello de rsc, y `.rsc/` no viaja en git. Si se quiere esa barrera de verdad, hay que decirlo.
