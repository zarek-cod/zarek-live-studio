# Mediciones de voz — Fase 03

Mediciones del 18 de diciembre de 2026 en Windows 11 x64, Intel Core Ultra 9 275HX y RTX 5060 Laptop de 8151 MiB. El banco usa textos de prueba propios en español, sin lectura automatizada de eventos. La comparación CPU recorre diez textos tres veces por motor. El ensayo CUDA usa un texto de 8,307 s y diez repeticiones cálidas por combinación. Las dos cargas de trabajo tienen métricas separadas.

## Síntesis CPU

| Motor | Primera petición ms | p50 / p95 corto ms | p50 / p95 conjunto ms | RTF p50 | RAM residente / privada MiB |
|---|---:|---:|---:|---:|---:|
| Kokoro INT8 | 1433,6 | 362,3 / 513,9 | 682,8 / 4732,9 | 0,152 | 695,9 / 1440,8 |
| Piper Ald | 6225,8 | 59,1 / 145,8 | 137,5 / 645,2 | 0,022 | 515,0 / 1476,1 |
| Kokoro FP32 | 1194,2 | 422,2 / 607,3 | 833,1 / 5544,8 | 0,182 | 877,3 / 1640,7 |

La primera petición incluye arranque del modelo y síntesis inicial. La RAM se muestreó en el trabajador y sus hijos. El banco registró CPU de Kokoro INT8 10,4%, Piper 89,6% y Kokoro FP32 21,6% en la ventana de muestreo de cada batería. Son estimaciones sobre contadores de proceso y tiempo de pared tomadas en este equipo sin carga de juego controlada. No se midieron FPS.

## Voces originales

Tres ciclos de cuatro voces en modo Gaming. Cambiar entre modelos Piper reinició su proceso de síntesis, mientras los efectos de las voces que comparten Ald se aplicaron sobre la misma base precargada.

| Voz | Tiempo total de las tres generaciones ms | Efecto máx. ms | Base |
|---|---:|---:|---|
| Centella | 6337 / 6454 / 6509 | 3,33 | Ald es-MX |
| Órbita | 103 / 111 / 225 | 1,29 | Ald es-MX |
| Faro | 111 / 141 / 106 | 4,76 | Ald es-MX |
| Umbral | 6675 / 6539 / 6614 | 0,33 | Sharvard M es-ES |

Generación de doce WAV PCM, PASS. La prueba WPF detuvo audio en 15,0 ms y reprodujo el siguiente. Cancelar síntesis en el banco tardó 2227,7 ms en esa muestra. Conversión neural RVC, latencia y memoria de Piper + RVC y Kokoro + RVC quedaron BLOCKED y carecen de mediciones. Evaluación auditiva por el propietario, NOT RUN.

## RTX 5060 Laptop

| Modelo | CPU p50/p95 ms | CUDA p50/p95 ms | VRAM del dispositivo, antes → después |
|---|---:|---:|---:|
| Kokoro INT8 | 1577 / 1661 | 1589 / 1681 | 2490 → 3167 MiB |
| Kokoro FP32 | 3113 / 3498 | 717 / 753 | 2483 → 3928 MiB |

FP32 produjo audio de 8,307 s. El perfil registró 3730 eventos CUDA y 229 CPU. El valor de VRAM corresponde al dispositivo completo. La inferencia GPU y el contrato del trabajador se validaron en un entorno opcional de ONNX Runtime GPU. DirectML sigue con el resultado fallido de la Fase 02. [Comandos, entorno y evidencia CUDA](../decisions/0003-character-voice-engine.md)

## Repetición y muestras

Compila Release y ejecuta `scripts/benchmark-character-voices.ps1`. Los resultados están en `artifacts/reports/phase-03/naturales/benchmark.json` y `artifacts/reports/phase-03/originales/original-voices.json`. Las 11 muestras WAV quedaron en `naturales/audio-samples` y `originales` dentro de la misma carpeta de artefactos. Los archivos GPU se guardaron en `artifacts/reports/phase-03/kokoro-*.json`.
