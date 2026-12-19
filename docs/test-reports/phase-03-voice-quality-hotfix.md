# Validación de voces neuronales — 0.3.1-preview

El propietario rechazó la calidad de la vista previa 0.3.0 y señaló la discrepancia entre una tarjeta seleccionada y la voz del reproductor. El hotfix conserva la rama `phase/03-anime-voice-library` y parte de `da10f26`. La evaluación auditiva del propietario determina la aceptación de la Fase 03.

## Modelo de cada voz

La biblioteca abre en **Voces instaladas**. **Explorar personajes** muestra recursos verificados para instalar cuando los hay. **Investigación** aloja las fichas de personajes sin modelo funcional visible. La selección determina la voz que se puede reproducir. Por ejemplo, elegir a Becky Blackbell inhabilita la reproducción para esa tarjeta y explica el estado. La prueba de voz seleccionada desactiva el respaldo automático. El respaldo durante lectura de un comentario real requiere activación expresa e informa el nombre de la voz reproducida.

Kokoro ONNX y Piper se conservan como TTS ligeros. Los perfiles de radio, resonancia y voz robótica de 0.3.0 se identifican como efectos PCM. **Qwen3-TTS VoiceDesign** genera voces originales a partir de texto y descripción sin grabaciones previas. **RVC** usa una síntesis base para calcular rasgos de contenido y frecuencia fundamental y luego renderiza audio con el generador de destino. Los pesos de los motores opcionales se preparan fuera del ejecutable.

## Revisión de candidatos de personajes

