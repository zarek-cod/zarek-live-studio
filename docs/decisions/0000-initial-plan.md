# ADR 0000 — Diseño inicial

Estado: propuesta, pendiente de validación.

- Monorepo modular y una aplicación Windows local: simplifica el control de versiones y la distribución.
- WPF/C# para interfaz y núcleo; Node/TypeScript para conexión; Python para voz: aprovechar ecosistemas existentes y aislar fallos. Coste: tres runtimes y empaquetado más complejo. Reconsiderar si una solución más simple resulta suficiente.
- IPC local, sin servidor público ni red abierta por defecto.
- Motor de voz intercambiable y reglas deterministas, sin IA conversacional.
- Validación de conector antes de invertir en integración de voces. No depender obligatoriamente de servicios de pago.
- No se han seleccionado versiones de dependencias ni validado repositorios, modelos o benchmarks en esta preparación.
- No se ha elegido licencia propia ni creado repositorio remoto.
