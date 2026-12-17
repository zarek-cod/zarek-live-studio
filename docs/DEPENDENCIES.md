# Inventario de dependencias y modelos

## Versiones verificadas para la Fase 01

| Dependencia | Versión | Uso y licencia |
|---|---|---|
| [.NET SDK](https://github.com/dotnet/sdk) y [WPF](https://github.com/dotnet/wpf) | SDK 10.0.405, escritorio 10.0.16 x64 | MIT en fuentes. Ejecución con runtime distribuido por Microsoft. |
| [Node.js](https://github.com/nodejs/node) y [npm CLI](https://github.com/npm/cli) | 26.13.0 LTS x64 y 11.20.0 | MIT y Artistic-2.0, respectivamente. Node externo y npm para preparación. |
| [tiklive](https://github.com/talkaboutdesign/tiklive/tree/v0.6.0) | 0.6.0 | MIT. Adaptador Webcast de lectura. |
| [Effect](https://github.com/Effect-TS/effect) | 4.2.1 | MIT. Dependencia de la biblioteca, con capas de plataforma Node y Bun transitivas del empaquetado. Solo se consume el núcleo del conector. |
| [Ajv](https://github.com/ajv-validator/ajv) | 8.20.0 | MIT. Validación JSON Schema en Node. |
| [TypeScript](https://github.com/microsoft/TypeScript) y [tipos Node](https://github.com/DefinitelyTyped/DefinitelyTyped/tree/master/types/node) | 6.0.3 y 26.6.12 | Apache-2.0 y MIT. Compilación. Los tipos también se resuelven como dependencia par transitiva en el paquete. |
| [MSTest](https://github.com/microsoft/testfx) y [VSTest](https://github.com/microsoft/vstest) | framework/adaptador 4.5.3 y SDK 18.13.0 | MIT. Solo pruebas. |

`package-lock.json` y `packages.lock.json` fijan versiones y huellas del árbol transitivo. Las dependencias npm de producción declararon MIT y BSD-3-Clause (`fast-uri`). El artefacto incluye los avisos de licencia provistos por los paquetes npm redistribuidos. No se añaden dependencias NuGet al ejecutable. El [ADR del conector](decisions/0001-tiktok-connector-selection.md) describe dependencia operativa y límites del modo real.

## Candidatos para fases siguientes y referencias previas

Se verificarán en la fase aplicable.

| Componente candidato | Referencia |
|---|---|
| Conector TikTok | https://github.com/talkaboutdesign/tiklive |
| Conector alternativo | https://github.com/zerodytrash/TikTok-Live-Connector |
| Conector alternativo Python | https://github.com/isaackogan/TikTokLive |
| Kokoro ONNX | https://github.com/thewh1teagle/kokoro-onnx |
| Piper | https://github.com/OHF-Voice/piper1-gpl |
| RVC | https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI |
| Applio | https://github.com/IAHispano/Applio |
| Qwen3-TTS | https://github.com/QwenLM/Qwen3-TTS |
| NAudio | https://github.com/naudio/NAudio |

Antes de aprobar cada elemento, registrar fuente, versión/commit, licencia, dependencias transitivas relevantes, requisitos, compatibilidad, límites y resultado de prueba. Para modelos, registrar también autor, hash, formato, derechos y restricciones de redistribución. No asumir que un modelo gratuito autoriza su uso público.
