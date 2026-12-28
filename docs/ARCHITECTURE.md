# Arquitectura propuesta

## Implementación de la Fase 01

```text
TikTok LIVE o simulador local → Node 26 / adaptador → JSON Lines UTF-8
                                                         ↓
WPF / MVVM ← historial virtualizado ← Core ← Infrastructure
```

Desktop compone el controlador y las preferencias. Core contiene el contrato interno, la máquina de estados, la política de reconexión, la deduplicación y las estadísticas. Infrastructure inicia un proceso Node por intento, drena stdout y stderr, correlaciona solicitudes, comprueba mensajes y cierra el hijo con un plazo de gracia. El modo real carga solo `tiklive/core`. El modo de simulación funciona localmente y usa un origen distinto.

La bandeja IPC admite 256 mensajes y espera capacidad. La cola de presentación conserva hasta 2.048 eventos recientes. Si se llena, conserva los más recientes y contabiliza los descartes de presentación. Deduplicación y seguimiento de rachas retienen hasta 8.192 claves cada uno para la sesión activa. El panel consume lotes y limita el historial a 100–5.000 filas. El núcleo suma regalos solo en la emisión final y conserva las marcas UTC que entrega el proveedor.

Preferencias v1 JSON con sustitución en el mismo directorio y recuperación de ajustes dañados. Diagnósticos locales de tamaño limitado. Eventos y datos públicos de espectadores se mantienen en memoria. El [contrato v1](../contracts/README.md) describe el protocolo y sus límites.

## Implementación de la Fase 02

```text
Biblioteca WPF / comentario simulado seleccionado
              ↓
SpeechService → cola de 8 → voz y parámetros → caché en memoria
              ↓
PythonVoiceEngine → JSON Lines v1 → Kokoro ONNX o Piper CLI → WAV temporal
              ↓
Zarek.Live.Audio → ganancia, normalización y tono → WASAPI o exportación
```

Core define los contratos de voz y arbitra síntesis y reproducción con un consumidor. Infrastructure correlaciona el IPC, supervisa Python, valida WAV y limpia temporales. En Python, la sesión ONNX de Kokoro conserva un modelo activo. Piper usa su CLI persistente para un modelo, hablante y perfil. La sesión se libera al cambiar motor o después de cinco minutos de inactividad. La caché del núcleo retiene hasta 32 resultados o 24 MiB, con claves que incluyen voz, texto y parámetros de síntesis y audio.

El audio se mueve por un directorio de sesión privado con nombre derivado del UUID de solicitud. El límite es 32 MiB por WAV y 8.000 caracteres por solicitud. La cola del conector se mantiene independiente. Esc y **Detener** cancelan la reproducción activa. Si una síntesis no responde dentro del plazo de gracia, Infrastructure detiene el proceso supervisado y lo inicia de nuevo al siguiente trabajo. El [protocolo de voz](../contracts/voice-ipc-v1.md) detalla los mensajes y el [manual](user-guide/voice-configuration.md) explica compatibilidades.

## Implementación de la Fase 03

```text
Catálogo de investigación + perfiles locales + voces naturales → biblioteca WPF
                                      ↓
SpeechService → CharacterVoiceEngine → PythonVoiceEngine → WAV mono
                                      ↓
                         efecto del perfil → audio existente
```

El catálogo de anime v1 describe fichas, agrupaciones y nombres de búsqueda. Las fichas investigadas no proporcionan código ni resoluciones de rutas al motor. Infrastructure mantiene los perfiles propios en el directorio de modelos local. Utiliza el mismo trabajador Python y las mismas sesiones de Kokoro o Piper para el TTS base. Los efectos de las voces originales operan sobre PCM mono de 16 bits con límites de tamaño y cancelación. La caché del servicio incorpora el identificador de la voz base elegida. Las vistas previas y los perfiles que se pueden quitar se revalidan en cada generación.

