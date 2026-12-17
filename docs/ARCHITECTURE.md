# Arquitectura propuesta

Estado: diseño inicial, sujeto a validación técnica en cada fase. Se propone un monorepo y una aplicación de escritorio con procesos locales aislados, sin servidor público.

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
