# Informe de validación — Fase 01

Vista previa `0.1.0-preview`, validada localmente el 17 de diciembre de 2026. El propietario confirmó la prueba con un LIVE autorizado y aprobó el avance a Fase 02.

## Evidencia de LIVE aportada por el propietario

El propietario informó, a partir de su captura de un TikTok LIVE público real, una conexión establecida y 14 eventos recibidos, 14 procesados y 0 descartados. La muestra incluyó 1 comentario, 1 regalo, 5 entradas, cantidad de espectadores y avance y finalización de una racha de regalo. El regalo se contabilizó una vez y el panel no mostró errores. Codex recibió el resumen del propietario y ejecutó por separado las pruebas automatizadas.

Esta muestra cubre las categorías observadas. Quedan fuera de la validación real la reconexión, las sesiones prolongadas y las demás categorías. Al cerrar el PR se repitieron la restauración, la compilación Release y las 43 pruebas automatizadas con resultado PASS.

## Entorno probado

Windows 11 Pro x64, build 26300.10251, Intel Core Ultra 9 275HX con 24 procesadores lógicos, 31,4 GiB de RAM visible y NVIDIA GeForce RTX 5060 Laptop con controlador 616.56. Se usaron .NET SDK 10.0.405, Windows Desktop Runtime 10.0.16, Node 26.13.0 LTS x64, npm 11.20.0, Git 2.55.0.windows.3 y GitHub CLI 2.103.3. Python 3.12.10 estaba disponible. ONNX Runtime y `nvcc` no se detectaron. El controlador anunció CUDA 13.4, dato distinto de un toolkit disponible. La fase se ejecutó sin esos componentes.

## Ejecución final

| Comprobación | Comando o evidencia | Resultado |
|---|---|---|
| Restauración bloqueada | `scripts/prepare.ps1` con `npm ci --ignore-scripts` y `dotnet restore --locked-mode` | PASS. npm instaló 22 paquetes. Los cinco proyectos restauraron con sus lockfiles. |
| Debug | `scripts/build.ps1 -Configuration Debug` | PASS. TypeScript y .NET, 0 errores y 0 avisos de compilación .NET. MSBuild informó 1,38 s. |
| Release y Windows x64 | `scripts/publish.ps1` | PASS. TypeScript y .NET, 0 errores y 0 avisos de compilación .NET. MSBuild informó 1,03 s para Release. Publicación dependiente de runtimes en la carpeta prevista. |
| Contratos y adaptador | `scripts/test.ps1 -Configuration Release`, runner Node | PASS. 9 de 9 en 0,65 s. |
| Dominio, preferencias e IPC .NET/Node | Mismo script, MSTest | PASS. 34 de 34 en 5,51 s. Incluye parada, cancelación, reconexión, rechazo terminal, límite de intentos, duplicados, rachas, fallos, Unicode y una ráfaga sin consumidor que verifica el límite de cola. |
| Inicio, simulación y cierre del EXE publicado | `tests/manual/verify-preview.ps1` | PASS. UI Automation invocó Conectar y Generar escenario. Diagnóstico mostró 10 recibidos. La ventana cerró con código 0 y Node terminó. |
| Rendimiento y cierre WPF | Ejecutable `Zarek.Live.Performance.exe` en Release | PASS. WPF procesó dos lotes de 10.000; conservó 1.000 filas. El cierre esperó a Node. |
| Asesorías de dependencias | `npm audit --audit-level moderate` y `dotnet list Zarek.Live.slnx package --vulnerable --include-transitive --no-restore` | PASS. Los orígenes consultados no informaron vulnerabilidades conocidas. |
| LIVE real autorizado | Evidencia manual reportada por el propietario | PASS para la muestra descrita. Codex no repitió el LIVE. |
| Lanzamiento desde F5 | Configuración VS Code incluida | NOT RUN. Se comprobó la tarea de compilación equivalente por PowerShell y el arranque del ejecutable. |

Total de casos automáticos de las dos suites **43 PASS, 0 FAIL, 0 BLOCKED y 0 NOT RUN** en la ejecución final. Las comprobaciones de distribución, rendimiento y operación externa se listan por separado.

Errores resueltos durante el trabajo. WPF necesitaba las importaciones explícitas de `System.IO` para la gestión de errores. La primera prueba del adaptador falso usó un identificador no numérico para el fixture Protobuf y falló antes de emitir el comentario. El fixture usa un ID válido y verifica recepción, cierre y clasificación. La primera prueba de carga mostró descartes de presentación. Se aumentó el lote del consumidor WPF, se actualizan las métricas individualmente y se conserva la virtualización de filas.

