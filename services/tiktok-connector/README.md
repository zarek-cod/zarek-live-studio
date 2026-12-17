# Conector de TikTok

Proceso Node 26 LTS con dos modos. `real.ts` adapta la biblioteca tiklive a los eventos propios. `simulator.ts` genera eventos locales con semillas reproducibles. `protocol.ts` delimita y valida mensajes IPC. La aplicación .NET supervisa el proceso, aplica backoff y muestra el origen e incidencias.

Ejecuta `scripts/prepare.ps1` y `scripts/build.ps1` desde la raíz. Los [contratos](../../contracts/README.md) y el [ADR](../../docs/decisions/0001-tiktok-connector-selection.md) describen las interfaces y dependencias.
