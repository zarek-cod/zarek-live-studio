# Estrategia de pruebas

## Fase 01

Ejecuta `scripts/prepare.ps1`, `scripts/build.ps1 -Configuration Release` y `scripts/test.ps1 -Configuration Release`. MSTest ejecuta las pruebas de dominio, persistencia e IPC real entre .NET y Node. El runner de Node valida contratos y el adaptador con las capas de prueba WebSocket y HTTP de tiklive. El ejecutable de rendimiento reutiliza la ventana WPF y el conector, y registra capacidad, CPU, RAM y tiempos locales.

Consulta el [informe de ejecución](test-reports/phase-01-report.md) y los [pasos para un LIVE autorizado](user-guide/phase-01-quickstart.md#validar-con-tu-live-real).

## Fase 02

Tras preparar las dependencias de voz y compilar Release, ejecuta `scripts/test-voice.ps1 -Configuration Release`. Aplica un guard de red a los procesos Python de prueba, ejecuta unitarias de Python, validación del contrato en Node y las suites .NET de ambas fases con los modelos locales. `scripts/benchmark-voice.ps1` produce métricas y WAV. `tests/manual/verify-voice-preview.ps1` prueba el EXE publicado por UI Automation.

Consulta el [informe de la fase](test-reports/phase-02-report.md) y los [benchmarks](test-reports/phase-02-voice-benchmarks.md).

## Fase 03

Ejecuta `scripts/test-voice.ps1 -Configuration Release` para las regresiones anteriores y los casos de importación, permisos, huellas, ZIP, persistencia, catálogo de 420 entradas y conversión PCM de las voces originales. `scripts/benchmark-character-voices.ps1` mide 12 cambios de voz y repite las pruebas de los motores naturales. Guarda los WAV y datos de banco bajo `artifacts/reports/phase-03`.

El harness WPF `Zarek.Live.Performance.exe <directorio> --catalog` prueba la búsqueda, que una ficha con permisos pendientes tenga sus acciones de modelo inhabilitadas, favoritos y reproducción de una voz original. `--voice` comprueba lectura de un comentario simulado y cancelación. Consulta el [informe de fase](test-reports/phase-03-report.md) y los [benchmarks](test-reports/phase-03-voice-benchmarks.md).

## Hotfix 0.4.1

`--comments-gate` verifica que el modo LIVE muestre el bloqueo de voz y que la simulación permanezca en silencio hasta activar su prueba. Para comprobar recepción real, ejecuta `node tests/manual/probe-live.mjs @usuario_autorizado` mientras alguien envía un comentario nuevo. La prueba ejecuta el conector de solo lectura, termina al recibir el primer comentario y registra únicamente su estado y el contador.

## Hotfix 0.4.2

`scripts/test-voice.ps1 -Configuration Release` comprueba el contrato del conector, la cola y el motor local. Las pruebas Python del importador cubren ZIP con rutas inválidas, autorización, límites de índices y cambios de huella. El ejecutable de rendimiento admite `--rvc-import` para importar un ZIP de prueba desde WPF y escuchar el resultado con el dispositivo físico. `--comments-gate` comprueba que el conector acepta eventos aunque falte el modelo. La lectura simulada y el ensayo del LIVE se registran por separado. [Informe de 0.4.2](test-reports/rvc-live-0.4.2-preview.md)

## Estrategia para las siguientes fases

## Capas
- Unitarias: reglas, normalización, prioridades, deduplicación, validaciones, plantillas y migraciones.
- Contratos: compatibilidad de mensajes entre .NET, Node y Python, campos faltantes, eventos desconocidos, versiones incompatibles.
- Integración: simulador -> reglas -> TTS -> audio; fallo del proceso, reconexión y cancelación; salida de audio ausente.
- Rendimiento: medir recepción, espera en cola, generación, inicio de reproducción y duración; CPU, RAM, GPU, VRAM y FPS con/sin bot.
- Manuales: LIVE real con el propietario, prueba de voces y dispositivo de salida en TikTok LIVE Studio; interrupciones, cambios de ajustes, reinicio y recuperación.
- Seguridad: entradas malformadas, modelos inválidos, logs sin secretos, rutas y datos locales.

## Objetivos provisionales
- Generación de un comentario corto: TTS normal < 500 ms; TTS + RVC < 1 s, con modelo precargado. Medir p50/p95/p99 y distinguir síntesis de espera en cola. No garantizar estas cifras.
- Pérdida de FPS en modo gaming: objetivo < 5%, bajo escenario comparable y documentado.
- Prueba de resistencia final: mínimo 8 h como objetivo; 24 h si es viable.
- Cola acotada, respuesta de parada inmediata como objetivo, UI fluida y sin solapamiento accidental.
- Registrar el número de eventos recibidos, admitidos, leídos, descartados y motivos. No confundir eventos recibidos con todos los que genera TikTok.

## Escenarios mínimos de eventos
Lectura habilitada/deshabilitada; agradecimientos habilitados/deshabilitados; saludos habilitados/deshabilitados; racha de regalos; múltiples eventos simultáneos; repetición; reconexión; cola llena; texto largo; usuario bloqueado; cambio de voz; motor caído. Usar datos ficticios en fixtures y pruebas.

## Evidencia por fase
Registrar versión/commit, entorno, comandos, datos de entrada, resultados esperados/observados, métricas y estado PASS / FAIL / BLOCKED / NOT RUN. Guardar informes sanitizados en `docs/test-reports/`; no subir logs privados ni datos de espectadores. Las pruebas simuladas no sustituyen la prueba real de LIVE.
