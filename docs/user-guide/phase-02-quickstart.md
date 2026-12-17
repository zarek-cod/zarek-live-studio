# Guía rápida — Fase 02

Esta vista previa añade voces locales a la misma aplicación Windows. La pestaña **En directo** mantiene el conector y el simulador de TikTok. La pestaña **Biblioteca de voces** genera audio de prueba y permite elegir la salida de Windows.

## Preparar el motor

Instala [Python 3.12 x64 con el lanzador py](https://www.python.org/downloads/windows/), [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) y [Node 26 LTS x64](https://nodejs.org/en/download). Node se usa cuando conectas TikTok o su simulador. Desde la raíz del repositorio o la carpeta completa de la vista previa:

```powershell
.\scripts\prepare-voice.ps1
```

Se descargan dependencias fijadas y modelos con tamaños y SHA-256 en el manifiesto. El entorno virtual y los modelos se guardan en `%LOCALAPPDATA%\Zarek\LiveStudio\voice`. Repetir el comando reutiliza los modelos que ya coinciden. Puedes preparar solo Kokoro con `-KokoroOnly`, y añadir el modelo FP32 con `-HighQuality`. Después de preparar la instalación, la generación local funciona sin conexión a Internet.

Al abrir la carpeta del artefacto, ejecuta `.\Zarek.Live.Desktop.exe`. Desde la raíz del repositorio, ejecuta:

```powershell
& .\artifacts\builds\0.2.1-preview\Zarek.Live.Desktop.exe
```

## Escuchar y exportar

1. Abre **Biblioteca de voces** y elige **Kokoro ONNX** o **Piper**.
2. Selecciona una voz del catálogo, escribe texto en español y pulsa **Generar y reproducir**.
3. Ajusta volumen, velocidad, tono y salida desde **Configuración de audio**. Pulsa **Detener** o Esc para cancelar. **Repetir audio** reproduce el último resultado y **Exportar WAV** lo guarda en una ubicación que elijas.
4. Para comprobar el recorrido desde un evento, abre **En directo**, conecta **Simulación local**, genera un **Comentario**, selecciona esa fila y pulsa **Leer comentario de prueba**.

El [manual de configuración](voice-configuration.md) explica las voces, los modos y la salida de audio.

## Compilar desde el código fuente

```powershell
.\scripts\prepare.ps1
.\scripts\prepare-voice.ps1
.\scripts\build.ps1 -Configuration Debug
.\scripts\build.ps1 -Configuration Release
.\scripts\test-voice.ps1 -Configuration Release
.\scripts\benchmark-voice.ps1
.\scripts\publish.ps1
```

En VS Code, usa la configuración WPF con F5 después de preparar las dependencias. Las vistas previas 0.1.0 y 0.2.0 están disponibles en sus carpetas respectivas. La [guía de Fase 01](phase-01-quickstart.md) documenta el conector.

## Diagnosticar la conexión

En **En directo → Diagnóstico**, **Comprobar conexión** inicia un proceso Node aislado para verificar IPC. En modo real también hace una solicitud HTTPS breve al sitio público. Para comprobar una sala concreta, usa **Conectar** con un LIVE autorizado.

**Ver detalles del error** muestra la etapa y el identificador. **Copiar diagnóstico** copia los campos de soporte y **Abrir carpeta de registros** abre `%LOCALAPPDATA%\Zarek\LiveStudio`. El historial está en `connector.log` con rotación a `connector.log.1`. Si TikTok no habilita la sesión anónima, el panel lo indica en **Preparación de la conexión**. [Informe del hotfix](../test-reports/phase-02-connection-hotfix.md)
