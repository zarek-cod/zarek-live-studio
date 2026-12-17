# ZAREK LIVE STUDIO

Lector de comentarios y eventos de TikTok LIVE para Windows. Proyecto local, modular y orientado a baja latencia. La síntesis de voz debe poder funcionar sin cuotas de caracteres ni servicios de pago obligatorios.

**Estado:** entorno inicial (pre-alpha). No contiene implementación, ejecutables, dependencias instaladas ni repositorio Git inicializado.

## Alcance
- Conexión a TikTok LIVE mediante un conector compatible y autorizado, con reconexión y diagnóstico.
- Lectura de comentarios relevantes mediante reglas locales, sin agente conversacional de IA.
- Agradecimiento de regalos y saludos de entrada, independientes y opcionales. Seguidores y compartidos opcionales.
- Biblioteca de voces locales, importación de modelos compatibles y prueba mediante texto personalizado.
- Volumen, velocidad, tono, dispositivo de salida, prioridades, filtros, pausa, salto y parada.
- Aplicación de escritorio, bandeja y configuración persistente.

Fuera de alcance: overlays, avatares, minijuegos, chatbot conversacional, otras plataformas y servidor público.

## Primeros pasos
1. Extraer esta carpeta en una ubicación de trabajo local.
2. Abrir la carpeta raíz en Codex; leer `AGENTS.md` y `docs/ROADMAP.md`.
3. Inicializar Git y configurar el remoto solo cuando el propietario lo solicite. El repositorio previsto es `zarek-cod/zarek-live-studio`.
4. Implementar solo la fase autorizada. No hay archivos de código ni proyectos de compilación todavía.

## Documentación
- `docs/ARCHITECTURE.md`: componentes, límites, contratos y seguridad.
- `docs/ROADMAP.md`: seis fases y criterios de aceptación.
- `docs/TESTING.md`: estrategia de pruebas y evidencias.
- `docs/VERSIONING.md`: flujo de Git y publicaciones.
- `docs/decisions/0000-initial-plan.md`: decisiones provisionales.
- `CHANGELOG.md`: historial real del proyecto.
