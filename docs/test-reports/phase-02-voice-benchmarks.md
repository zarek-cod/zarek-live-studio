# Benchmarks locales — Fase 02

17 de diciembre de 2026. Windows 11 Pro x64 26300, Intel Core Ultra 9 275HX de 24 procesadores lógicos, 31,4 GiB de RAM visible y RTX 5060 Laptop. Python 3.12.10, Kokoro ONNX 0.6.1, Piper 1.9.2 y ONNX Runtime CPU 1.32.0. La máquina estaba en uso normal de desarrollo, sin un juego ni una transmisión como carga controlada.

## Carga, generación y RTF

`scripts/benchmark-voice.ps1 -Repeats 3 -Soak 100` inició el trabajador con un guard de red Python, generó tres repeticiones de los diez textos requeridos por motor y validó todos los WAV. El conjunto contiene comentarios cortos, tres longitudes mayores, números, abreviaturas, emojis y tildes. Las frases y las mediciones por solicitud quedan en el JSON reproducible `artifacts/reports/phase-02/benchmark.json`.

| Motor en CPU | Primera solicitud de síntesis desde IPC | Carga ONNX | Síntesis caliente p50 / p95 / máx. | Comentarios cortos p50 / p95 | RTF p50 / p95 / máx. |
|---|---:|---:|---:|---:|---:|
| Kokoro INT8, Automático | 1.459 ms | 1.092 ms | 749 / 5.141 / 5.577 ms | 358 / 575 ms | 0,162 / 0,178 / 0,184 |
| Piper Ald, Automático | 7.087 ms | Incluida en la primera solicitud de la CLI | 122 / 730 / 1.064 ms | 67 / 108 ms | 0,026 / 0,063 / 0,077 |
| Kokoro FP32, Alta calidad | 1.402 ms | 1.038 ms | 970 / 6.395 / 6.969 ms | 467 / 709 ms | 0,210 / 0,221 / 0,231 |

El proceso Python tardó 6.542 ms en inicializar la primera vez de esta serie. En Kokoro INT8 el primer bloque interno de «Hola.» se produjo a los 275 ms tras cargar el modelo. En FP32 fueron 151 ms. En la vista previa la reproducción empieza cuando termina el WAV completo y .NET lo prepara. Piper entrega el WAV de la CLI al cierre de cada archivo, sin un tiempo del primer bloque expuesto por IPC v1. RTF divide tiempo de generación por duración. Se midió sin reproducción ni espera en la cola de la interfaz. El objetivo de 500 ms se alcanzó en la mediana de comentarios cortos, con algunos casos fuera del objetivo.

| Motor | CPU media en la ráfaga desde el árbol de procesos | RAM residente al final de la serie | Memoria privada al final |
|---|---:|---:|---:|
| Kokoro INT8 | 10,65 % | 695,89 MiB | 1.440,72 MiB |
| Piper Ald | 93,03 % | 492,35 MiB | 1.474,09 MiB |
| Kokoro FP32 | 21,16 % | 877,55 MiB | 1.640,95 MiB |

La CPU se divide entre los 24 procesadores lógicos. Las cifras son de generación continua con la cola de prueba ocupada. Piper fue rápido tras el arranque y usó una fracción alta de CPU durante esa prueba. Kokoro INT8 en Gaming es la opción prevista para reducir concurrencia mediante dos hilos. La producción usa exclusivamente el proveedor CPU. `nvidia-smi` mostró 8.151 MiB totales, 3.137 MiB usados y 1 % de utilización en una muestra del equipo. Son datos de todo el sistema, sin atribución al proceso de voz.

## Cancelación y estabilidad

- **WPF, reproducción:** 16,23 ms desde invocar Detener hasta que la vista mostró **Detenido**. Después se reprodujo un segundo audio en la salida elegida. La prueba ejecutó primero un comentario del simulador y cerró el proceso Node al cerrar la ventana.
- **Python, síntesis:** 2.291,72 ms desde cancelar hasta que el trabajador confirmó la cancelación del texto largo en la prueba directa. La inferencia no se interrumpe dentro de un bloque nativo. La aplicación usa su plazo de gracia y reinicia el proceso si el bloque no termina a tiempo.
- **Resistencia de 100 textos variados:** PASS, 141,73 s. p50 795,96 ms, p95 5.289,01 ms y máximo 6.648,09 ms. Memoria residente final 703,69 MiB y privada 1.440,89 MiB.
- **Resistencia de 1.000 solicitudes breves, Gaming:** PASS en la repetición, 166,95 s. p50 153,15 ms, p95 182,51 ms y máximo 227,17 ms, con 6,42 % de CPU del equipo. RAM residente pasó de 261,95 a 228,34 MiB y memoria privada de 978,46 a 972,10 MiB desde el calentamiento hasta la última solicitud. El primer intento falló con un error de motor sin causa específica y la repetición con diagnósticos ampliados completó las 1.000 solicitudes. `scripts/benchmark-voice.ps1 -Soak 1000 -SoakOnly` guarda los puntos intermedios en `artifacts/reports/phase-02/soak.json`.

## RTX 5060 y DirectML

Con Driver 616.56, DXGI enumeró la RTX 5060 como adaptador 0. ONNX Runtime DirectML 1.24.4 pudo ejecutar el control CPU del modelo INT8. Al crear la sesión DML sobre la RTX se produjo una excepción nativa de acceso `0xC0000005`, repetida en una prueba aislada limitada a DML. Resultado **FAIL** para esa combinación. Los archivos `directml.json` y `directml-gpu.json` conservan adaptador y punto del fallo. FP32 sobre DML quedó **NOT RUN** tras el fallo de sesión. [Documentación de DirectML](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html)

## Muestras de audio

`artifacts/reports/phase-02/audio-samples/` contiene las seis voces a velocidad normal y Dora a 1,40×. Se verificaron PCM de 16 bits, frecuencia declarada, duración y muestras no nulas. Dora duró 8,29 s con velocidad normal y 5,78 s a 1,40×. Las muestras se generan para evaluación local. La naturalidad, la pronunciación y la utilidad en directo requieren evaluación auditiva del propietario. RVC no produjo muestras en esta fase.
