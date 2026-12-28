# Importar un modelo RVC y leer comentarios

1. Abre `Zarek.Live.Desktop.exe` y entra en **Biblioteca de voces → Importar modelo RVC**. Elige el `.pth` de inferencia o su ZIP. Si el índice viene aparte, selecciona el `.index` correspondiente.
2. Completa el nombre, el enlace o revisión de origen, la licencia y la referencia a la autorización para sintetizar y emitir esa voz. Marca la autorización. Activa **Validar también en CUDA** si quieres comprobar la GPU. Pulsa **Verificar e instalar**.
3. Selecciona la voz instalada. Ajusta volumen, velocidad, voz base y salida de audio. Pulsa **Usar en lectura automática** y espera **Modelo listo para conectar**.
4. En **Conexión**, elige **TikTok LIVE**, escribe el usuario o la URL del directo autorizado y pulsa **Conectar**. La lista y el contador muestran la recepción incluso si la lectura está pausada o si el modelo falla.

Desmarca **Leer comentarios con RVC** o pulsa **Esc** para pausar y vaciar la cola. El panel identifica el modelo y muestra si el comentario viene del LIVE o del simulador.

## Preparar el motor

Si Zarek indica que falta el entorno, ejecuta lo siguiente desde la carpeta del repositorio o del EXE y vuelve a abrirlo.

```powershell
.\scripts\prepare-voice.ps1
.\scripts\prepare-voice-rvc.ps1 -RuntimeOnly
```

El importador admite pesos RVC V1 y V2 de inferencia guardados en formato PyTorch ZIP. Detecta 32, 40 y 48 kHz, F0 y la configuración del hablante. Los índices compatibles son FAISS IndexFlatL2 e IndexIVFFlat clásicos. El ZIP debe contener un solo `.pth`. Si incluye índice entrenado e índice con datos, elige el que tenga el prefijo `added_` o selecciónalo explícitamente. El `config.json` opcional debe coincidir con los parámetros detectados. [Importador por línea de comandos](importing-voices.md#modelos-rvc)

Goku requiere el paquete autorizado de su interpretación adulta latinoamericana. Indica al importador la procedencia y dónde se puede comprobar el permiso. Una etiqueta de licencia o el nombre del archivo por sí solos carecen de esa información.