El inventario de Fase 03 conserva 79 fichas. Se revisaron las 13 que declaran entrenamiento latinoamericano. Las páginas de ficha permiten contrastar metadatos. La disponibilidad del binario, su integridad, los permisos y la compatibilidad ejecutable son verificaciones independientes. Los paquetes de personajes de esta tabla quedaron sin descargar y sus permisos para uso público siguen sin verificar. La identidad de doblaje procede de las fichas o del distribuidor, que acredita el reparto de la obra. [Inventario de Fase 03](../research/anime-voice-catalog.md) · [Reparto latino de SPY x FAMILY](https://www.crunchyroll.com/es/news/announcements/2023/10/26/elenco-staff-doblaje-latino-spy-x-family-temporada-2) · [Reparto de Dragon Ball, Toei](https://toei-animation-usa.com/press-releases/pressrelease-11-5-26.pdf)

| Candidatos | Estado de la fuente y bloqueo |
|---|---|
| [Anya](https://voice-models.com/model/1qZgJqGC1A6), [Yor](https://voice-models.com/model/1qSMbVVgTU2) | ZIP/RVC v2 y RMVPE declarados, audio del doblaje. Las fichas registran los enlaces originales caídos o un enlace alternativo sin validación. Falta permiso para el uso de la voz y del material. |
| [Goku](https://voice-models.com/model/99V), [Vegeta](https://new.voice-models.com/model/9aB), [Goku Black](https://new.voice-models.com/model/9au) | Fichas de Ezarot, RVC v2. Los enlaces de terceros carecen de huella verificada y de permiso expreso de los titulares o intérpretes. |
| [Madara](https://voice-models.com/model/9nT), [Yuji](https://voice-models.com/model/1vNSZBXLtJ1), [Sukuna](https://voice-models.com/model/1yezxRIinRb) | Fichas RVC v2/RMVPE con ZIP atribuido a un publicador comunitario. No se acreditó una licencia para las voces del doblaje. |
| [Ichigo](https://voice-models.com/model/8Ol), [Rem](https://voice-models.com/model/9bA), [Aqua](https://voice-models.com/model/9av) | Fichas RVC v2. La ficha de Rem identifica al publicador y a la intérprete. La documentación publicada carece de autorización e identidad binaria verificable. |
| [Doraemon](https://voice-models.com/model/1y2Aavf5Voq), [Inuyasha](https://voice-models.com/model/1B11Cj2jjQW) | ZIP/RVC v2 y RMVPE publicados por la comunidad. Falta autorización de uso sobre el modelo y las grabaciones de doblaje. |

Se buscaron alternativas autorizadas para las fichas prioritarias. Las fuentes del distribuidor identifican a los intérpretes, y la búsqueda no encontró licencias aplicables a los modelos publicados. Las voces diseñadas por descripción tienen nombres originales y prescinden de referencias vocales de personajes.

## Motores y activos evaluados

| Motor | Variante y evaluación |
|---|---|
| Qwen3-TTS | La variante 1.7B VoiceDesign permite diseñar voces directamente en español. Se priorizó sobre 0.6B CustomVoice, que ofrece voces predefinidas, y los dos modelos Base, que requieren una referencia para clonación. Los cuatro publican pesos Apache-2.0 y se evaluaron según método, dependencias y recursos. [Repositorio y variantes](https://github.com/QwenLM/Qwen3-TTS) · [VoiceDesign](https://huggingface.co/Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign) |
| RVC WebUI y Applio | RVC emplea un generador compatible, un extractor de contenido y un método F0. Los modelos y componentes no se pueden intercambiar únicamente por llevar la etiqueta v1 o v2. El candidato Saisho aporta pesos v2 con frecuencia de 48 kHz y F0. La ficha declara CC BY 4.0 y datos de voz propios. [RVC WebUI](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI) · [Applio](https://github.com/IAHispano/Applio) · [Modelo de Saisho Utane](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC) |
| Chatterbox | Multilingual es-MX/LatAm publica una variante MIT. Evaluación documental. Se priorizó Qwen para diseño desde una descripción. [Ficha oficial](https://huggingface.co/ResembleAI/Chatterbox-Multilingual-es-mx-latam) |
| OpenVoice | V2 documenta uso multilingüe, español y transferencia de timbre. Requiere referencia autorizada y validación de su entorno. Evaluación documental. [Repositorio](https://github.com/myshell-ai/OpenVoice) |
| CosyVoice | Fun-CosyVoice3-0.5B declara español. Se difirió un segundo entorno de TTS expresivo y se conserva como alternativa documental. [Repositorio](https://github.com/FunAudioLLM/CosyVoice) · [Modelo](https://huggingface.co/FunAudioLLM/Fun-CosyVoice3-0.5B-2512) |

## Comparación de la misma frase

> ¡Hola, Luna_27! ¿Listos para la partida? Gracias por las cinco rosas. Vamos dos a uno, equipo. Si se abre el camino por la derecha, nos reunimos en la torre y esperamos a Sofía antes de avanzar.

| Archivo | Motor y voz | Inicio hasta WAV completo | Duración |
|---|---|---:|---:|
| `kokoro-dora.wav` | Kokoro ONNX INT8, Dora CPU | 4,845 s | 12,337 s |
| `piper-ald.wav` | Piper, Ald CPU | 9,097 s | 15,016 s |

El banco conserva la frase y los WAV en `artifacts/reports/phase-03-hotfix/audio-samples`. La ejecución de Piper emitió una advertencia de discrepancia en el recuento de palabras. Las métricas de PCM, tiempo y memoria sirven para validar inferencia y capacidad. La escucha comparativa queda pendiente del propietario.

### Qwen3-TTS 1.7B VoiceDesign

PASS. Los diez perfiles se generaron localmente en la RTX 5060 Laptop, controlador 616.56, PyTorch 2.14.0+cu130 y BF16. El trabajador usó SafeTensors del paquete oficial y desactivó la ejecución de código remoto y las conexiones de red durante la prueba. Los 11 archivos de modelo y tokenizador suman 4.520.159.099 bytes. Todos pasaron la comprobación SHA-256. El marcador de instalación asocia cada perfil a la revisión y a la huella del manifiesto después de producir el WAV.

| Perfil y estilo solicitado | Síntesis | Audio |
|---|---:|---:|
| Luma, juvenil y alegre | 43,190 s | 13,28 s |
| Darío, héroe enérgico | 35,260 s | 13,44 s |
| Bastián, grave y autoritario | 36,204 s | 12,56 s |
| Elisa, suave y cercana | 37,894 s | 15,28 s |
| Valeria, enérgica | 38,700 s | 15,12 s |
| Noctis, oscuro y teatral | 35,017 s | 14,64 s |
| Orión, narrador épico | 33,281 s | 14,24 s |
| Nico, cómico | 30,950 s | 13,60 s |
| Tomás, tranquilo | 27,035 s | 11,84 s |
| Astra, asistente futurista | 29,105 s | 12,72 s |

La síntesis tuvo una mediana de 35,139 s y un factor de tiempo real de 2,276 a 3,252. La carga inicial registrada fue de 10,947 a 12,031 s en dos procesos. El pico fue de 4.467 MiB asignados y 4.874 MiB reservados por PyTorch en GPU, con 2.373 MiB de RAM residente. Los diez WAV son PCM16 mono de 24 kHz y tienen huellas distintas. Los resultados no miden juego ni captura concurrentes. La interfaz empieza a reproducir cuando recibe el WAV completo.

### RVC con Saisho Utane

El checkpoint Saisho v2/F0 de 57.577.658 bytes, revisión `7a61b17`, coincidió con SHA-256 `82312a29a3996a451aaa3d3776566cec85b47b5414fce53da82b2d66b04f3d35`. Un proceso independiente lo leyó con `weights_only=True`, verificó estructura, tipos y dimensiones y exportó SafeTensors. Se prepararon también ContentVec y RMVPE con las huellas fijadas. El trabajador de inferencia usa archivos SafeTensors. [Origen y atribución CC BY 4.0](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC/tree/7a61b17e4f014fc5013a489f2b5cd3a7ee9e2b1a)

PASS en CPU para conversión de audio de Kokoro con FAISS 1.16.1 opcional, `indexRate=0,25` y `protect=0,33`. Carga 3,938 s, conversión 10,403 s, salida 9,192 s y factor de tiempo real 1,132. La salida real es PCM16 mono a 48 kHz. La compatibilidad de arquitecturas incluye una ruta v1 y una v2. La validación con un modelo autorizado corresponde a v2. [Componentes RVC fijados](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/tree/81eed5e8f68b6bed1789f682fe78cdd324495afc)

La primera integración .NET agotó el plazo en el trabajador de RVC. La corrección precarga las dependencias, ejecuta la inferencia en el hilo principal de Python y lee el IPC en un hilo separado que puede registrar la cancelación. El ensayo Piper → Saisho con FAISS produjo 15,016 s de audio y completó la solicitud en 18,597 s en frío y 14,820 s con el modelo cargado. Pasaron cancelación, recuperación, descarga de modelo y cierre del proceso. La repetición de la integración .NET produjo `saisho-kokoro.wav` con texto nuevo y verificó voz, motor RVC, revisión y PCM16 a 48 kHz.

PASS en CUDA para el mismo WAV de Piper, con FAISS y la RTX 5060. El trabajador tardó 4,843 s en frío, incluidas carga y conversión, y 0,979 s con el modelo cargado. La conversión cálida tardó 0,963 s, RTF 0,064, con 1.525.202.432 bytes asignados y 1.931.476.992 reservados por PyTorch. El ensayo tomó como entrada el WAV ya sintetizado. El tiempo de generación TTS base se mide por separado. Las dos muestras comparables están en `audio-samples/saisho-piper-cpu.wav` y `audio-samples/saisho-piper-cuda.wav`.

Conserva la atribución «Modelo de voz de Saisho Utane, CC BY 4.0. Conversión de los pesos a SafeTensors por Zarek Live Studio» cuando corresponda al uso del modelo. Saisho es una voz original de prueba. [Licencia](https://creativecommons.org/licenses/by/4.0/) · [Ficha de modelo](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC)

## Regresión y entrega

| Verificación | Resultado |
|---|---|
| Línea base | PASS, 84 comprobaciones de 0.3.0. |
| Regresión del hotfix | PASS, 92 comprobaciones. 66 .NET, 14 Node, 11 Python y un contrato IPC de voz. |
| Inferencias adicionales desde .NET | PASS, dos pruebas con modelos preparados. Qwen generó dos voces de texto nuevo y RVC convirtió la síntesis base a PCM. |
| Reproducción neuronal en escritorio | PASS. WPF generó y reprodujo con WASAPI 2,72 s de Luma mediante Qwen y CUDA y 2,37 s de Saisho mediante RVC y CPU. Se verificaron los identificadores, motores, revisiones y controles de repetición y exportación. |
| Depuración y compilación | PASS, Debug y Release sin errores ni advertencias de compilación. |
| TikTok | PASS en contratos de conexión y reconexión y lectura manual de comentario simulado. Esta fase carece de una nueva muestra de un LIVE real autorizado. |
| Escucha y entorno de transmisión | Pendiente de aceptación del propietario. Efecto sobre FPS y uso simultáneo con juego y captura, NOT RUN. |

Se reprodujo en WPF el caso de Becky Blackbell. Después de generar con Dora y elegir a Becky en **Investigación**, se deshabilitaron Generar, Repetir y Exportar y se retiró el audio anterior. Se generó con Ald, se cambió la selección durante la reproducción y se descartó el resultado anterior. La prueba de comentario simulado reprodujo voz local, detuvo la salida en 15,6 ms, recuperó la reproducción y confirmó el cierre de Node. La prueba .NET de Qwen generó texto nuevo con Luma y Astra y comprobó resultados distintos, con la voz y el motor correctos.

La comprobación de **Importar voz** admite el archivo principal de un paquete Qwen autorizado y verifica su carpeta completa. La preparación registra una voz después de generar su WAV de prueba. El preparador RVC admite un checkpoint local que coincide con la revisión fijada de Saisho. Los paquetes se conservan localmente. Un catálogo RVC propio puede declarar perfiles de pesos SafeTensors y su configuración desde `rvc-voices-v1.json` en el directorio RVC. Requiere verificar la procedencia, registrar las huellas en el inventario y probar cada perfil con el trabajador antes de anunciarlo funcional. [Guía de instalación e importación](../user-guide/phase-03-hotfix-quickstart.md)

La instalación de prueba tiene seis voces naturales, diez voces Qwen y un modelo original RVC reproducible. Los cuatro perfiles PCM existentes figuran como efectos. El catálogo de investigación permanece separado y contiene 232 personajes. El ejecutable Windows x64 se entrega en `artifacts/builds/0.3.1-preview/Zarek.Live.Desktop.exe`. Las vistas previas anteriores se conservan. [PR #3 en borrador](https://github.com/zarek-cod/zarek-live-studio/pull/3)
