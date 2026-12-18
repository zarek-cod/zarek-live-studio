# Informe del hotfix de conexión 0.2.1-preview

Validación del 17 de diciembre de 2026 durante la Fase 02. Windows x64, compilación 26300, .NET SDK 10.0.405, Node v26.13.0 x64, npm 11.20.0 y Python 3.12.10 en el entorno de voz existente. Punto de partida `bcab57e` en `phase/02-local-voice-engine`.

## Causa y alcance

TikTok confirmó que la sala pública autorizada estaba en directo. La siguiente solicitud de `tiklive/core` a `https://www.tiktok.com/` respondió HTTP 200 con HTML sin emitir `ttwid`, la cookie anónima requerida por `tiklive` para preparar su conexión. La implementación fijada lanzó `TikTokRequestError` antes de crear el WebSocket. La causa observada fue la ausencia de esa cookie. Queda por determinar por qué TikTok la omitió en esas respuestas y en qué otras salas o redes ocurre. [TikTokWeb en 0.6.0](https://github.com/talkaboutdesign/tiklive/blob/v0.6.0/packages/core/src/TikTokWeb.ts) · [LiveConnection en 0.6.0](https://github.com/talkaboutdesign/tiklive/blob/v0.6.0/packages/core/src/LiveConnection.ts)

El adaptador anterior reducía la excepción a `provider`. El lector de stderr reemplazaba el diagnóstico del proceso con `connector_reported_diagnostic`. Dado ese código, el controlador terminaba sin reintentar. La reproducción directa confirma que WPF y el motor de voz pueden estar ausentes y aun así aparece el fallo. La nueva versión identifica la respuesta como incompatible y finaliza ese intento. **La recepción de eventos de un LIVE real sigue bloqueada en la ruta comprobada.**

## Reproducción y comparación

| Prueba | Resultado observado |
|---|---|
| Artefactos 0.1.0-preview y 0.2.0-preview | PASS. Las dos carpetas `connector/` tuvieron 9.489 archivos con las mismas rutas relativas y el mismo SHA-256 por archivo. Huella de las dos listas ordenadas `7a0bdb7ed5a5e4b69208b656a77b33ad221bfd75021cb090ed965d6cc9e9338f`. Ambos cargaron tiklive 0.6.0, Effect 4.2.1 y Ajv 8.20.0 con `C:\Program Files\nodejs\node.exe` v26.13.0 x64. El código versionado del conector y el controlador era idéntico entre `v0.1.0` y `bcab57e`. |
| Ejecución comparativa sin red | PASS. Ambos conectores publicados completaron el mismo recorrido con una sala y un socket locales, y convirtieron el fallo inyectado de apertura en `provider`. La biblioteca original por separado devolvió `SocketOpenFailed` en ese caso. |
| Red del equipo | PASS. DNS de `www.tiktok.com` resolvió nueve direcciones. Node completó la negociación HTTPS y recibió HTTP 200 en una solicitud HEAD al sitio público. El proxy WinHTTP estaba en modo directo. Variables de proxy, opciones Node y certificados personalizados estaban ausentes. Estas verificaciones corresponden al sitio web público. |
| `tiklive/core` original de 0.1.0-preview con el LIVE autorizado | **BLOCKED**. Node puro, reconexión desactivada. La respuesta de sala fue HTTP 200, estado LIVE 2 en 676 ms. La preparación devolvió HTTP 200 en 414 ms y el error tipado a los 1.120 ms acumulados. Cero WebSockets y cero eventos. |
| Conector publicado de 0.2.0-preview con el mismo LIVE | **BLOCKED**. Confirmó `open` por IPC en 185 ms. A los 1.479 ms envió el error genérico `provider`. Cero eventos, `stop` confirmado y salida 0 a los 1.498 ms. |
| Conector publicado de 0.2.1-preview con el mismo LIVE | **BLOCKED**. `open` confirmado en 173 ms. Etapas `validateUser`, `resolveProfile`, `checkLive`, `resolveRoom`, `prepareConnection`. A los 2.162 ms, `incompatible`, `retryable=false`, `TikTokRequestError`, causa `sessionUnavailable`, HTTP 200, duración de la operación 1.619 ms. Diagnóstico `09caa9d8-1dc0-48bc-87e3-4cde4796d195`. Cero eventos, `stop` confirmado y salida 0 a los 2.178 ms. |
| Ventanas históricas | PASS en 0.2.0-preview para voz local y cierre del hijo Python. NOT RUN en WPF 0.1.0-preview porque su lector podía mover las preferencias v2 del usuario al detectarlas como incompatibles. Su conector publicado sí se ejecutó. |

Los tres intentos públicos se hicieron por separado sobre la misma sala, con autorización del propietario, sin reconexión automática ni guardar el identificador de la sala, contenido de los eventos o encabezados de respuesta. El éxito histórico de 0.1.0 con eventos reales consta como evidencia del propietario. [Informe de 0.1.0](phase-01-report.md)

## Biblioteca y alternativas

`tiklive` 0.6.0, MIT, corresponde a `a290dd420c71f36e0af9ac2394cb893436ec9daa`. Sigue siendo la versión estable más reciente revisada. El nightly del 13 de octubre es anterior al estable del 30 de octubre. Desde el tag hasta `1aeed4cbd8219e86bbfafd68e28b5c21d99472c0`, GitHub muestra dos cambios de automatización de CI y publicación. Sin cambios en resolución de salas, preparación de sesión, WebSocket ni protocolo. La incidencia abierta #48 pide personalización y las incidencias revisadas no aportaron una corrección para este fallo. Se verificó el código distribuido y su uso del WebSocket global, compatible con el Node 26 instalado. Dependencias externas de producción y de voz conservan su versión. [Releases](https://github.com/talkaboutdesign/tiklive/releases) · [Comparación con main](https://github.com/talkaboutdesign/tiklive/compare/v0.6.0...main) · [Incidencias](https://github.com/talkaboutdesign/tiklive/issues)

| Alternativa | Evaluación |
|---|---|
| TikTok-Live-Connector 2.6.0 (`a35b2a3`), AGPL-3.0 | Compatible en principio con el proceso Node, con firma externa Euler y acceso sujeto a cuotas. Las incidencias incluyen fallos recientes de conexión y disponibilidad de eventos. [Versión](https://github.com/zerodytrash/TikTok-Live-Connector/releases/tag/v2.6.0) |
| TikTokLive (`4158e6a`), AGPL-3.0 con condiciones adicionales declaradas en PyPI | Requiere otro proceso Python y firma Euler. Los reintentos y el consumo de cuota requieren supervisión. [Ficha de PyPI](https://pypi.org/project/TikTokLive/) |
| TikTokLiveSharp (`edbcb27`), MIT según `LICENSE.md` | Integración C# posible. Depende de firma y registra incidencias relacionadas. Sin validación en .NET 10 ni cuota verificable para esta entrega. [Repositorio e incidencias](https://github.com/frankvHoof93/TikTokLiveSharp/issues) |
| Tokio Connector 0.2.3 (`3c0269d`), MIT | Integración directa con Node. Usa Euler por defecto y documenta límites anónimos y de cuenta. [Repositorio](https://github.com/tokio-app/connector) |

El acceso comunitario anunciado por Euler tiene cuotas de uso, entre ellas 1.500 solicitudes diarias, 100 salas diarias y 25 simultáneas. La disponibilidad anónima y sus límites dependen de la integración. Las cuotas se revisaron en las fuentes y no se ensayaron con una cuenta. Ningún candidato acredita una recuperación legítima del bloqueo reproducido. Se conserva una sola implementación del conector. [Planes de Euler](https://www.eulerstream.com/pricing) · [ADR de selección con revisiones](../decisions/0001-tiktok-connector-selection.md)

## Cambios de arquitectura y archivos

- `services/tiktok-connector/src/{index,protocol,real,diagnostics,failures}.ts` conserva `Exit.cause` de Effect y examina razones `Fail` y `Die`, errores anidados y señales HTTP y WebSocket disponibles. Distingue sesión ausente, cuenta no visible, cuenta fuera de LIVE, restricciones, DNS, TLS, red, timeout, WebSocket, HTTP, servicio temporal, cuotas, respuesta incompatible, dependencia, fallo interno y causa desconocida. Un socket sin causa comprobable queda como fallo WebSocket. [Modelo de causas de Effect](https://effect.website/docs/v4/data-types/cause)
- `contracts/ipc-v1.schema.json` añade progreso y diagnóstico tipado al mismo protocolo. Las etapas son validación, perfil, estado LIVE, sala, preparación, negociación WebSocket, recepción del primer mensaje, normalización y conexión establecida. Stdout mantiene el protocolo y stderr emite registros JSON separados.
- `src/Zarek.Live.Infrastructure/{WireProtocol,NodeConnector,SettingsStore}.cs` valida los campos de soporte y registra solamente fecha, versiones, etapa, tipo y causa permitidos, código, duración, intento e identificador. Incluye códigos HTTP y WebSocket y `Retry-After` cuando se conocen. Las rutas, mensajes originales, cabeceras, credenciales, cookies, respuestas completas y datos de espectadores quedan fuera del registro.
- `src/Zarek.Live.Core/{ConnectionController,Connector,LiveEvent}.cs` limita la reconexión a causas transitorias comprobadas. Aplica espera exponencial con jitter y `Retry-After` cuando procede, cancela los reintentos al detener, evita sesiones simultáneas y libera Node. Los rechazos HTTP conocidos detienen el cambio automático de servidor del proveedor, para que el controlador decida si reintentar y cuándo. Detiene acceso denegado, restricciones, límites de solicitudes, cuenta inválida, sesión incompatible o WebSocket ambiguo.
- `src/Zarek.Live.Desktop` presenta etapa y motivo, versiones, estado e intentos. Añade **Comprobar conexión**, **Ver detalles del error**, **Copiar diagnóstico** y **Abrir carpeta de registros**. La comprobación inicia un Node aislado por IPC y en modo real agrega una solicitud HEAD al sitio público sin cookies ni redirecciones. La conexión de sala sigue siendo una acción explícita.
- `Directory.Build.props`, manifiesto Node y `scripts/publish.ps1` fijan `0.2.1-preview`. El cambio incluye las pruebas de regresión, `CHANGELOG.md` y la guía rápida.

## Pruebas y artefacto

| Comprobación | Resultado observado |
|---|---|
| Restauración y compilaciones | PASS. Restauración .NET en modo bloqueado y dependencias npm fijadas. Debug y Release con cero errores y avisos. Publicación Windows x64 dejó intactas las dos carpetas previas. |
| Suite automatizada | PASS. 72 comprobaciones, 62 existentes y 10 nuevas. MSTest aprobó 50, incluidas cinco nuevas. Node aprobó 14, incluidas cinco nuevas. Python aprobó 7 y el contrato de voz verificó IPC, rechazo de versión, WAV y cierre. |
| Contrato, reconexión y redacción | PASS. Causas anidadas de Effect, DNS, timeout, TLS, WebSocket, HTTP 429 y 503, acceso restringido, `Retry-After`, cancelación, fallos terminales, evidencia HTTP 200 sin sesión y cierre de Node. El 503 simulado en la negociación del WebSocket conserva la espera sin abrir otro socket. El contenido privado ficticio se excluyó de los registros. |
| Simulación y voz local | PASS. Eventos etiquetados como simulados, flujo WPF con comentario leído, parada en 15,3 ms, reproducción posterior y cierre de Node. La suite aprobó seis voces, Kokoro ONNX, Piper, dispositivos, WAV, velocidad, volumen, tono y recuperación del trabajador. |
| EXE 0.2.1-preview | PASS. UI Automation comprobó los controles y el resultado de **Comprobar conexión** desde el EXE publicado. El smoke de voz con `ZAREK_VOICE_NO_NETWORK=1` generó y reprodujo 5,37 s de audio, cerró la ventana y confirmó el cierre del hijo Python. |
| TikTok LIVE real | **BLOCKED** para recibir eventos. PASS para identificar el punto de fallo y cerrar el conector publicado, con cero reconexiones ante una respuesta incompatible. |

Desde la raíz del repositorio, con los runtimes y modelos instalados según la [guía rápida](../user-guide/phase-02-quickstart.md):

```powershell
dotnet restore Zarek.Live.slnx --locked-mode
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File scripts/build.ps1 -Configuration Debug
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File scripts/publish.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File scripts/test-voice.ps1 -Configuration Release
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File tests/manual/verify-voice-preview.ps1 -Executable artifacts/builds/0.2.1-preview/Zarek.Live.Desktop.exe
& .\artifacts\builds\0.2.1-preview\Zarek.Live.Desktop.exe
```

En el panel **Diagnóstico** puedes comprobar Node e IPC sin abrir una sala. Para repetir la validación de sala, conecta una sola vez con un LIVE público autorizado y comprueba la etapa, el número de intentos y el motivo. La copia del diagnóstico se puede cotejar con `%LOCALAPPDATA%\Zarek\LiveStudio\connector.log`, con rotación a `connector.log.1`.

Queda pendiente confirmar la recepción de eventos con una ruta de sesión pública compatible y comprobar la recuperación sobre un LIVE real. Trabajo de revisión en el [PR #2 en borrador](https://github.com/zarek-cod/zarek-live-studio/pull/2).

## Evidencia aportada después del hotfix

El 18 de diciembre el propietario comunicó una captura de una sesión real con 60 eventos recibidos y 60 procesados, sin descartes durante 1 minuto y 22 segundos. La captura es evidencia del propietario y corresponde a esa sesión. TikTok puede seguir omitiendo la sesión anónima en otros intentos. El PR #2 continúa en revisión a la espera de aceptación manual de la fase.
