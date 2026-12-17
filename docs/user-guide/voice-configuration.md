# Configuración de voz

## Catálogo de esta vista previa

| Voz | Motor | Variante declarada |
|---|---|---|
| Dora | Kokoro ONNX | Español, femenina |
| Alex | Kokoro ONNX | Español, masculina |
| Santa | Kokoro ONNX | Español, masculina |
| Ald | Piper | Español de México |
| Sharvard F | Piper | Español de España, hablante femenino 1 |
| Sharvard M | Piper | Español de España, hablante masculino 0 |

El catálogo muestra la instalación y deja filtrar por motor, idioma y categoría. Al marcar favoritas, puedes encontrarlas en la categoría **Favoritas**. El modelo Ald declara `es_MX`. La documentación de Kokoro agrupa sus tres voces bajo español `es` y no identifica una variante latinoamericana concreta.

Los ajustes quedan en `%LOCALAPPDATA%\Zarek\LiveStudio\preferences.json`. Se migran las preferencias de la Fase 01 y se guardan la voz, el respaldo, las favoritas y los parámetros de audio. El texto de prueba y la caché de audio de la sesión se mantienen en memoria. Una exportación a WAV requiere elegir un archivo.

## Controles y comportamiento

| Control | Comportamiento |
|---|---|
| Volumen 0–100 % | Ganancia aplicada al WAV preparado. Se comprueba el pico para evitar saturación. |
| Normalización | Ajuste por pico con amplificación acotada. Se aplica antes del volumen. |
| Velocidad 0,75×–2,00× | Parámetro nativo en ambos motores. Piper usa la escala de duración inversa. |
| Tono −12 a +12 | Cambio espectral por semitonos con NAudio. Conserva el número de muestras y la frecuencia del WAV. Los ajustes extremos pueden introducir artefactos audibles. |
| Salida | WASAPI compartido. El dispositivo se comprueba al reproducir. Si el elegido desapareció, la próxima reproducción usa el predeterminado. Una pérdida durante la reproducción se muestra como error. |
| Automático y CPU | Kokoro INT8. Automático limita a cuatro hilos de inferencia y CPU permite hasta ocho. |
| Gaming | Kokoro INT8 hasta dos hilos y sin espera activa entre bloques de inferencia. Piper se inicia con prioridad inferior a la normal. |
| Alta calidad | Disponible con `prepare-voice.ps1 -HighQuality` para Kokoro FP32. Consume más almacenamiento y memoria. |
| GPU | La vista previa selecciona CPU. Consulta el informe para los resultados de la evaluación de hardware. |
| Precarga | Carga Kokoro al abrir la pestaña. Se conserva una sesión principal y se libera tras cinco minutos sin actividad. |

El motor de respaldo puede responder ante un fallo de preparación o síntesis de la voz principal. **Último motor** indica cuál produjo el WAV. El intento de respaldo conserva el texto y los parámetros de audio, pero usa una voz instalada de ese motor.

## Audio en TikTok LIVE Studio u OBS

En **Dispositivo de salida**, elige la salida que quieres compartir y comprueba primero con un WAV local. Si TikTok LIVE Studio permite capturar audio del sistema en tu configuración, actívalo para esa misma salida y observa su medidor. En OBS en Windows, puedes configurar el audio del escritorio para el dispositivo seleccionado o usar la captura de audio de aplicación cuando esté disponible. Evita captar la misma salida por dos fuentes para evitar duplicación. El comportamiento depende de la configuración de captura del equipo. [Guía de captura de aplicación de OBS](https://obsproject.com/kb/application-audio-capture-guide)
