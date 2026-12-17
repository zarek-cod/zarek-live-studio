# Contratos compartidos

[IPC v1](ipc-v1.schema.json) usa una línea JSON UTF-8 por mensaje en stdin/stdout del conector y un máximo de 16.384 bytes por línea. Las solicitudes `open`, `simulate` y `stop` llevan UUID en `id`. La respuesta usa el mismo ID. `open` confirma recepción e identifica Node. Un mensaje `status` posterior confirma o declina la conexión.

Cada evento tiene versión, ID, UTC, sesión, origen explícito y datos de su tipo. Usuario, rol e identificadores públicos son opcionales. La aplicación rechaza eventos de otra sesión u origen. Los estados locales y fallos se representan en el mismo modelo interno. Eventos desconocidos o malformados se descartan de forma acotada y no se imprime su contenido en registros.

Los regalos incluyen cantidad y si la emisión es final. Nombre, identificador, ID de racha y diamantes por unidad dependen del proveedor. Las cantidades acumuladas solo se contabilizan en el evento final. Cuando falta una clave estable, la deduplicación se limita al ID de mensaje que se recibió.

stderr está reservado para diagnósticos estructurados sin contenido de espectadores. La cancelación usa el proceso supervisado y un comando `stop`. La Fase 02 usa un [contrato IPC de voz v1](voice-ipc-v1.md) independiente del conector.

El hotfix añade mensajes IPC `progress` para las etapas. `status` puede transportar un diagnóstico validado, un indicador de reintento y un plazo `retryAfterSeconds`. El mismo diagnóstico se escribe en stderr con el formato `stderrDiagnostic` del esquema. La aplicación valida nombres, códigos y tamaños antes de escribirlo. Cada artefacto incluye el ejecutable y el conector de su propia versión.
