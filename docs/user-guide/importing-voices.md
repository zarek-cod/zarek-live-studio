# Importar una voz

## Modelos RVC

Usa **Importar modelo RVC** para seleccionar un `.pth` o ZIP y registrar el permiso antes de instalar. Es posible adjuntar un índice FAISS clásico. [Guía de lectura e importación](live-comments.md)

Por consola, llama a `rvc_import.py` con el Python del entorno RVC. Pasa `--models` con el directorio `bundle` del entorno, `--manifest models/manifests/rvc-voices-v1.json`, `--model` con ruta absoluta al modelo, `--metadata` con un JSON como el siguiente y `--validation` con un WAV PCM mono de prueba. Pasa `--index` si viene separado y `--cuda` para validar también en CUDA. En el paquete local el programa está en `voice-engine/rvc_import.py`.

```json
{
  "name": "Nombre de la voz autorizada",
  "source": "Enlace o revisión exacta del material",
  "license": "Condiciones de uso",
  "authorization": "Referencia al permiso de síntesis y emisión",
  "authorized": true,
  "speaker": 0,
  "protect": 0.33
}
```

Puedes incluir `indexRate`, `checkpointSha256` e `indexSha256` para ajustar el índice o contrastar las huellas publicadas. Zarek guarda las huellas calculadas y la autorización en `bundle/imports/<id>/voice.json`. Tras importar desde consola, vuelve a abrir la aplicación, selecciona el modelo y pulsa **Usar en lectura automática**.

## Perfiles y modelos de la biblioteca

En **Biblioteca de voces** pulsa **Importar voz**. Selecciona un archivo compatible, revisa el resumen, prueba la voz con la base local instalada y confirma la importación. Conserva la licencia de la base y registra el autor y los permisos del perfil que importas.

Un perfil JSON v1 referencia una voz base existente y un efecto local. Un ZIP puede contener el mismo perfil como único archivo, llamado voice.json. El ejemplo crea una voz original a partir de Ald en español de México.

```json
{
  "version": 1,
  "name": "Locutor de la galaxia",
  "character": "Locutor de la galaxia",
  "franchise": "Mis voces",
  "category": "original",
  "author": "Mi nombre",
  "license": "Permiso del autor para uso local. Ald, ficha enlazada en la biblioteca",
  "description": "Voz sintética de prueba con efecto de radio",
  "baseVoiceId": "piper.ald",
  "effect": "radio",
  "exportAllowed": true
}
```

Los efectos son clean, cinematic, robot y radio. Se admiten las categorías custom, anime, videogames, animation, movies, narrators, original y other. Los identificadores de base incluyen piper.ald, piper.sharvard_f, piper.sharvard_m, kokoro.ef_dora, kokoro.em_alex y kokoro.em_santa. Pon exportAllowed en false cuando el permiso excluya exportación.

Para importar un par Piper, elige el archivo ONNX y deja junto a él la configuración con el mismo nombre más .json. Deben coincidir byte por byte con un par Piper fijado en el repositorio. Los formatos PTH, INDEX, safetensors y grafos ONNX ajenos a los pares fijados permanecen bloqueados en la aplicación.

**Desinstalar** quita el perfil importado. Los pesos compartidos siguen disponibles para otras voces de Piper. El almacenamiento predeterminado es %LOCALAPPDATA%\Zarek\LiveStudio\models. La carpeta de perfiles y los pesos naturales tienen propósitos distintos. [Seguridad de modelos](../security/model-security.md)
