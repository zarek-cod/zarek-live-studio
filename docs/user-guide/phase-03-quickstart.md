# Guía rápida — Fase 03

En Windows 11 x64 instala .NET Desktop Runtime 10, Node.js 26 x64 y Python 3.12 x64. En la raíz del repositorio o dentro de la carpeta completa de la vista previa, ejecuta .\scripts\prepare-voice.ps1 para preparar los motores naturales y las voces originales que los reutilizan. La generación funciona con los archivos locales.

```powershell
& .\artifacts\builds\0.3.0-preview\Zarek.Live.Desktop.exe
```

Desde la carpeta publicada, abre .\Zarek.Live.Desktop.exe. En **Biblioteca de voces**, explora el catálogo y elige una voz funcional de **Originales** o del panel de voces naturales. Escribe tu texto y pulsa **Generar y reproducir**. El catálogo de anime muestra el resultado de la investigación y el estado de los permisos de cada candidato.

Para leer un comentario manualmente, genera uno en **Simulación local** o selecciona uno de una conexión LIVE autorizada. Usa el botón de lectura en la fila seleccionada. El texto de un espectador se trata como texto de síntesis.

Desde el repositorio puedes compilar y publicar una copia local con estos comandos.

```powershell
dotnet restore Zarek.Live.slnx --locked-mode
.\scripts\build.ps1 -Configuration Debug
.\scripts\publish.ps1
.\scripts\test-voice.ps1 -Configuration Release
.\scripts\benchmark-character-voices.ps1
```

Consulta la [biblioteca de voces](anime-voice-library.md), la [guía de importación](importing-voices.md) y la [configuración de audio](voice-configuration.md).

## Kokoro FP32 con CUDA opcional

Con un controlador NVIDIA compatible, puedes preparar un entorno CUDA aparte. El script reutiliza los modelos base verificados que ya estén disponibles y añade el modelo FP32. La ruta de voz CPU sigue disponible en el arranque normal.

```powershell
.\scripts\prepare-voice-cuda.ps1
$env:ZAREK_VOICE_HOME = Join-Path $env:LOCALAPPDATA 'Zarek/LiveStudio/voice-cuda'
$env:ZAREK_VOICE_CUDA = '1'
& .\artifacts\builds\0.3.0-preview\Zarek.Live.Desktop.exe
```

Elige una voz Kokoro instalada. El modo GPU aparece si la comprobación del trabajador ejecuta operaciones CUDA en FP32. Piper funciona en CPU. Para volver al entorno habitual, abre Zarek desde una sesión de PowerShell sin esas dos variables. [Entorno y mediciones](../test-reports/phase-03-voice-benchmarks.md)
