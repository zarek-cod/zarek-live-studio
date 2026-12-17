# Informe de validación — Fase 02

Vista previa `0.2.0-preview`. El [PR 1](https://github.com/zarek-cod/zarek-live-studio/pull/1) se fusionó en `8943ce9` tras 43 pruebas automatizadas y la aprobación del propietario. El tag [v0.1.0](https://github.com/zarek-cod/zarek-live-studio/tree/v0.1.0) quedó publicado. El [informe de Fase 01](phase-01-report.md) identifica la muestra de LIVE como evidencia aportada por el propietario.

## Entrega

Biblioteca de voces en WPF con seis voces probadas, síntesis en español, preferencias migradas, selección de salida, ganancia, parada de emergencia mediante Detener o Esc, velocidad, tono y exportación. La integración con TikTok usa una acción manual sobre un comentario del simulador. El conector conserva su servicio y protocolo v1.

Artefacto `artifacts/builds/0.2.0-preview/Zarek.Live.Desktop.exe`. La compilación 0.1.0-preview se conserva. La carpeta nueva pesa alrededor de 95 MiB y requiere .NET Desktop Runtime 10 x64, Python 3.12 x64 y Node 26 x64 para el conector. Las descargas de 16 wheels con el instalador fijado suman 76.735.404 bytes. El entorno preparado ocupa aproximadamente 190 MiB. Los modelos base sumaron 282.321.883 bytes. FP32 opcional agrega 325.505.369 bytes. Se descargaron por separado y se verificaron por SHA-256. [Guía rápida](../user-guide/phase-02-quickstart.md)

## Ejecución y resultados

| Comprobación | Resultado y evidencia |
|---|---|
| Restauración y compilación | PASS. `dotnet restore --locked-mode`, `scripts/build.ps1 -Configuration Debug` y `scripts/publish.ps1`. Debug y Release con 0 errores y 0 avisos. Publicación Windows x64 completada. |
| .NET, Node y Python | PASS. 62 comprobaciones automáticas. MSTest aprobó 45 en 57,29 s, incluidos los 34 de Fase 01. Node aprobó 9 casos del conector. Python aprobó 7 pruebas unitarias y Node verificó el contrato de voz con el proceso real, incluido WAV y cierre. |
| Contrato, errores y recuperación | PASS. Se comprobaron parámetros, idioma y Unicode, límite de texto, cola, caché y sus cambios, recuperación tras caída del proceso, modelo ausente o dañado, invalidación de rutas y migración de ajustes. |
| Smoke del ejecutable publicado | PASS. UI Automation abrió la biblioteca, reprodujo una prueba WAV bajo el guard de red, cerró la ventana y comprobó el cierre del proceso Python. El smoke independiente del conector generó 10 eventos simulados y cerró Node. |
| WPF, salida y comentario | PASS. El ejecutable de prueba seleccionó una fila simulada, reprodujo su texto en la salida de auriculares, midió la parada y comprobó que se podía reproducir de nuevo. También se enumeraron salidas activas de Windows y se ensayó la parada con un dispositivo explícito. |
| Muestras y benchmark | PASS. Seis voces y una muestra a velocidad aumentada. [Métricas y comandos](phase-02-voice-benchmarks.md). |
| Resistencia | PASS. 100 textos variados y 1.000 síntesis breves en Gaming completadas en la repetición. La prueba de 1.000 usó IPC sin acceder a la caché de voz de .NET. |
| Red | PASS para el guard de Python a nivel de proceso en el worker y el CLI Piper. Síntesis, cambio de voz, salida WASAPI y escritura de WAV se ejercitaron con los paquetes y datos ya locales. El guard intercepta eventos de sockets de Python. La prueba no constituye un bloqueo general de bibliotecas nativas ni alteró el firewall. |
| Dependencias | PASS en las consultas efectuadas. OSV mostró avisos para el pip 25.0.1 inicial. Se fijó y verificó pip 26.3.1 y se repitió la consulta para los 16 paquetes instalados, con cero coincidencias. NuGet y npm tampoco reportaron avisos para el árbol comprobado. |
| Aceleración NVIDIA | FAIL para el ensayo DirectML INT8. La variante distribuida funciona con CPU. |
| Conversión RVC | BLOCKED. Se evaluaron formatos, versiones, dependencias de inferencia y modelos candidatos. La prueba requiere un modelo objetivo con procedencia, permisos y formato adecuados. |
| Qwen3-TTS | NOT RUN. Se evaluaron variantes, licencias y requisitos. Sus pesos y dependencias quedaron fuera de la instalación. |
| Calidad subjetiva, cambio físico de salida y captura en TikTok LIVE Studio | NOT RUN. Requieren revisión del propietario y de su configuración de captura. |

La vista previa registra errores mediante códigos locales y mantiene los WAV temporales en un directorio aleatorio del perfil de usuario. El instalador de modelos verifica tamaño y SHA-256 antes de mover la descarga a su ubicación final. Los modelos quedan en el almacenamiento local. Las pruebas no cargaron checkpoints pickle de terceros.

Incidencias resueltas durante el desarrollo. La importación nativa del motor se movió a la inicialización del trabajador para evitar un bloqueo observado con los pipes de Windows. La primera instalación detectó un hash incorrectamente transcrito del JSON Sharvard; se corrigió y se volvió a comprobar contra el archivo de la revisión fijada. Piper pasó de iniciar la CLI por texto a conservar el proceso por configuración. Esto redujo las generaciones calientes, aunque el primer arranque sigue siendo notable.

## Pendientes del propietario

Escuchar las muestras en `artifacts/reports/phase-02/audio-samples/`, verificar pronunciación y nivel en su mezcla y aprobar el alcance de la vista previa. Para una evaluación futura de RVC, usar una voz objetivo con consentimiento verificable, formato seguro u ONNX, huella fija y permisos claros de uso de salida y redistribución. Mantener los motores experimentales aislados de la instalación principal.

[Captura real de la biblioteca](phase-02-voice-library.png) · [Guía de configuración](../user-guide/voice-configuration.md) · [Investigación de motores](../decisions/0002-voice-engine-selection.md)
