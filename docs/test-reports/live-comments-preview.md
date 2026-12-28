# Lectura automática de comentarios · 0.4.0-preview

Validación local del 27 de diciembre de 2026 en Windows 11 x64. Base Git `0b588ae6` y cambios de esta vista previa en el espacio de trabajo.

La lectura usa Luma, el perfil original `qwen3.luma` de Qwen3-TTS VoiceDesign. Se reutilizó el entorno local verificado en el hotfix anterior. La ficha pública revisada de Anya Forger no documenta permisos de uso para el modelo derivado del doblaje latino. [Ficha consultada](https://voice-models.com/model/1qZgJqGC1A6) · [Preparación y licencia de Qwen](phase-03-voice-quality-hotfix.md)

## Reproducción de las pruebas

```powershell
.\scripts\build.ps1 -Configuration Debug
.\scripts\publish.ps1
.\scripts\test-voice.ps1 -Configuration Release
$env:ZAREK_VOICE_NO_NETWORK = '1'
.\tests\performance\bin\Release\net10.0-windows\Zarek.Live.Performance.exe artifacts/reports/live-comments-0.4.0 --comments
```

| Comprobación | Estado | Evidencia |
| --- | --- | --- |
| Compilación Debug y paquete Release, 0.4.0-preview | PASS | EXE, conector Node, trabajador Qwen y guía en `artifacts/builds/0.4.0-preview`. |
| Inicio del EXE distribuible | PASS | UI Automation detectó el panel WPF de la versión 0.4.0.0 con la lectura automática activada. |
| Regresiones de voz y conexión | PASS | 66 pruebas .NET, 14 Node, 11 Python y comprobación del contrato de voz. |
| Comentario del simulador a WASAPI | PASS | Luma leyó «¡Hola desde Lima!» sin selección de fila. La primera reproducción completa tardó 51,3 s desde la solicitud de simulación. Salida física Realtek. |
| Duplicados, regalos, pausa y desconexión | PASS | Una sola reproducción ante tres copias del comentario y un regalo. Tras pausar se recibió otro comentario sin audio y al desconectar se canceló el que se estaba preparando. |
| TikTok LIVE autorizado con esta compilación | NOT RUN | La prueba acústica empleó el simulador local. |

La ejecución guarda el WAV `comentario-luma.wav`, la captura WPF y el informe JSON bajo `artifacts/reports/live-comments-0.4.0`.
