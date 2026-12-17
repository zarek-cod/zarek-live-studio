# ZAREK LIVE STUDIO

Lector de comentarios y eventos de TikTok LIVE para Windows. Proyecto local, modular y orientado a baja latencia. La síntesis de voz debe poder funcionar sin cuotas de caracteres ni servicios de pago obligatorios.

**Estado:** Fase 01, vista previa `0.1.0-preview`. Panel WPF, simulador local y adaptador TikTok LIVE de lectura. La revisión del propietario y una prueba con un LIVE autorizado siguen pendientes.

## Alcance
- Conexión a TikTok LIVE mediante un conector compatible y autorizado, con reconexión y diagnóstico.
- Lectura de comentarios relevantes mediante reglas locales, sin agente conversacional de IA.
- Agradecimiento de regalos y saludos de entrada, independientes y opcionales. Seguidores y compartidos opcionales.
- Biblioteca de voces locales, importación de modelos compatibles y prueba mediante texto personalizado.
- Volumen, velocidad, tono, dispositivo de salida, prioridades, filtros, pausa, salto y parada.
- Aplicación de escritorio, bandeja y configuración persistente.

Fuera de alcance: overlays, avatares, minijuegos, chatbot conversacional, otras plataformas y servidor público.

## Primeros pasos

En Windows 11 x64, instala .NET 10 Desktop Runtime y Node 26 LTS x64. Ejecuta `artifacts/builds/0.1.0-preview/Zarek.Live.Desktop.exe` desde la compilación de prueba local o construye desde los fuentes con los scripts de la [guía rápida](docs/user-guide/phase-01-quickstart.md).

## Documentación
- `docs/ARCHITECTURE.md`: componentes, límites, contratos y seguridad.
- `docs/ROADMAP.md`: seis fases y criterios de aceptación.
- `docs/TESTING.md`: estrategia de pruebas y evidencias.
- `docs/VERSIONING.md`: flujo de Git y publicaciones.
- `docs/decisions/0000-initial-plan.md`: decisiones provisionales.
- [ADR 0001](docs/decisions/0001-tiktok-connector-selection.md) registra los conectores evaluados.
- [Informe de la Fase 01](docs/test-reports/phase-01-report.md) reúne pruebas, mediciones y validaciones pendientes.
- `CHANGELOG.md`: historial real del proyecto.
