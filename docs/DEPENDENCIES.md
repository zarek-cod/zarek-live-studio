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

## Versiones verificadas para la Fase 02

| Dependencia | Versión | Uso y licencia |
|---|---|---|
| [CPython para Windows](https://www.python.org/downloads/windows/) | 3.12.10 x64 | PSF. Entorno local separado. |
| [Kokoro ONNX](https://github.com/thewh1teagle/kokoro-onnx) | 0.6.1 | MIT. Modelo [Kokoro-82M](https://huggingface.co/hexgrad/Kokoro-82M) Apache-2.0. |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | 1.32.0 CPU | MIT. Wheel Windows x64. DirectML 1.24.4 fue un ensayo aislado. |
| [Piper](https://github.com/OHF-Voice/piper1-gpl) | 1.9.2 | GPL-3.0-or-later en PyPI. CLI instalada mediante script local y consumida en un proceso propio. |
| [Phonemizer](https://github.com/bootphon/phonemizer) y [espeakng-loader](https://github.com/thewh1teagle/espeakng-loader) | 3.6.0 y 0.2.4 | Phonemizer GPL-3.0. El loader provee binarios de eSpeak NG con sus condiciones. Instalación local desde PyPI. |
| [NumPy](https://github.com/numpy/numpy) | 2.5.5 | Licencias BSD y permisivas en el wheel. Tensor de audio y PCM. |
| [NAudio.Core y NAudio.Wasapi](https://github.com/naudio/NAudio/tree/7c855e6737435f781dcbac782930a0de7a13cb2b) | 2.4.0 | MIT. [Aviso de licencia](licenses/NAudio-2.4.0.txt) incluido en la vista previa. |

Las versiones transitivas y hashes se fijan en los dos archivos lock de Python y los lockfiles NuGet. El [manifiesto](../models/manifests/voices-v1.json) fija tamaños, SHA-256 y fuentes originales para los modelos. La preparación deja el entorno y los pesos fuera del artefacto y del historial Git. Consulta las [consideraciones de redistribución](decisions/0002-voice-engine-selection.md#licencias-y-distribución).

## Candidatos para fases siguientes y referencias previas

La biblioteca principal de la Fase 03 conserva los motores de voz y las dependencias del hotfix. El importador usa `System.Text.Json`, `System.IO.Compression` y `System.Security.Cryptography` del runtime .NET. Las voces originales comparten los pesos ya fijados de Piper. Las variantes de GPU de laboratorio tienen un entorno separado. [Decisión de motores y entorno de laboratorio](decisions/0003-character-voice-engine.md)

El hotfix 0.3.1 mantiene el entorno de Kokoro y Piper. Qwen3-TTS 0.1.1 y PyTorch 2.14.0 con CUDA 13.0 se preparan en un entorno opcional CPython 3.12 x64 con ruedas fijadas por SHA-256. VoiceDesign 1.7B usa los pesos Apache-2.0 de la revisión `5ecdb67327fd37bb2e042aab12ff7391903235d3`. RVC usa módulos de inferencia MIT de la revisión `81eed5e` y el modelo Saisho Utane CC BY 4.0 de `7a61b17`. La preparación de RVC conserva el aviso upstream y convierte los pesos aprobados en un proceso separado. [Lock Qwen](../services/voice-engine/requirements-qwen-cu130-win-x64-py312.lock) · [Manifiesto Qwen](../models/manifests/qwen-voices-v1.json) · [Manifiesto RVC y atribución](../models/manifests/rvc-voices-v1.json)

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
