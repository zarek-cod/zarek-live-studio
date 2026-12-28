# Importación RVC y lectura automática · 0.4.2-preview

Validación en Windows 11, RTX 5060 Laptop de 8 GB, Python 3.12 y .NET 10. La voz de prueba del importador es Saisho Utane, revisión `7a61b17`. Se utilizó por su permiso CC BY 4.0 y porque sus pesos e índice ya estaban disponibles localmente. La atribución del modelo es «Voice model created by Saisho Utane». [Ficha de Saisho](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC/tree/7a61b17e4f014fc5013a489f2b5cd3a7ee9e2b1a)

## Goku adulto latinoamericano

Revisé las cinco fichas del hotfix anterior y busqué otras en Hugging Face, Applio, GitHub y comunidades RVC. Las fichas que corresponden a la voz de Mario Castañeda identifican al intérprete o enlazan pesos. Carecen de autorización verificable para la síntesis y la emisión en LIVE. La etiqueta MIT de Darkame sigue siendo el único contenido de su ficha. El archivo de Vald0Mer0 ahora tiene una huella pública, que acredita el archivo pero no la autorización de la interpretación. [Investigación anterior](goku-live-0.4.1-preview.md#modelo-y-permiso) · [Ficha de Darkame](https://huggingface.co/Darkame/Goku-Mario-Castaneda) · [Archivo de Vald0Mer0](https://huggingface.co/Vald0Mer0/valdillo/tree/e5a7a2b7aeca4c343ae26a40faa0369ba5e25457)

Para evaluar Goku se necesita el `.pth` o ZIP del modelo autorizado de Goku adulto latinoamericano, el `.index` si lo tiene, la revisión o SHA-256 y la referencia al permiso de síntesis y emisión. Si ese LIVE se monetiza, el permiso debe cubrir ese uso. [Importación desde la app](../user-guide/live-comments.md)

## Motor, conector y pruebas

- Zarek conserva el generador, ContentVec y RMVPE de RVC WebUI fijados previamente por revisión. Applio ofrece motores, incrustadores y estimadores adicionales. Esta vista previa usa la implementación clásica compatible con el material disponible y ajusta `indexRate` y `protect` por perfil. El modelo determina la frecuencia y si el generador requiere F0. El tono en semitonos se aplica a los modelos con F0. [RVC WebUI MIT y revisión utilizada](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/tree/81eed5e8f68b6bed1789f682fe78cdd324495afc) · [Arquitectura de Applio](https://docs.applio.org/reference/architecture/)
- Los índices clásicos se convierten a vectores SafeTensors y se consultan por distancia euclídea. En índices IVF se acota la búsqueda mediante sus centroides. Al calentar la voz se mantienen las sesiones, con la síntesis base en CPU para reservar CUDA a RVC. El modo Gaming permite preferir CPU.
- Se conservó el selector de proveedor de código `IConnectorProvider` y el conector Node local fijado. TikTok-Live-Connector y TikTokLive usan un firmante externo por defecto. TikFinity requiere una aplicación y una cuenta, y su contrato público revisado no distingue la procedencia de un evento de prueba. Streamlabs ofrece su propio chat integrado, sin una interfaz pública de exportación del chat a Zarek en la documentación revisada. [Evaluación de conectores y fuentes](goku-live-0.4.1-preview.md#conexión)

| Comprobación | Estado | Resultado |
| --- | --- | --- |
| Importar `.pth` y `.index` directamente | PASS | Saisho RVC V2 a 48 kHz. Inferencia real en CPU y CUDA durante la instalación. |
| Importar ZIP desde WPF | PASS | Modelo visible entre las voces instaladas, verificado en CPU y CUDA. |
| Lectura automática desde WPF | PASS | Sobre un comentario simulado, precarga de 5,71 s y salida WASAPI a los 483 ms tras enviar el comentario. Un comentario leído, dos duplicados y un regalo excluidos. Pausa y desconexión cancelaron la lectura pendiente. La interfaz siguió recibiendo un comentario simulado con la voz sin configurar. |
| Regresiones de Release | PASS | 66 pruebas .NET, 14 pruebas Node, 16 pruebas Python y comprobación del IPC de voz. |
| Recepción TikTok LIVE y reconexión real | BLOCKED | El canal autorizado estaba fuera de directo. TikTok devolvió `roomOffline` y se recibieron cero comentarios reales. |
| Voz de Goku, evaluación auditiva y rendimiento jugando | BLOCKED | Falta el modelo autorizado y siguen pendientes el ensayo auditivo y la medición con un juego activo. |
| Inferencia con un modelo V1 real | NOT RUN | El importador comprueba la dimensionalidad V1 de 256 características. Se probó un modelo real V2. |

El registro de pruebas y los WAV de Saisho quedan en `artifacts/reports/rvc-0.4.2/`. La simulación comprueba la integración local y de audio. Para verificar un directo activo, usa `node tests/manual/probe-live.mjs @usuario_autorizado` mientras entra un comentario nuevo.

## Mediciones del modelo autorizado de prueba

Se usó el texto «¡Hola desde Lima! ¿Vamos a la torre?», RVC V2 con RMVPE, tono 0 y 48 kHz de salida. Se ejecutaron tres conversiones por caso. La mediana en caliente excluye la primera. El tiempo CPU es acumulado por el proceso Python durante toda la prueba. RAM corresponde a su pico de conjunto de trabajo. VRAM corresponde al máximo asignado por PyTorch en la primera conversión.

| Base | Proveedor | Índice | Protect | Conversión caliente | CPU acumulada | Pico RAM | Pico VRAM |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Dora | CUDA | 0 | 0,33 | 116 ms | 16,1 s | 1998 MiB | 980 MiB |
| Dora | CUDA | 0,25 | 0,33 | 153 ms | 17,7 s | 2279 MiB | 980 MiB |
| Dora | CUDA | 0,25 | 0,18 | 150 ms | 17,6 s | 2278 MiB | 980 MiB |
| Ald | CUDA | 0,25 | 0,33 | 194 ms | 16,0 s | 2282 MiB | 1015 MiB |
| Dora | CPU | 0,25 | 0,33 | 2518 ms | 41,9 s | 2405 MiB | 0 MiB |

Dora con CUDA e índice desactivado fue la combinación más rápida de esta muestra. Los cinco WAV quedaron sin muestras saturadas y con picos entre −4,0 y −3,23 dBFS. La elección de timbre y pronunciación queda para una evaluación auditiva del modelo solicitado. El muestreo global de GPU alcanzó 79 % y 6350 MiB, incluidos los demás procesos del sistema. El ensayo se realizó sin un juego controlado.

Repite el banco con `tests/voice/capture_hotfix_natural.py --text` para generar las bases y `tests/voice/verify_rvc.py --voice <id> --mode gpu --index-rate 0.25 --protect 0.33 --runs 3` con los directorios de modelo, entrada y salida. La muestra de WPF, su JSON y la captura están en `artifacts/reports/rvc-0.4.2/desktop-final/`.