## Medición local

Comando reproducible desde la raíz, tras compilar Release. La ventana se abre temporalmente y cierra al terminar. La medición emplea preferencias temporales y datos ficticios.

```powershell
$p = Start-Process -FilePath '.\tests\performance\bin\Release\net10.0-windows\Zarek.Live.Performance.exe' -ArgumentList ('"' + (Resolve-Path '.\artifacts\reports').Path + '"') -PassThru
$p.WaitForExit()
$p.ExitCode
Get-Content .\artifacts\reports\phase-01-measurement.json
```

| Medición | Reposo conectado, 6,02 s | Ráfaga 1 | Ráfaga 2 |
|---|---:|---:|---:|
| Eventos admitidos por lote | — | 10.000 | 10.000 |
| Descartes de presentación | — | 0 | 0 |
| Primer evento admitido desde el comando | — | 108,94 ms | 19,16 ms |
| Lote completo desde el comando | — | 3.156,81 ms | 3.101,28 ms |
| Intervalo del dispatcher de entrada p95 / máx. | — | 103,13 / 157,16 ms | 92,36 / 151,54 ms |
| RAM residente WPF / Node | 138,46 / 53,14 MiB | 180,62 / 55,49 MiB | 181,39 / 52,34 MiB |
| Memoria privada WPF / Node | 95,57 / 35,70 MiB | 131,91 / 36,27 MiB | 125,88 / 32,70 MiB |
| CPU WPF / Node, sobre los 24 procesadores lógicos | 0,60 % / 0,00 % | — | — |

La medición de respuesta usa un temporizador de 16 ms con prioridad de entrada de WPF. Los picos medidos indican pausas visibles posibles durante ráfagas. La RAM residente conjunta creció 42,13 MiB al terminar el segundo lote frente al reposo. La muestra breve no establece estabilidad en sesiones prolongadas. Los tiempos de lotes incluyen la cadencia deliberada del simulador (20 ms por centena en ráfagas), el transporte local y el sondeo. La latencia externa de TikTok no se midió. La prueba de cola saturada sin consumidor contabilizó 7.952 filas descartadas y conservó 2.048 de 10.000 eventos procesados.

[Captura del panel con datos simulados](phase-01-simulation.png)

## Cobertura y límites operativos

Se integró la normalización de comentarios, regalos y rachas, entradas, seguidores, compartidos, likes, espectadores e inicio y fin si la biblioteca entrega los datos. Los estados y errores se generan en la aplicación. En el adaptador real se verificaron con dobles HTTP y WebSocket el inicio reportado por la sala, un comentario, el fin y los resultados de cuenta no visible y fuera de LIVE. Regalos, rachas, entradas y campos opcionales se comprobaron con fixtures de normalización e IPC simulado. La muestra del propietario cubre los eventos enumerados en su evidencia.

Las rachas sin identificador estable se deduplican solo al nivel del ID disponible. La recepción puede tener huecos al reconectar y el proveedor controla qué entradas, eventos y metadatos se reciben. HTTP 429 y rechazos explícitos detienen los reintentos automáticos. Las denegaciones ambiguas se muestran como error de proveedor. La detección de cambios del Webcast, el comportamiento bajo juego en paralelo y la resistencia prolongada necesitan pruebas operativas.

## Entrega y revisión

Artefacto local `artifacts/builds/0.1.0-preview/Zarek.Live.Desktop.exe` con sus DLL y la carpeta `connector`. Requiere .NET 10 Desktop Runtime y Node 26 x64. Conserva completa la carpeta de aproximadamente 94 MiB. Las instrucciones de ejecución, simulación y prueba externa están en la [guía rápida](../user-guide/phase-01-quickstart.md).

La solución incluye Core, Infrastructure y Desktop, el servicio Node, los contratos v1, los scripts PowerShell, las pruebas y la configuración VS Code. El [registro de decisiones](../decisions/0001-tiktok-connector-selection.md) compara los ocho proyectos estudiados y documenta por qué se seleccionó tiklive. La [arquitectura](../ARCHITECTURE.md) y el [inventario de dependencias](../DEPENDENCIES.md) detallan responsabilidades y licencias.

La rama de implementación fue `phase/01-tiktok-connector`. El esqueleto original está en `f247591`. El propietario autorizó la fusión y el tag `v0.1.0`. [Repositorio](https://github.com/zarek-cod/zarek-live-studio) · [PR 1](https://github.com/zarek-cod/zarek-live-studio/pull/1).
