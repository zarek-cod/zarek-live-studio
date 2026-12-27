# Goku adulto y TikTok LIVE · 0.4.1-preview

Revisión del 27 de diciembre de 2026. La vista previa queda pendiente del modelo, la prueba en un directo y la aprobación auditiva.

## Modelo y permiso

El elenco del doblaje latinoamericano acredita a Mario Castañeda como Son Goku. Las fichas localizadas que indican esta interpretación carecen de documentación verificable para sintetizarla y emitir el resultado en directo. [Elenco de Toei Animation](https://toei-animation-usa.com/press-releases/pressrelease-11-5-26.pdf#page=2)

| Candidato | Resultado |
| --- | --- |
| [Goku Español Latino, RVC v2, 500 épocas](https://voice-models.com/model/99V) | La ficha de Ezarot identifica al intérprete y ofrece muestras y pesos enlazados. No incluye autorización para el uso del doblaje ni para emitir voz sintética. |
| [Goku Latam, RVC v2, 1.000 épocas](https://voice-models.com/model/1l7eUnC0NRy) | La revisión [943fc8e de `lolo2/Goku`](https://huggingface.co/lolo2/Goku/tree/943fc8ef6fa7963cd8c1ddd9aa9be5c49caf9753) contiene el ZIP sin ficha de entrenamiento ni licencia. |
| [Darkame/Goku-Mario-Castaneda](https://huggingface.co/Darkame/Goku-Mario-Castaneda/tree/2ab00bd08abc7153032a38cc41aab434cfcbcaf0) | Dos archivos ZIP. La ficha de la revisión 2ab00bd declara MIT como única información. La autorización del intérprete y del material de origen queda sin acreditar. |
| [Goku, reempaquetado de Weights.gg](https://huggingface.co/Vald0Mer0/valdillo/tree/e5a7a2b7aeca4c343ae26a40faa0369ba5e25457) | El repositorio muestra un ZIP de la comunidad, sin ficha con la procedencia del entrenamiento o permiso aplicable. |
| [Son Goku, Jim Carrey y Grinch, RVC v2](https://v2.voice-models.com/model/aaa) | La ficha mezcla distintos papeles de Castañeda. La documentación no acredita derechos de uso de la interpretación de Goku. |

Las búsquedas en GitHub, ModelScope, el [buscador de Applio](https://applio.org/search/) y la [documentación comunitaria de RVC](https://docs.aihub.gg/rvc/local/applio/) no aportaron otro modelo autorizado del doblaje solicitado. Applio admite RVC v2. Qwen3-TTS Base y GPT-SoVITS necesitarían material de referencia con permiso para este uso, o un modelo de esta identidad con permiso verificable. Las licencias de los motores no cubren la voz de destino. [Applio](https://docs.applio.org/reference/architecture/) · [Qwen3-TTS](https://github.com/QwenLM/Qwen3-TTS) · [GPT-SoVITS](https://github.com/RVC-Boss/GPT-SoVITS)

**Recurso necesario**. Un modelo preentrenado de Goku adulto en español latino, con archivo o enlace del proveedor, revisión, SHA-256 y autorización documentada de quienes controlan la interpretación y los materiales utilizados. La autorización debe permitir sintetizar frases nuevas y emitirlas en TikTok LIVE, incluido uso monetizado si corresponde. Para RVC v2 también se necesita la configuración del modelo y, si usa recuperación de características, su índice correspondiente.

## Conexión

- **tiklive/core 0.7.0**, MIT, se fijó con integridad en el lockfile y usa la versión existente de Effect. El error HTTP 200 sin sesión anónima se reproduce con una prueba local de transporte. TikTok responde pero no entrega la sesión necesaria para abrir el chat. El conector informa el fallo y detiene nuevas solicitudes de ese intento. La versión 0.7.0 sigue dependiendo de que TikTok permita el acceso. [Paquete 0.7.0](https://www.npmjs.com/package/tiklive/v/0.7.0) · [Reporte de acceso 403 en 0.7.0](https://github.com/talkaboutdesign/tiklive/issues/54)
- **TikTok-Live-Connector 2.6.0** (AGPL-3.0-only) y **TikTokLive 7.0.1** (AGPL modificada según PyPI) admiten chat, pero la configuración predeterminada delega parte de la conexión a Euler Stream. No se incorporaron como dependencias locales. [Node](https://www.npmjs.com/package/tiktok-live-connector) · [Python](https://pypi.org/project/TikTokLive/7.0.1/)
- **TikFinity** documenta una API local que requiere su app y una cuenta. La documentación revisada no acredita que el consumidor pueda verificar la sala o distinguir una prueba del proveedor de un evento real. **Streamlabs Desktop** ofrece chat integrado con acceso aprobado para la cuenta, sin un contrato público de salida de chat TikTok para Zarek en la documentación revisada. La API Display de TikTok documenta el acceso a publicaciones de vídeo. [TikFinity](https://tikfinity.zerody.one/tiktok/obsoverlays) · [Streamlabs](https://streamlabs.com/platforms/tiktok) · [TikTok Display API](https://developers.tiktok.com/docs/en/tiktok-api-v2-video-list)

En la comprobación con la cuenta autorizada, tanto 0.6.0 como 0.7.0 devolvieron fuera de directo (`roomOffline`, HTTP 200). No se abrió el chat y el contador de comentarios quedó en cero. El resultado de 0.7.0 consta en `artifacts/reports/goku-live-0.4.1/conexion-autorizada.json`.

## Validación

Equipo Windows 11 x64, Node 26.13.0 y SDK .NET 10.0.405. GPU detectada como NVIDIA GeForce RTX 5060 Laptop, controlador 616.56 y 8151 MiB de VRAM.

| Comprobación | Estado | Resultado |
| --- | --- | --- |
| Compilación Debug y paquete Release | PASS | Cero errores y advertencias del compilador. El EXE Release corresponde al commit `ace297d` e incluye la versión 0.2.2-preview del conector. |
| Bloqueo de voz en WPF | PASS | `--comments-gate` verificó el aviso de voz pendiente en modo LIVE. El simulador procesó un comentario con la lectura pausada y sin salida de audio. Resultado en `artifacts/reports/goku-live-0.4.1/bloqueo-lectura.json`. |
| Contrato del conector | PASS | 14 pruebas Node. Incluyen HTTP 200 sin sesión, un solo intento HTTP antes de respetar `Retry-After` y normalización mediante transporte local de prueba. |
| Regresiones del proyecto en Release | PASS | `scripts/test-voice.ps1 -Configuration Release` pasó 66 pruebas .NET, 14 Node, 11 Python y el contrato IPC de voz. |
| Comentarios en un LIVE autorizado | BLOCKED | El canal consultado estaba fuera de directo. |
| Diez WAV, reproducción con Goku, precarga y rendimiento CUDA | BLOCKED | Falta un modelo autorizado. La latencia de 2 s, la VRAM en inferencia y el impacto durante juego quedan sin medir. |
| Aprobación auditiva | NOT RUN | Pendiente de generar muestras con el modelo aprobado para la prueba. |

Compila con `scripts/build.ps1 -Configuration Debug` y `scripts/publish.ps1`. El EXE se publica localmente en `artifacts/builds/0.4.1-preview/`. Ejecuta `node tests/manual/probe-live.mjs @usuario_autorizado` mientras alguien envía un comentario nuevo. El comando sólo devuelve éxito al recibir un comentario de la sesión real.
