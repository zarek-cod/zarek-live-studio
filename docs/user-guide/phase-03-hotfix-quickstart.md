# Guía rápida — Hotfix 0.3.1

En Windows 11 x64 instala .NET Desktop Runtime 10, Node 26 y Python 3.12 x64. Si ya preparaste Kokoro y Piper en la Fase 03, el hotfix usa el entorno local existente. Si es la primera instalación, ejecuta `scripts/prepare-voice.ps1`.

Desde el repositorio, abre la vista previa con PowerShell.

```powershell
& .\artifacts\builds\0.3.1-preview\Zarek.Live.Desktop.exe
```

En la carpeta publicada puedes abrir directamente `Zarek.Live.Desktop.exe`. En **Biblioteca de voces**, selecciona una voz de **Voces instaladas**, escribe el texto y pulsa **Generar y reproducir**. Una ficha de **Investigación** explica por qué su modelo no está disponible. El resultado de audio pertenece a la voz seleccionada y su modelo activo.

Las instrucciones de preparación y la atribución de los modelos opcionales están en el [informe del hotfix](https://github.com/zarek-cod/zarek-live-studio/blob/phase/03-anime-voice-library/docs/test-reports/phase-03-voice-quality-hotfix.md). Las voces originales de Qwen y la voz de prueba de RVC se identifican por el motor que generó el audio.

## Preparar o importar Qwen VoiceDesign

Con una GPU NVIDIA compatible con BF16, ejecuta `.\scripts\prepare-voice-qwen.ps1`. La preparación verifica las ruedas y el paquete oficial completo y sintetiza un texto local antes de habilitar cada perfil. Si ya tienes la copia oficial, agrega `-LocalPackage <carpeta>`. Desde la biblioteca también puedes elegir el archivo principal `model.safetensors` de esa carpeta. La aplicación verifica sus huellas y prepara el perfil de prueba Luma. La síntesis de prueba puede tardar más que los motores ligeros.

El script utiliza `%LOCALAPPDATA%\Zarek\LiveStudio\voice-qwen` de forma predeterminada. Para reutilizar un entorno de prueba en otra carpeta, ejecuta `.\scripts\register-neural-voice-homes.ps1 -QwenHome <carpeta>` y abre Zarek otra vez. Se pueden indicar también los modelos RVC preparados con `-RvcHome`.

## Preparar y probar RVC con Saisho Utane

En la biblioteca, genera un texto breve con Dora o Ald y expórtalo como `base.wav` en la carpeta actual. RVC admite WAV PCM de 16 bits, en mono, de hasta 60 segundos. Desde la raíz del repositorio o la carpeta publicada, ejecuta lo siguiente.

```powershell
.\scripts\prepare-voice-rvc.ps1 -ValidationWav .\base.wav
```

El script descarga y verifica los archivos fijados de Saisho, ContentVec y RMVPE. Reutiliza el entorno de Qwen cuando existe, o prepara uno independiente en el directorio de RVC. La voz se habilita después de convertir el WAV de prueba. El script indica la carpeta con el resultado de la conversión. Abre Zarek de nuevo y elige **Saisho Utane**. El texto se sintetiza con voz base y luego se convierte en el trabajador RVC, sin conexión.

El entorno predeterminado usa `%LOCALAPPDATA%\Zarek\LiveStudio\voice-rvc`. Si usas directorios alternativos, agrega `-RvcHome <directorio>` y, si aplica, `-QwenHome <directorio>`. Registra estos directorios con `register-neural-voice-homes.ps1` antes de abrir la biblioteca. Con `-LocalModel <archivo.pth>` puedes importar el archivo original de Saisho cuya huella coincida con la revisión fijada. `-WithIndex` habilita la búsqueda FAISS opcional para la prueba. `-Mode gpu` comprueba que la conversión se pueda ejecutar en CUDA.

Incluye el crédito requerido al publicar audio de esta voz: «Voice model created by Saisho Utane», CC BY 4.0. Zarek convierte los pesos a SafeTensors para su ejecución local. [Modelo y licencia de Saisho Utane](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC)
