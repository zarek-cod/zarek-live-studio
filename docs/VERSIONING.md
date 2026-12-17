# Control de versiones

El repositorio tiene `main` como rama principal. El propietario autorizó cerrar la Fase 01 en el PR 1 y etiquetar `v0.1.0`. [Repositorio](https://github.com/zarek-cod/zarek-live-studio) · [PR 1](https://github.com/zarek-cod/zarek-live-studio/pull/1).

## Flujo ligero
- `main`: versiones revisadas y aprobadas.
- `phase/01-tiktok-connector`, `phase/02-local-tts`, etc.: trabajo de fase; ramas cortas `fix/...` si se necesitan.
- Commits pequeños: `feat:`, `fix:`, `test:`, `docs:`, `refactor:`, `chore:`.
- PR por fase o cambio significativo, preferentemente en borrador hasta aprobar pruebas. Revisar diff, dependencias, licencias y evidencias.
- No fusionar, publicar ni enviar cambios al remoto sin autorización del propietario.

## Versiones previstas
Usar SemVer: 0.1.0 a 0.5.0 para fases, 1.0.0 tras validación final. Parches 0.x.1, 0.x.2 para correcciones compatibles. Etiquetas `v0.1.0`, etc., solo tras aprobación. Este entorno es un esqueleto sin versión publicada.

## Qué incluir y qué excluir
Incluir código propio, documentación, pruebas ficticias, contratos, configuración de ejemplo, lockfiles y avisos de licencias. Excluir secretos, cookies, tokens, pesos de voz, audios generados, historial del chat, logs privados, dependencias descargadas y binarios de compilación. Los instaladores aprobados se distribuyen por Releases, no como archivos del historial Git.

No elegir una licencia para el código propio sin aprobación. Documentar las licencias de cada componente y modelo antes de incorporarlos.