El importador distingue perfiles declarativos y pares Piper previamente verificados. La aplicación inspecciona ZIP sin extraerlo y comprueba las dos huellas de los pares. Las pruebas de voz y la lectura de la fila elegida comparten la misma cola acotada, cancelación y reproducción que en Fase 02. El perfil individual almacena dispositivo, normalización, velocidad, tono, volumen, modo y voz base. [Seguridad de modelos](security/model-security.md) · [ADR de voces de personaje](decisions/0003-character-voice-engine.md)

## Hotfix de voz 0.3.1

```text
Selección WPF → SpeechService → VoiceEngineRouter → motor natural o Qwen VoiceDesign
                                       └─ TTS base → WAV local e IPC → trabajador RVC → WAV
                                                          audio PCM validado → WASAPI
```

El coordinador verifica el identificador de voz y el motor del trabajador antes de aceptar un resultado neuronal. La clave de caché incorpora modelo, revisión, identidad de voz y parámetros de generación. Para RVC incorpora también la revisión del motor base que produjo el PCM. El modo de prueba usa únicamente la voz seleccionada. Los resultados de otras selecciones no quedan disponibles para repetir o exportar.

Qwen y RVC se ejecutan en procesos propios. Se pueden compartir las dependencias fijadas de PyTorch en disco, con directorios de modelos separados. Al cambiar de motor, el coordinador descarga el modelo previo y libera los trabajadores neuronales. El texto y el audio se transfieren por IPC local y un directorio de trabajo acotado. El trabajador RVC lee pesos SafeTensors resultantes de preparar un conjunto aprobado. Las pruebas de instalación, fuente y revisión de los paquetes neuronales determinan cuáles se anuncian funcionales. [Validación y preparación](test-reports/phase-03-voice-quality-hotfix.md)

## Lectura automática de comentarios en 0.4.0-preview

Desktop recibe los lotes del controlador después de normalizar y deduplicar los eventos. La lectura toma los comentarios de la sesión conectada antes de aplicar los filtros del historial. Acorta el texto a 160 unidades UTF-16 y quita enlaces y controles antes de enviarlo al motor. Usa una solicitud activa y hasta tres en espera, con una caducidad de 45 segundos antes de empezar a generar.

Las lecturas recurren al mismo `SpeechService` y a la misma salida WASAPI que la biblioteca. Solicitan `qwen3.luma` en modo automático con los ajustes de audio locales. Al pausar o desconectar, Desktop descarta la cola y cancela la operación activa.

En 0.4.1-preview, tanto la interfaz como el consumidor de la cola restringen Luma al simulador. La lectura del simulador requiere activación manual y el panel del LIVE informa que falta el modelo autorizado de Goku. El conector conserva su flujo de eventos por separado. La capa de transporte de `tiklive/core` 0.7.0 detiene solicitudes internas tras un fallo HTTP diagnosticado para que el controlador decida si corresponde reintentar.

## Importación y lectura RVC en 0.4.2-preview

El controlador de conexión mantiene su ciclo independiente. Desktop consume los comentarios aceptados del modo activo desde la cola de lectura. SpeechService conserva una sola reproducción y entrega el texto a un motor base en CPU. El router reutiliza las sesiones del motor base y de RVC. El trabajador convierte el audio con el modelo elegido y le pasa el PCM a WASAPI. La precarga ejecuta una frase corta en silencio. La cola cancela los pendientes al pausar, cambiar de voz o desconectar.

El importador prepara una copia temporal de los archivos locales en un proceso de Python separado. Comprueba el ZIP, el checkpoint, su configuración y el índice opcional. Convierte los pesos y vectores a SafeTensors, valida una inferencia y publica el directorio por cambio de nombre. El trabajador de reproducción vuelve a comprobar sus huellas. [Seguridad de los modelos](security/model-security.md)

## Diseño previsto para fases posteriores

## Flujo

```text
TikTok LIVE -> servicio de conexión -> eventos normalizados -> reglas y cola
                                                             |
Interfaz WPF <-> núcleo/orquestador <------------------------+
                      |
                      v
             servicio de voz local -> audio PCM -> salida Windows
                      |
                   respaldo
```

## Componentes y responsabilidades

