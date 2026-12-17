# Guía rápida — Fase 01

## Abrir la vista previa

En Windows 11 x64 instala el [runtime de escritorio .NET 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) y [Node.js 26 LTS x64](https://nodejs.org/en/download). Abre una terminal nueva y comprueba `dotnet --list-runtimes` y `node --version`. La vista previa se comprobó con Windows Desktop Runtime 10.0.16 y Node 26.13.0. Conserva la carpeta `connector` que acompaña al ejecutable.

Desde la raíz del repositorio:

```powershell
& .\artifacts\builds\0.1.0-preview\Zarek.Live.Desktop.exe
```

O abre `Zarek.Live.Desktop.exe` desde el Explorador. La aplicación y sus dependencias de esta fase pueden ejecutar el simulador sin Internet una vez instaladas.

## Simular eventos

1. Selecciona **Simulación local** y pulsa **Conectar**. El usuario es opcional en este modo.
2. Elige **Lote de eventos**, **10** y semilla **42**. Pulsa **Generar escenario**. Deben aparecer filas con origen **Simulado** y actualizarse los contadores.
3. Selecciona **Eventos duplicados**. Solo se admite un comentario del escenario y diagnóstico registra dos duplicados. **Racha acumulativa** aumenta regalos en tres unidades al finalizar. Los avances de la racha no suman al total.
4. Ejecuta **Payloads inválidos** y luego **Comentario largo**. Diagnóstico registra tres entradas inválidas. El siguiente comentario válido se muestra truncado.
5. Activa **Reconexión automática**, elige **Pérdida y reconexión** y verifica la transición a **Reconectando** seguida de **Conectado**. Usa **Cancelar** durante la espera para detener los reintentos. **Cierre inesperado** termina el proceso Node y permite observar la recuperación.
6. Prueba **Ráfagas** con **10.000** eventos. Puedes cambiar la categoría, buscar por texto o usuario, limpiar la tabla o desactivar el desplazamiento. La cola visual puede descartar filas bajo carga y los contadores de sesión siguen recibiendo los eventos aceptados.

Una semilla y secuencia de escenarios iguales en una sesión nueva producen las mismas muestras y fechas de evento. Los estados del programa tienen la hora local real. Las categorías de entrada representan eventos observados de entrada.

## Validar con tu LIVE real

1. Inicia un LIVE público propio o que tengas permiso para observar con la aplicación. Usa exclusivamente un LIVE autorizado y detente si TikTok deniega el acceso.
2. Desconecta el simulador. Selecciona **TikTok LIVE**, escribe `usuario`, `@usuario` o `https://www.tiktok.com/@usuario/live` y pulsa **Conectar**. Los enlaces cortos requieren el enlace al perfil final.
3. Verifica que la cabecera indique **TIKTOK LIVE · REAL** y el estado sea **Conectado**. Registra fecha, estado y categorías observadas sin publicar comentarios ni nombres de espectadores.
4. Desde una cuenta del equipo autorizada para participar, envía un comentario y prueba un like, un compartido o una entrada si procede. Comprueba un regalo o racha solo si ocurre durante la sesión. Verifica el cierre al terminar el LIVE y, si es viable, una interrupción controlada de red sin reintentos manuales seguidos.
5. Ante una cuenta fuera de LIVE, un límite, un rechazo o un error del proveedor, anota el mensaje de diagnóstico. Esta conexión usa un cliente de terceros y las categorías dependen de los eventos que TikTok entregue.

## Desarrollar y compilar

Con [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) (perfil 10.0.405 o posterior de .NET 10) y Node 26 LTS:

```powershell
.\scripts\prepare.ps1
.\scripts\build.ps1 -Configuration Debug
.\scripts\start.ps1
.\scripts\build.ps1 -Configuration Release
.\scripts\test.ps1 -Configuration Release
.\scripts\publish.ps1
```

En Visual Studio Code abre esta raíz, instala la extensión [C# de Microsoft](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.csharp), ejecuta `prepare.ps1` y elige **ZAREK LIVE STUDIO (WPF)** con F5. La tarea previa construye el conector y WPF en Debug.

Las preferencias se guardan en `%LOCALAPPDATA%\Zarek\LiveStudio\preferences.json`. **Restablecer preferencias** recupera los valores iniciales cuando el conector está detenido. Una configuración dañada se mueve a `preferences.invalid.json`. El historial de espectadores solo reside en memoria durante la ejecución.
