# ZAREK LIVE STUDIO

Lector de comentarios y eventos de TikTok LIVE para Windows. Proyecto local, modular y orientado a baja latencia. La síntesis de voz debe poder funcionar sin cuotas de caracteres ni servicios de pago obligatorios.

**Estado de `0.4.2-preview`**. Importa modelos RVC autorizados, los valida localmente y permite elegirlos para la lectura automática. La aceptación de Goku y la comprobación con un LIVE activo siguen pendientes. [Guía de importación y lectura](docs/user-guide/live-comments.md)

## Alcance
- Conexión a TikTok LIVE mediante un conector compatible y autorizado, con reconexión y diagnóstico.
- Lectura de comentarios relevantes mediante reglas locales, sin agente conversacional de IA.
- Agradecimiento de regalos y saludos de entrada, independientes y opcionales. Seguidores y compartidos opcionales.
- Biblioteca de voces locales, importación de modelos compatibles y prueba mediante texto personalizado.
- Volumen, velocidad, tono, dispositivo de salida, prioridades, filtros, pausa, salto y parada.
- Aplicación de escritorio, bandeja y configuración persistente.

Fuera de alcance: overlays, avatares, minijuegos, chatbot conversacional, otras plataformas y servidor público.

## Primeros pasos

En Windows 11 x64 instala .NET 10 Desktop Runtime y Node 26 LTS x64. Abre `artifacts/builds/0.4.2-preview/Zarek.Live.Desktop.exe`. La recepción de comentarios se puede probar desde **TikTok LIVE** y el modelo se instala desde **Biblioteca de voces → Importar modelo RVC**. [Preparación del entorno RVC](docs/user-guide/live-comments.md#preparar-el-motor)

## Documentación
- `docs/ARCHITECTURE.md`: componentes, límites, contratos y seguridad.
- `docs/ROADMAP.md`: seis fases y criterios de aceptación.
- `docs/TESTING.md`: estrategia de pruebas y evidencias.
- `docs/VERSIONING.md`: flujo de Git y publicaciones.
- `docs/decisions/0000-initial-plan.md`: decisiones provisionales.
- [ADR 0001](docs/decisions/0001-tiktok-connector-selection.md) registra los conectores evaluados.
- [Informe de la Fase 01](docs/test-reports/phase-01-report.md) reúne pruebas, mediciones y validaciones pendientes.
- [Configuración de voz](docs/user-guide/voice-configuration.md), [selección del motor](docs/decisions/0002-voice-engine-selection.md) e [informe de Fase 02](docs/test-reports/phase-02-report.md).
- [Investigación de anime](docs/research/anime-voice-catalog.md), [importación de voces](docs/user-guide/importing-voices.md) y [seguridad de modelos](docs/security/model-security.md).
- `CHANGELOG.md`: historial real del proyecto.
