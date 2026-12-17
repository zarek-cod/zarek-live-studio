# IPC de voz v1

Una solicitud o respuesta JSON UTF-8 por línea en stdin/stdout, hasta 65.536 bytes con salto de línea. Cada solicitud tiene `v`, `id` UUID hexadecimal de 32 caracteres, `op` y `args`. La respuesta devuelve el mismo ID y `ok` con `result` o `error`. Ante una línea inválida sin ID confiable se responde con ID nulo. Los mensajes de diagnóstico usan stderr.

`initialize`, `getCapabilities`, `listEngines`, `listVoices`, `loadVoice`, `unloadVoice`, `synthesize`, `cancel`, `health`, `getMetrics` y `shutdown` están descritos por el [esquema](voice-ipc-v1.schema.json). El audio usa WAV PCM mono de 16 bits. C# crea un directorio aleatorio bajo el almacenamiento local de voz. El trabajador solo recibe ese directorio al iniciar y usa el ID para generar `<id>.wav`. El resultado incluye bytes, duración y métricas. C# valida tamaño, formato y tipo de archivo local, y retira los temporales. Los dispositivos de Windows se enumeran en .NET.

Se admite una síntesis activa en Python. Una cola .NET de ocho posiciones arbitra la generación y la reproducción. `cancel` identifica el ID activo, y la aplicación reemplaza el proceso si no finaliza dentro del plazo de gracia. Durante la síntesis, la latencia hasta el primer bloque interno de Kokoro se registra como `firstChunkMs`. La reproducción recibe el WAV completo después de generarlo.
