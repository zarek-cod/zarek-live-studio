# Informe de revisión — Fase 03

Vista previa `0.3.0-preview` para Windows x64. La Fase 02 conserva el [PR #2](https://github.com/zarek-cod/zarek-live-studio/pull/2) en borrador, con aceptación manual pendiente. La Fase 03 parte de `5a4c0b3` en `phase/03-anime-voice-library`. El propietario aportó evidencia histórica de 60 eventos procesados de 60 recibidos en 1 minuto y 22 segundos. En la nueva comprobación, la sala autorizada estaba fuera de LIVE. El conector distinguió el estado, confirmó el cierre y terminó sin reintentos. Recepción de una sesión real durante esta fase, BLOCKED. La disponibilidad de la sesión anónima sigue dependiendo de TikTok. [Evidencia y limitación de la Fase 02](phase-02-connection-hotfix.md)

## Inventario y voz local

| Inventario | Cantidad |
|---|---:|
| Franquicias y personajes investigados | 44 y 232 |
| Fichas de modelos de personaje | 79 entre 75 personajes |
| Fichas que declaran entrenamiento es-419 | 13 |
| Modelos de personajes con permisos verificados e instalables | 0 |
| Voces naturales funcionales | 6 |
| Perfiles originales funcionales | 4 |
| Total de tarjetas del catálogo con los modelos base preparados | 242 |

Las fichas es-419 localizadas incluyen Goku, Vegeta, Goku Black, Anya, Yor, Madara, Yuji, Sukuna, Ichigo, Rem, Aqua, Doraemon e Inuyasha. Los permisos de sus modelos no se verificaron. Las 79 fichas son candidatas de investigación. El resto de entradas documenta búsquedas sin modelo localizado. Las 79 se excluyeron de la instalación por falta de autorización y verificación técnica. Algunas consignan además una fuente rota o archivos de formato sin validar. [Procedencia, descartes y tabla de los 232 personajes](../research/anime-voice-catalog.md)

Voces funcionales es-MX en esta instalación: Ald, Centella, Órbita y Faro. Umbral y los dos hablantes Sharvard son es-ES. Dora, Alex y Santa generan en español con región sin especificar en sus fichas. Los perfiles originales reutilizan modelos. Los modelos base pesan 282.321.883 bytes, o 607.827.252 bytes incluyendo el FP32 opcional. Las 11 muestras de esta fase suman 3.453.500 bytes. [Mediciones y muestras](phase-03-voice-benchmarks.md)

Se seleccionaron Kokoro ONNX, Piper y efectos PCM de la aplicación. La investigación evaluó RVC WebUI, Applio, Qwen3-TTS, GPT-SoVITS, CosyVoice, F5-TTS, OpenVoice, Chatterbox, Fish Speech y Seed-VC. [Decisión de motores, versiones, licencias y GPU](../decisions/0003-character-voice-engine.md)

## Resultado de implementación

El explorador agrupa por franquicia, busca por nombre, filtra y guarda favoritas. La tarjeta distingue idioma de entrenamiento, estado y permisos. El importador revisa y permite editar metadatos, probar una voz base preparada, confirmar o desinstalar el perfil. Acepta un perfil JSON, un ZIP de un solo perfil o un par Piper ONNX y configuración con huellas fijadas. La biblioteca permite seleccionar la voz predeterminada, ajustar cada perfil y comparar el efecto con la voz base. Los pesos compartidos de una voz desinstalada permanecen disponibles para las otras. [Guía e instrucciones de importación](../user-guide/importing-voices.md)

La descarga de un modelo verificado se puede cancelar y volver a iniciar. La vista previa vuelve a verificar los archivos ya presentes y carece de pausa reanudable. Los órdenes por uso y latencia se calculan con datos de la sesión. El funcionamiento con juego y captura simultáneos, el consumo en VRAM durante esa carga y la evaluación subjetiva requieren una prueba posterior.

La conversión neural RVC de voz a voz sigue BLOCKED. No se encontró un conjunto completo de generador, extractor y parámetros con permisos verificados y formato probado para esta ruta Windows. Los efectos locales de Centella, Órbita, Faro y Umbral sí generan audio, mediante síntesis base y procesamiento PCM. La recepción real de eventos y la evaluación auditiva de los candidatos publicados están pendientes. [Seguridad y límites del importador](../security/model-security.md)

Kokoro FP32 usó CUDA en un entorno opcional con 3730 eventos CUDA en el perfil. En la misma prueba, FP32 cálido pasó de 3113 ms p50 en CPU a 717 ms p50 en GPU. El modo ordinario conserva CPU, y el proveedor efectivo se informa al generar. El entorno CUDA tiene sus propios paquetes y requiere materiales FP32 y un controlador compatible. [Mediciones](phase-03-voice-benchmarks.md)

## Verificación

| Comprobación | Resultado |
|---|---|
| Línea base de Fase 02 | PASS, 72 comprobaciones al iniciar |
| Regresión de Fase 03 | PASS, 84 comprobaciones finales: 62 .NET, 14 Node, 7 Python y 1 contrato IPC de voz. Se corrigieron dos regresiones iniciales de comparación de preferencias con perfiles vacíos y se repitió la suite completa. |
| Compilación | PASS en Debug y Release, con cero errores o avisos de compilación. Restauración .NET en modo bloqueado y publicación local Windows x64 con los recursos del catálogo. |
| Catálogo, perfiles y seguridad | PASS, 11 casos .NET de importación, ZIP, verificación SHA-256, rechazo de formatos, persistencia, escalado a 420 fichas y vista previa. |
| Síntesis con voces originales | PASS, 12 generaciones offline y cambios de perfil con cuatro voces. Mediciones y WAV locales. |
| WPF | PASS, búsqueda de Anya, estado restringido, favorita, prueba de Órbita, lectura de comentario simulado, parada y recuperación. |
| TikTok | El conector mantuvo el comportamiento del hotfix. Cuenta autorizada fuera de LIVE en la prueba controlada. Recepción de eventos reales en esta fase, BLOCKED. |
| CUDA opcional | PASS en inferencia real FP32 e INT8 de Kokoro y en contrato del trabajador, con solicitud explícita de GPU, audio válido y rechazo de Piper en modo GPU. |
| RVC v1/v2 e índices externos | BLOCKED. Inferencia y verificación auditiva de esos candidatos, NOT RUN. |

[Captura del catálogo](phase-03-anime-catalog.png) · [Captura de la voz original](phase-03-original-voice.png)

Ejecuta `artifacts/builds/0.3.0-preview/Zarek.Live.Desktop.exe` desde la carpeta completa publicada. Se conservaron `0.1.0-preview`, `0.2.0-preview` y `0.2.1-preview`. [Compilación, preparación y comandos](../user-guide/phase-03-quickstart.md)

Pruebas manuales pendientes para aceptación: escucha de voces en la mezcla del propietario, prueba simultánea con juego y captura, y recepción de eventos en otro LIVE autorizado y activo. Antes de automatizar comentarios en la siguiente fase, validar la cola, el manejo de texto y las licencias del conjunto de voces que se use en público.
