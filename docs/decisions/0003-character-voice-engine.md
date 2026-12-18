# ADR 0003 · Voz de personaje local y evaluación de GPU

Decisión de la Fase 03 preview, evaluada el 18-12-2026.

## Selección

Los perfiles de personaje emplean síntesis natural local y procesamiento digital de audio. Kokoro INT8 en CPU queda como configuración general por su instalación reproducible y por el resultado con el texto de ensayo. El modo opcional de CUDA permite elegir Kokoro FP32 en el entorno de voz alterno donde se prepararon las ruedas CUDA.

RVC es la ruta candidata para cambiar el timbre de una grabación a partir de un modelo específico. La compatibilidad con modelos importados abarca la identificación de archivos y la conservación de los metadatos en el catálogo. El resultado de la importación por sí solo no garantiza que el modelo pueda ejecutarse.

## Motores evaluados

Se fijó la revisión de código consultada para cada candidato. La licencia de código y los términos de los pesos, los audios de referencia y la identidad vocal se comprueban por separado. La lista recoge revisión documental salvo donde se indica una prueba local.

| Motor y revisión | Ejecución local y español | Decisión |
| --- | --- | --- |
| [RVC WebUI · 81eed5e](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/tree/81eed5e8f68b6bed1789f682fe78cdd324495afc), MIT | Conversión de audio. La voz base aporta pronunciación y prosodia. V1 y V2 difieren en embeddings habituales de 256 y 768 dimensiones. Admite F0 por RMVPE y búsqueda opcional de rasgos con FAISS. La calidad en español depende del modelo de destino. | Candidato para una ruta de conversión aislada con un conjunto de activos validado. |
| [Applio · a8e5ad4](https://github.com/IAHispano/Applio/tree/a8e5ad43c4c47f6251b696740bb4c1e64410a65d), MIT | Herramientas RVC de entrenamiento, exportación y conversión. Su documentación distingue checkpoints de entrenamiento, pesos de inferencia, arquitecturas propias y opciones de ONNX. [Formatos de inferencia](https://docs.applio.org/getting-started/installing-inference-models/) | Referencia para exportar o validar pesos de origen autorizado. Integración y rendimiento en Zarek pendientes. |
| [Qwen3-TTS · 022e286](https://github.com/QwenLM/Qwen3-TTS/tree/022e286b98fbec7e1e916cb940cdf532cd9f488e), Apache-2.0 | TTS multilingüe con español. CustomVoice de 0,6B y 1,7B ofrece voces predefinidas. VoiceDesign de 1,7B admite descripción de voz. Base permite clonación con referencia. Los repositorios oficiales publican pesos SafeTensors. [CustomVoice 0,6B](https://huggingface.co/Qwen/Qwen3-TTS-12Hz-0.6B-CustomVoice), [VoiceDesign 1,7B](https://huggingface.co/Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign) | Primera opción a medir para TTS expresivo directo. Compatibilidad de dependencias, VRAM y latencia en Windows pendientes. |
| [GPT-SoVITS · 6d51ffc](https://github.com/RVC-Boss/GPT-SoVITS/tree/6d51ffceafbf240145619af4c92408a6e54b7924), MIT | TTS con referencia y ajuste de voz local. La matriz del repositorio contempla chino, inglés, japonés, coreano y cantonés. Se requiere validar versiones de pesos y dependencias al integrar. | Se difiere para el objetivo en español. |
| [CosyVoice · 06becc8](https://github.com/QwenAudio/CosyVoice/tree/06becc8476ae40d1cb9afe8143e7311e650a301c), Apache-2.0 | TTS de referencia, streaming y controles expresivos. Fun-CosyVoice3 de 0,5B incluye español en su ficha. [Modelo oficial](https://huggingface.co/FunAudioLLM/Fun-CosyVoice3-0.5B-2512) | Candidato posterior a un ensayo de latencia, memoria y dependencias nativas en Windows. |
| [F5-TTS · aed054c](https://github.com/SWivid/F5-TTS/tree/aed054c8d7f5f2ad1d9e87901b45bb8b1edbe3ba), MIT | TTS generativo local con referencia. Los pesos oficiales publicados de F5-TTS están bajo CC BY-NC 4.0. El español exigiría seleccionar y validar un modelo compatible. [Pesos oficiales](https://huggingface.co/SWivid/F5-TTS) | Se difiere por licencia de los pesos oficiales para directos monetizados y por falta de validación local en español. |
| [OpenVoice · 74a1d14](https://github.com/myshell-ai/OpenVoice/tree/74a1d147b17a8c3092dd5430504bd83ef6c7eb23), MIT | OpenVoice V2 transforma el timbre a partir de referencia e incluye español con su ruta de síntesis recomendada. El proyecto declara disponibles comercialmente V1 y V2 bajo MIT. [Guía oficial](https://github.com/myshell-ai/OpenVoice/blob/74a1d147b17a8c3092dd5430504bd83ef6c7eb23/docs/USAGE.md) | Alternativa de conversión con carga de activos y calidad pendientes de validar. |
| [Chatterbox · ab55923](https://github.com/resemble-ai/chatterbox/tree/ab55923c27757c90cfcc407baa57dc25a7d25217), MIT | TTS con clonación de referencia y control de expresividad. La variante Multilingual incluye español y el proyecto documenta una marca de agua en la salida. | Candidato para prueba comparativa local. La variante y la licencia de los pesos deben acompañar al resultado. |
| [Fish Speech · 0f8a12e](https://github.com/fishaudio/fish-speech/tree/0f8a12e8a651062fdee9c33a894bdccd3a8513f1), Fish Audio Community License | S2 Pro ofrece TTS multilingüe con referencia y español bajo Fish Audio Research License. [Licencia de código](https://github.com/fishaudio/fish-speech/blob/0f8a12e8a651062fdee9c33a894bdccd3a8513f1/LICENSE), [ficha de S2 Pro](https://huggingface.co/fishaudio/s2-pro) | Se difiere hasta verificar los derechos del uso concreto y un perfil de recursos compatible. |
| [Seed-VC · 51383ef](https://github.com/Plachtaa/seed-vc/tree/51383efd921027683c89e5348211d93ff12ac2a8), GPL-3.0 | Conversión zero-shot de voz con referencia. Requiere una cadena PyTorch y revisión independiente de cada peso. El repositorio consultado está archivado. | Referencia para comparar conversión y latencia. Cualquier integración futura requiere revisar empaquetado, licencias y mantenimiento. |

## Modelos RVC y permiso de uso

Los ejemplos ONNX de Amitaro, Tsukuyomi-chan y Kikoto Mahiro publicados para VCClient tienen términos que restringen esos pesos al cliente. Amitaro publica modelos oficiales con condiciones de atribución y límites de redistribución. El permiso de los modelos oficiales se aplica a los artefactos cubiertos por sus propios términos. [Condiciones de Amitaro para el ejemplo de VCClient](https://huggingface.co/wok000/vcclient_model/blob/c46962577db8cf3fba2b3fc3526af98eb6611840/rvc_v2_alpha/amitaro/terms_of_use.txt), [Tsukuyomi-chan en VCClient](https://tyc.rei-yumesaki.net/work/software/vc-client/), [condiciones de Kikoto Mahiro para VCClient](https://huggingface.co/wok000/vcclient_model/blob/c46962577db8cf3fba2b3fc3526af98eb6611840/rvc_v2_alpha/kikoto_mahiro/terms_of_use.txt), [modelos oficiales de Amitaro](https://amitaro.net/synth/rvc/), [términos generales de Amitaro](https://amitaro.net/voice/terms/).

Los candidatos con datos sintéticos o licenciados requieren además un formato ejecutable en Windows, hashes y una revisión de las dependencias. Serena e70 declara una voz sintetizada por Qwen3-TTS, licencia MIT y pesos SafeTensors. Su implementación publicada es MLX. El port a ONNX/Windows no se evaluó. [Ficha de Serena e70](https://huggingface.co/Avdpro/MLX-RVC-Serena-E70).

Saisho Utane declara que el modelo se entrenó con datos propios y lo ofrece bajo CC BY 4.0 con atribución. La revisión `7a61b17` publica `model.pth` y `model.index` con SHA-256, además de la ficha y audios. Queda pendiente exportar el generador con un cargador restringido en un entorno aislado y demostrar una conversión en Windows. **Estado de RVC en Zarek: BLOCKED.** Los perfiles con voces naturales y DSP constituyen la alternativa ejecutable de Fase 03. [Ficha y formato de Saisho Utane](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC/tree/7a61b17e4f014fc5013a489f2b5cd3a7ee9e2b1a).

Una ruta RVC verificable requiere un generador de voz autorizado y un extractor de contenido compatibles, además de F0, frecuencia, dimensionalidad, normalización, hablante y, cuando corresponda, parámetros equivalentes para el índice. La futura carga verificará el conjunto fijo de archivos por tamaños y SHA-256 antes de abrir sesiones, aislará el proceso local y limitará recursos y duración. La interoperabilidad de ONNX depende de las entradas, salidas y preprocesamiento del generador. La conversión de checkpoints a un formato seguro requiere una herramienta separada y pesos con procedencia comprobada. [Documentación de Applio](https://docs.applio.org/getting-started/installing-inference-models/), [fuentes de RVC](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/tree/81eed5e8f68b6bed1789f682fe78cdd324495afc).

## Inferencia CUDA experimental

Equipo de prueba con Windows 11, compilación 26300, Intel Core Ultra 9 275HX, NVIDIA RTX 5060 Laptop GPU, 8151 MiB de VRAM, capacidad de cómputo 12.0 y controlador 616.56. El controlador anunció CUDA 13.4. El entorno aislado usó CPython 3.12.16 x64, ONNX Runtime GPU 1.32.0, CUDA 13.4.92 y cuDNN 9.26.0.51. El entorno normal usó CPython 3.12.10 x64 y ONNX Runtime CPU 1.32.0. [Binario CPython evaluado para GPU](https://github.com/astral-sh/python-build-standalone/releases/tag/20261215), [ONNX Runtime GPU 1.32.0](https://pypi.org/project/onnxruntime-gpu/1.32.0/), [matriz oficial CUDA](https://onnxruntime.ai/docs/execution-providers/CUDA-ExecutionProvider.html).

El ensayo utilizó el texto «Hola, bienvenidos al directo de Zarek. Muchas gracias por sus comentarios y por acompañarme. Espero que estén disfrutando la transmisión.» Cada salida de Dora (`ef_dora`, Kokoro 1.0) contiene 8,307 s de audio. Se usaron cuatro hilos de CPU y diez síntesis cálidas por combinación. El tiempo frío corresponde a creación de sesión y primera síntesis. El perfil de ejecución se obtuvo en una síntesis aparte. Los recuentos muestran eventos de kernels por proveedor. RTF expresa el tiempo de síntesis dividido por la duración de audio. Los valores de VRAM corresponden a mediciones del dispositivo completo antes de crear la sesión y después de la primera síntesis.

| Kokoro | Frío ms | p50 ms | p95 ms | Máx. ms | RTF p50 | Eventos CUDA / CPU | VRAM antes → después MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| INT8 CPU | 2985 | 1577 | 1661 | 1661 | 0,190 | 0 / 4206 | 2470 → 2473 |
| INT8 CUDA | 3200 | 1589 | 1681 | 1681 | 0,191 | 4592 / 506 | 2490 → 3167 |
| FP32 CPU | 3949 | 3113 | 3498 | 3498 | 0,375 | 0 / 3791 | 2481 → 2481 |
| FP32 CUDA | 3244 | 717 | 753 | 753 | 0,086 | 3730 / 229 | 2483 → 3928 |

CUDA ejecutó kernels y produjo audio válido para INT8 y FP32, con operaciones también asignadas a CPU. En FP32, CUDA fue 4,34 veces más rápido que CPU en la mediana cálida. La latencia de INT8 fue similar. Los resultados cubren síntesis local de un ejemplo de 8,307 s. La estabilidad con audio de juego, captura y transmisión simultáneos y la latencia de una ruta de conversión RVC siguen pendientes. DirectML conservó el resultado documentado en la Fase 02.

## Repetir el ensayo GPU

Se necesita Python 3.12 x64, modelos de voz de Fase 02 ya verificados, un entorno con la caché local de ruedas creada por `prepare-voice.ps1` y un controlador NVIDIA compatible. El lock de laboratorio fija los hashes de wheels oficiales de PyPI. El código de ONNX Runtime usa MIT. Las ruedas binarias de NVIDIA quedan sujetas a sus respectivos [términos de CUDA](https://docs.nvidia.com/cuda/eula/) y [términos de cuDNN](https://docs.nvidia.com/deeplearning/cudnn/backend/latest/reference/sla.html).

```powershell
$probeRoot = "runtime/voice/phase-03-tools"
New-Item $probeRoot -ItemType Directory -Force | Out-Null
py -3.12 -m venv "$probeRoot/gpu"
$probePython = "$probeRoot/gpu/Scripts/python.exe"
$baseLock = "$probeRoot/requirements-probe-base.lock"
Get-Content services/voice-engine/requirements-win-x64-py312.lock |
    Where-Object { $_ -notmatch '^onnxruntime==' } |
    Set-Content $baseLock -Encoding ascii
& $probePython -m pip install --no-deps --require-hashes --no-index --find-links runtime/voice/wheels -r $baseLock
& $probePython -m pip install --no-deps --require-hashes --only-binary=:all: --index-url https://pypi.org/simple -r services/voice-engine/requirements-cuda-probe-win-x64-py312.lock
$voiceDirectory = "$env:LOCALAPPDATA/Zarek/LiveStudio/voice"
foreach ($model in @("int8", "fp32")) {
    & "$voiceDirectory/.venv/Scripts/python.exe" tests/voice/probe_cuda.py --models "$voiceDirectory/models" --model $model --provider cpu --report "artifacts/reports/phase-03/kokoro-$model-cpu.json"
    & $probePython tests/voice/probe_cuda.py --models "$voiceDirectory/models" --model $model --provider cuda --report "artifacts/reports/phase-03/kokoro-$model-cuda.json"
}
```

El servicio anuncia `CUDA` en el protocolo solo después de sintetizar con el modelo FP32 local validado y detectar una operación CUDA en el perfil. Al solicitar GPU usa el modelo FP32. Piper y voz automática conservan la ruta CPU. El siguiente comando prepara un entorno de voz alterno y reutiliza los modelos verificados del entorno de voz actual. La instalación de GPU requiere aproximadamente 1,25 GB de ruedas adicionales, más el espacio de instalación.

```powershell
$cudaHome = Join-Path $env:LOCALAPPDATA 'Zarek/LiveStudio/voice-cuda'
./scripts/prepare-voice-cuda.ps1 -CudaHome $cudaHome -WheelCache runtime/voice/wheels
$env:ZAREK_VOICE_HOME = $cudaHome
$env:ZAREK_VOICE_CUDA = '1'
```

Inicia el EXE desde la misma consola. `-WheelCache` es opcional y solo evita descargar de nuevo las ruedas de CPU ya disponibles. Para instalar solo Kokoro agrega `-KokoroOnly`. `-Python312` permite indicar la ruta de un CPython 3.12 x64 cuando no se dispone del lanzador `py`. Para volver al entorno anterior, abre otra consola y ejecuta el EXE desde allí.

El contrato se verifica con `node tests/voice/verify_contract.mjs` y las rutas absolutas del ejecutable Python, `services/voice-engine/src/service.py`, el manifiesto y el directorio de modelos. El argumento `--cuda` exige capacidad CUDA y un WAV generado en ese modo. `--cuda-unavailable` comprueba que un entorno CPU preserve la generación normal y rechace las solicitudes GPU. El modo CPU también se prueba sin argumentos opcionales.