| Carpeta | Responsabilidad | Tecnología candidata |
|---|---|---|
| src/Zarek.Live.Desktop | UI, MVVM, bandeja, controles | C# / WPF |
| src/Zarek.Live.Core | Modelos de dominio, contratos internos, reglas, prioridades y coordinación | C# |
| src/Zarek.Live.Audio | Cola de reproducción, salida, volumen y cancelación | C# / NAudio |
| src/Zarek.Live.Infrastructure | IPC, almacenamiento, logs, ciclo de vida de servicios | C# |
| services/tiktok-connector | Conectar, normalizar eventos, reconectar, simular | TypeScript / Node.js |
| services/voice-engine | Síntesis local, conversiones, carga de modelos, caché | Python / ONNX / PyTorch |
| contracts | Especificación de mensajes compartidos y versionados | JSON Schema, por definir |
| tests | Pruebas por capa, integración y rendimiento | Por definir |

.NET 10, Kokoro ONNX, Piper, RVC/Applio y Qwen3-TTS son candidatos, no dependencias confirmadas. Evaluar Qwen solo si aporta calidad o latencia razonables. Validar compatibilidad con RTX 5060 y sus controladores. No integrar todos los motores a la vez si no aportan valor.

## Dependencias y comunicación
- Core no depende de UI, NAudio, Python, Node ni SQLite.
- Audio e Infrastructure implementan contratos definidos por Core. Desktop es la raíz de composición.
- Los servicios externos a .NET se ejecutan como procesos locales, con inicio, cierre y supervisión explícitos.
- Usar inicialmente un protocolo IPC sencillo y versionado (p. ej. JSON Lines sobre stdio; evaluar named pipes si se necesita transferencia eficiente de PCM). No abrir puertos de red por defecto.
- Contratos: evento normalizado con tipo, ID, fecha UTC, origen real/simulado, identidad pública mínima y payload tipado; solicitud de voz con ID, voz, texto, parámetros y cancelación; respuesta con estado y audio o error.
- Evitar archivos de audio permanentes por defecto. Si se usan temporales, ubicarlos en almacenamiento privado y limpiarlos.
- No crear microservicios adicionales, contenedores ni una base de datos remota sin necesidad demostrada. JSON local para ajustes; SQLite solo si se justifica persistir datos estructurados.

## Eventos y prioridades
Comentarios, regalos, entradas, seguidores y compartidos son eventos independientes, sujetos a disponibilidad real del conector. Los regalos de racha se agrupan cuando sea posible para no duplicar agradecimientos. No prometer detectar todas las entradas.

Prioridad inicial propuesta: regalos > moderadores/usuarios prioritarios > comentarios importantes > comentarios normales (si se habilitan) > entradas. Cada evento tiene activación, plantilla, voz, prioridad y enfriamiento configurable. Reglas deterministas: menciones, roles disponibles, palabras clave, longitud, listas y repetición. No hay agente de IA.

Colas acotadas con caducidad, descarte explícito y métricas; preservar alertas importantes dentro de límites y evitar inanición de otras categorías. Reproducción secuencial, cancelable, con prefetch limitado. El respaldo debe actuar ante fallo sin repetir indefinidamente el mismo mensaje.

## Configuración y privacidad
- Ajustes y datos locales en `%LOCALAPPDATA%/Zarek/LiveStudio` (propuesta; decidir en implementación). Separar modelos, caché, logs y ajustes. No escribir datos de ejecución junto al EXE instalado.
- No pedir contraseñas de TikTok; respetar condiciones y restricciones. Si el conector necesita un servicio de firma o cuotas, documentar y evaluar; no presentar una solución no oficial como garantizada.
- Filtrar texto de espectadores, enlaces, controles y caracteres problemáticos antes de síntesis. No interpretar comentarios como comandos de shell o rutas.
- Checkpoints RVC/PyTorch pueden implicar deserialización peligrosa. Verificar procedencia, licencia y hash; preferir formatos seguros, carga restringida y aislamiento. No ejecutar modelos desconocidos automáticamente.
- Usar voces con derechos suficientes para el uso previsto, indicar voz generada por IA y evitar suplantación engañosa. No redistribuir modelos sin permiso.
- Minimizar almacenamiento de identificadores, desactivar historial persistente por defecto y redactar secretos en logs.
