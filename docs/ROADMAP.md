# Roadmap — seis fases

Fase 01 cerrada con una muestra autorizada de TikTok LIVE y el tag `v0.1.0`. Fase 02 en revisión como `0.2.1-preview`. El propietario confirmó 60 eventos procesados en una sesión real y queda la aceptación manual de la fase. El propietario rechazó la calidad auditiva de `0.3.0-preview`. El hotfix `0.3.1-preview` incorpora síntesis y conversión neuronales, y espera una nueva evaluación auditiva en el PR #3 antes de avanzar.

| Fase | Versión prevista | Entregable | Criterio de aceptación |
|---|---|---|---|
| 1 | 0.1.0 | Conector LIVE y diagnóstico mínimo | Simulador reproducible; conexión a LIVE real autorizada; eventos disponibles, deduplicación y reconexión comprobadas; límites y dependencias documentados |
| 2 | 0.2.0 | Motor TTS local, audio y prueba de texto | Voz española local reproducible; selección de salida, volumen, velocidad y tono según capacidad del motor; pausa/parada y medición de latencia; evaluar conversión RVC y respaldo |
| 3 | 0.3.0 | Biblioteca e importador de voces | Probar voces naturales y de personajes autorizadas; importar, validar, seleccionar y eliminar modelos sin editar código; verificar compatibilidad GPU y derechos |
| 4 | 0.4.0 | Lectura priorizada y automatización opcional | Comentarios relevantes; regalos/donaciones y saludos con interruptores independientes, plantillas y enfriamiento; pruebas de ráfagas, rachas, prioridades y cancelación |
| 5 | 0.5.0 | Interfaz profesional y configuración | Panel, chat, voces, eventos, audio y ajustes; prueba de voz funcional, bandeja, atajos y persistencia; validar accesibilidad y escalado |
| 6 | 1.0.0 | Optimización, seguridad y distribución | Medición con juego y transmisión, prueba prolongada, auditoría, recuperación, instalador y manual; aprobación final antes de publicación |

## Fuera de alcance
Overlays, IA conversacional, minijuegos, avatares y plataformas adicionales. No introducirlas sin solicitud expresa.

## Cierre de fase
1. Compilación y pruebas relevantes con resultados verificables.
2. Actualizar documentación, CHANGELOG y registro de decisiones.
3. Entregar instrucciones de ejecución y artefacto de prueba si procede.
4. Registrar bloqueos y pruebas manuales pendientes. Si la conexión real no se pudo validar, mantener ese criterio como pendiente.
5. Esperar aprobación. Crear commit, PR, etiqueta y publicación conforme a la autorización y la política de versionado.
