# Registro de cambios

## 0.4.2-preview — Importación local y lectura RVC

- Importa pesos RVC V1/V2, un índice FAISS compatible o un ZIP, registra la procedencia y prueba la inferencia antes de instalar.
- Permite elegir un modelo RVC instalado para leer comentarios, precargarlo antes de conectar y conservar la salida, el volumen y la velocidad.
- Mantiene la recepción de eventos independiente de la lectura. Los errores de voz aparecen en el panel.

## 0.4.1-preview — Goku latino y diagnóstico de LIVE

- En TikTok LIVE, la lectura automática muestra que falta un modelo autorizado de Goku adulto en español latino. La lectura de prueba del simulador requiere activación manual.
- El conector local 0.2.2-preview actualiza `tiklive/core` a 0.7.0 y detiene las solicitudes internas ante un fallo HTTP para que el controlador respete el plazo de reintento.
- La vista previa queda pendiente de un modelo autorizado, un LIVE con comentarios verificables y aprobación auditiva.

## 0.4.0-preview — Lectura automática de comentarios

- El panel de conexión lee comentarios nuevos de TikTok LIVE o del simulador con Luma, una voz juvenil original de Qwen3-TTS en español latino.
- La lectura se puede pausar desde el panel o con **Esc**. La cola vocal limita los comentarios en espera y se cancela al desconectar.

## 0.3.1-preview — Voces neuronales

- La biblioteca diferencia voces reproducibles, paquetes disponibles e investigación. La selección controla la generación, repetición y exportación de la voz activa.
- Admite Qwen3-TTS VoiceDesign para perfiles originales y RVC para convertir la síntesis base con un modelo autorizado.
- Añade importación de un paquete Qwen verificado y preparación local de Saisho para RVC con exportación restringida a SafeTensors.
- La reproducción identifica el motor y la voz. La caché incluye el modelo y su revisión. El respaldo en lectura real requiere activación expresa.

## 0.3.0-preview — Biblioteca de personajes

- Catálogo de investigación por franquicia, con búsqueda, filtros, favoritos y ajustes por voz.
- Voces originales derivadas de TTS local mediante efectos de audio. Importación de perfiles JSON y ZIP e instalación de pares Piper ONNX y configuración con huellas fijadas.
- Prueba de texto y lectura manual de un comentario seleccionado desde el panel de eventos.
- Se mantuvieron las funciones de Kokoro y Piper y el conector de 0.2.1-preview.

## 0.2.1-preview — Hotfix de conexión

- Diagnóstico de conexión por etapa con causa sanitizada, identificador, versiones, intento, duración y códigos HTTP o WebSocket disponibles.
- Clasificación de fallos anidados de Effect y reconexión acotada para fallos transitorios confirmados.
- El panel permite comprobar Node, IPC y HTTPS básico en modo real, consultar detalles y abrir o copiar el diagnóstico.
- Se reprodujo una respuesta HTTP 200 de TikTok que impedía preparar la sesión anónima requerida por tiklive 0.6.0. La vista previa identifica ese caso y termina el intento.

## 0.2.0-preview — Fase 02

- Biblioteca WPF con seis voces españolas, Kokoro ONNX en CPU y Piper como alternativa.
- Síntesis local por IPC v1, cola de voz independiente, precarga, respaldo y caché acotada.
- Reproducción y parada WASAPI, selección de salida, velocidad nativa, tono independiente, volumen, normalización y exportación WAV.
- Migración de preferencias y lectura manual de un comentario simulado desde el panel LIVE.
- Pruebas y benchmarks de CPU. Aceleración directa y conversión RVC quedan pendientes de validación.

## 0.1.0 — Fase 01

- Validación manual del propietario en un LIVE autorizado con 14 eventos procesados y 0 descartados en la muestra.
- Aprobado el avance a la Fase 02. La resistencia prolongada y la reconexión real quedan para validación posterior.

## 0.1.0-preview — Fase 01

- Panel WPF para conectar, revisar eventos y estadísticas, filtrar el historial y consultar diagnóstico.
- Contrato IPC v1 sobre JSON Lines con proveedor de lectura tiklive, simulador determinista y gestión del proceso Node.
- Preferencias JSON locales, reintentos acotados, deduplicación y contabilización de regalos de racha al cierre.
- Scripts reproducibles, pruebas unitarias, de contratos y de integración, y vista previa Windows x64.

## Sin versión publicada — preparación
- Estructura de directorios y documentación inicial.
- Reglas de desarrollo, privacidad, pruebas y control de versiones.
- Sin implementación ni pruebas funcionales ejecutadas.
