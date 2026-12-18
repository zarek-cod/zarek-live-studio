# Importar una voz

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
