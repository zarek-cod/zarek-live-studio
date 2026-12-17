# Biblioteca de voces

Carpetas de organización provisional para el desarrollo. Aquí no se incluyen modelos ni muestras de voz. En producción, almacenar los modelos en la ubicación local privada definida por la aplicación.

- `natural/`: modelos TTS naturales.
- `characters/`: modelos de personajes autorizados.
- `custom/`: voces importadas por el usuario.
- `manifests/`: metadatos de modelos, sin pesos binarios ni datos privados.

Cada modelo debe contar con procedencia, versión, formato, hash, licencia/permisos, idioma, motor y parámetros recomendados. Verificar antes de cargar y no redistribuir sin derechos.
