# Plan: servicio de tareas programadas con reintentos y panel de monitoreo

Servicio en .NET que ejecuta tareas a su hora (cron, intervalos, una sola vez o a pedido), las reintenta con espera creciente cuando fallan y deja a la vista, en un panel web, qué corrió, qué falló y qué está esperando. Varios trabajadores pueden correr a la vez sobre la misma base sin ejecutar nada dos veces, y si uno se cae a media tarea, otro la recoge. Es un proyecto de portafolio: pequeño de mantener y pensado para mostrar concurrencia con PostgreSQL (`FOR UPDATE SKIP LOCKED`, arrendamientos y cercado), reintentos que sobreviven a un reinicio, tiempo controlado en las pruebas, buenas prácticas con .NET y Angular, y pruebas.

> **Nombre de trabajo: Cronista** (cron + cronista: programa las tareas y lleva la crónica de cada intento). En tu sitio aparece como "Servicio de tareas programadas con reintentos y panel de monitoreo". Confirmado el 2 de diciembre de 2026.

> **Tareas de práctica.** Las tareas de ejemplo (`http` contra un servicio de práctica incluido, `espera` y `falla`) no hacen nada útil: existen para ver reintentos, tiempos límite y fallos en el panel. La primera semana de historial es inventada y se marca como ejemplo.

Dónde vive cada cosa:

- **Este plan:** `PLAN.md`, en la raíz del repositorio.
- **Código:** `F:\Respaldo\Respaldo\Cursos\Cronista`, junto a Reporteador, Homoclave y Comprobante.
- **Repositorio:** `https://github.com/RafaelLeonTorres/cronista` (creado por el dueño el 2 de diciembre de 2026).

---

## 1. Alcance

### Incluye (MVP)

- **Tareas con cuatro formas de programarse:** cron de 5 campos (o 6, con segundos) con zona horaria; intervalo fijo; una sola vez; y manual (solo "Ejecutar ahora", que también existe en las demás).
- **Reintentos que sobreviven a un reinicio:** cada tarea trae su política (hasta 10 intentos; espera fija, lineal o exponencial; tope; jitter). Los errores se separan en transitorios (se reintentan) y permanentes (no), `Retry-After` alarga la espera y cada intento tiene su tiempo límite. El siguiente intento queda anotado en la base de datos, no en la memoria de un proceso.
- **Varios trabajadores sin duplicar:** cada ejecución la toma un solo trabajador (`FOR UPDATE SKIP LOCKED`) con un arrendamiento que renueva un latido. Si un trabajador muere, otro recupera la ejecución cuando el arrendamiento vence, y el número de intento impide que uno "zombi" escriba un resultado viejo.
- **Qué hacer cuando...:** la ocurrencia anterior sigue corriendo (omitir o permitir) y el servicio estuvo apagado (ejecutar una vez o omitir). Lo omitido queda en el historial con su motivo.
- **Cuatro tipos de tarea:** `http` (con protección contra SSRF y secretos por referencia), `espera`, `falla` (falla a propósito, para ver los reintentos) y `purga` (mantenimiento del historial). Agregar otro tipo es implementar una interfaz.
- **Panel de monitoreo (Angular 22):** indicadores, gráfica de ejecuciones por hora, lo que corre ahora y lo que viene; tareas (crear, editar, pausar, ejecutar ahora, borrar); historial con cada intento, su error y su salida; fallidas con "Reintentar"; trabajadores vivos. Se actualiza solo (SSE sobre `LISTEN/NOTIFY` de PostgreSQL).
- **API REST** documentada con OpenAPI (Scalar), con un servicio de práctica incluido para que las tareas `http` tengan a quién llamar.
- **Tareas de ejemplo** que corren de verdad desde el primer arranque, y **una semana de historial de ejemplo**.
- **Docker Compose** (web, API, dos trabajadores y base de datos) y **GitHub Actions**.

### No incluye (extensiones posibles)

- Cuentas, roles ni varios inquilinos: está pensado para una red interna (ver "Seguridad").
- Dependencias entre tareas (flujos), prioridades y lotes con progreso.
- Encolar un traslape (serializar las ejecuciones de una tarea): solo se omite o se permite.
- Avisos cuando algo falla (correo, webhook).
- Ejecutar comandos del sistema, SQL o scripts que escriba el usuario.
- Métricas para Prometheus u OpenTelemetry: el panel es el monitoreo.
- Alta disponibilidad de PostgreSQL.

Reporteador no envía reportes por correo; con Cronista se puede programar una llamada `http` a su API. El README lo muestra como ejemplo.

---

## 2. Tecnologías

| Capa | Tecnología |
|---|---|
| Núcleo | .NET 11 (C# 15) en `Cronista.Core`: programaciones, política de reintentos, estados, manejadores de tareas y guardia contra SSRF. Un solo paquete: Cronos (cron con zonas horarias y horario de verano) |
| Datos | PostgreSQL 18. EF Core 11 (Npgsql) para el esquema, las migraciones y los CRUD; SQL a mano con Npgsql para la cola y las consultas del panel |
| Trabajador | .NET 11 con servicios en segundo plano (planificador, ejecutor, recuperador y latido). SDK web solo para `/salud` |
| API | ASP.NET Core 11 con minimal APIs, OpenAPI, Scalar y eventos del servidor (SSE) |
| Frontend | Angular 22 (última 22.x), Angular Material, zoneless, Signal Forms y Vitest. Gráficas en SVG propio |
| Pruebas | xUnit, `FakeTimeProvider`, `WebApplicationFactory` con Testcontainers (un PostgreSQL 18 real y desechable) |
| Infraestructura | Docker Compose (nginx con Angular, la API, el trabajador y PostgreSQL) y GitHub Actions |

Mismas versiones que Reporteador, Comprobante y Mediateca (.NET 11 y Angular 22), para poder mantenerlos juntos.

---

## 3. Arquitectura

La idea central: **la base de datos es la cola, el reloj y la memoria**. Los trabajadores no se hablan entre sí ni con la API: se coordinan con filas y bloqueos de PostgreSQL, y por eso se pueden multiplicar o matar sin ceremonia.

```mermaid
flowchart LR
  subgraph Navegador
    UI[Angular 22: panel]
  end
  subgraph Compose["Docker Compose"]
    WEB["web: nginx con el build de Angular"]
    API["api: ASP.NET Core 11"]
    T1["trabajador 1"]
    T2["trabajador 2"]
    DB[("db: PostgreSQL 18")]
  end
  UI -- "páginas, /api y eventos (SSE)" --> WEB
  WEB -- "/api" --> API
  API -- "tareas, historial y acciones" --> DB
  T1 & T2 -- "planifican, reclaman, ejecutan y recuperan" --> DB
  DB -. "LISTEN/NOTIFY: algo cambió" .-> API
  T1 & T2 -- "HTTP" --> DEST["servicios de destino y el servicio de práctica"]
```

El recorrido de una ejecución:

1. **Planificar.** Cada trabajador, cada segundo, toma con `FOR UPDATE SKIP LOCKED` las tareas cuya `proxima_ejecucion` ya llegó. Por cada una crea la ejecución de la ocurrencia (`pendiente`) con una restricción única `(tarea_id, programada_para)`, aplica las políticas de traslape y de ocurrencias perdidas y calcula la siguiente. Dos planificadores no pueden planear la misma tarea a la vez, y si lo intentaran, la restricción única lo impide.
2. **Reclamar.** El ejecutor toma ejecuciones disponibles (`pendiente`, o `esperando_reintento` cuya hora llegó) con `FOR UPDATE SKIP LOCKED`, les pone un arrendamiento (`arrendada_hasta`), suma el intento y lo registra (`en_curso`), todo en una transacción.
3. **Correr.** El manejador del tipo corre con tiempo límite y cancelación. Un latido renueva el arrendamiento y, de paso, se entera de si pidieron cancelar.
4. **Cerrar.** El resultado se escribe con `WHERE intentos = @n AND trabajador_id = @yo AND estado = 'en_curso'` (cercado). Si salió bien, `exitosa`. Si falló, `DecisionDeFallo` elige entre `esperando_reintento` (con la hora del siguiente intento) y `fallida`.
5. **Recuperar.** Las ejecuciones `en_curso` con el arrendamiento vencido (el trabajador murió o se aisló) se cierran como intento interrumpido, cuentan como un fallo y siguen la política.
6. **Avisar.** Cada cambio hace `pg_notify` dentro de su transacción. La API reparte esos avisos a los navegadores por SSE y el panel vuelve a pedir lo que cambió.

Estructura de carpetas:

```text
Cronista/
├── PLAN.md                       este plan
├── README.md                     qué hace y cómo levantarlo
├── docker-compose.yml            web, api, trabajador (dos réplicas) y db
├── .github/workflows/ci.yml      pruebas y prueba de humo de los contenedores
├── docs/                         banner y capturas del README (con el script que las toma)
├── backend/
│   ├── Dockerfile                dos imágenes: api y trabajador
│   ├── Cronista.slnx
│   ├── src/
│   │   ├── Cronista.Core/        programaciones, reintentos, estados, manejadores y guardia SSRF
│   │   ├── Cronista.Datos/       EF Core (esquema y migraciones), la cola en SQL, el panel y los ejemplos
│   │   ├── Cronista.Trabajador/  planificador, ejecutor, recuperador y latido
│   │   └── Cronista.Api/         endpoints, eventos en vivo, servicio de práctica y límites
│   └── tests/
│       ├── Cronista.UnitTests/
│       └── Cronista.IntegrationTests/
└── frontend/                     Angular 22
    ├── Dockerfile
    └── nginx.conf
```

---

## 4. Datos

| Tabla | Para qué |
|---|---|
| `tareas` | La definición: nombre, tipo y parámetros (jsonb), programación (jsonb), política de reintentos (jsonb), traslape, ocurrencias perdidas, tiempo límite, activa o pausada y `proxima_ejecucion`. `version` (un entero que solo cambia cuando una persona edita la tarea) controla las ediciones simultáneas; `xmin` no sirve para eso, porque el planificador también actualiza la fila |
| `ejecuciones` | Una ocurrencia de una tarea: estado, `programada_para`, origen, intentos hechos y fallos, intentos máximos, `disponible_desde`, el arrendamiento (`trabajador_id`, `arrendada_hasta`), una copia de lo que hay que correr (tipo, parámetros, política y tiempo límite), el último error (`mensaje`) y una nota del planificador (`nota`: por qué se omitió, o que se ejecuta con retraso) que no cambia cuando la ejecución termina |
| `intentos` | Cada vez que se corrió una ejecución: número, inicio, fin, estado, duración, trabajador, error y salida (hasta 16 KB) |
| `trabajadores` | Cada instancia: nombre, inicio, último latido, capacidad, ejecuciones en curso y cuándo se detuvo |

Estados de una ejecución (`ejecuciones.estado`):

```mermaid
stateDiagram-v2
  [*] --> pendiente: ocurrencia, o "Ejecutar ahora"
  [*] --> omitida: la anterior sigue activa, o se perdió
  pendiente --> en_curso: un trabajador la reclama
  esperando_reintento --> en_curso: llega la hora del siguiente intento
  en_curso --> exitosa
  en_curso --> esperando_reintento: falló y quedan intentos
  en_curso --> fallida: sin intentos, o error permanente
  en_curso --> pendiente: el trabajador se apagó con calma
  pendiente --> cancelada
  esperando_reintento --> cancelada
  en_curso --> cancelada: se pidió cancelar
  fallida --> pendiente: "Reintentar"
  cancelada --> pendiente: "Reintentar"
```

Un intento termina en `exitoso`, `fallido`, `tiempo_agotado`, `interrumpido` (el trabajador se apagó o murió) o `cancelado`.

Índices que hacen que esto funcione:

- `UNIQUE (tarea_id, programada_para) WHERE origen = 'programada'`: planear dos veces la misma ocurrencia es imposible.
- `(disponible_desde) WHERE estado IN ('pendiente', 'esperando_reintento')`: reclamar es recorrer un trozo corto de índice.
- `(arrendada_hasta) WHERE estado = 'en_curso'`: encontrar las huérfanas.
- `(proxima_ejecucion) WHERE activa AND proxima_ejecucion IS NOT NULL`: encontrar las tareas vencidas.
- `(tarea_id, creada_en DESC)` y `(terminada_en)`: el historial y la purga.
- `UNIQUE (lower(nombre))` en `tareas`: dos tareas no se llaman igual aunque cambien las mayúsculas.

Cada ejecución guarda una **copia** del tipo, los parámetros, la política de reintentos y el tiempo límite con los que nació: editar una tarea no cambia lo que ya está en cola ni a medio reintentar. "Reintentar" a mano sí toma la configuración actual de la tarea, que es lo que se quiere después de corregir una dirección equivocada.

---

## 5. Programación

| Tipo | Ejemplo | Notas |
|---|---|---|
| `cron` | `0 2 * * *` o, con segundos, `*/30 * * * * *` | 5 o 6 campos con `*`, listas, rangos, pasos, nombres (`MON-FRI`), `L`, `W`, `#` y atajos como `@daily`, y una zona horaria IANA (por omisión `America/Mexico_City`) |
| `intervalo` | cada 90 segundos | Contado desde un ancla (la fecha de creación, o la que se elija) y sin deriva: la ocurrencia *k* es `ancla + k × intervalo`. Mínimo 10 s |
| `una_vez` | el 15 de enero a las 08:00 | Una ocurrencia; después, la tarea queda sin próxima ejecución |
| `manual` | | Sin próxima ejecución: solo corre con "Ejecutar ahora" |

- **Horario de verano.** Lo resuelve Cronos; las pruebas fijan lo que ocurre con una hora que no existe y con una repetida en `America/New_York` y `Europe/Madrid`.
- **Ocurrencias perdidas.** Una ocurrencia está perdida cuando el planificador la ve con más de `ToleranciaSegundos` (60 s) de retraso, por ejemplo porque el servicio estuvo apagado. `ejecutar_una` (la de siempre) crea una sola ejecución, con la hora de la ocurrencia perdida más antigua, y salta las demás. `omitir` crea una ejecución `omitida` que dice cuántas ocurrencias se perdieron. En los dos casos la tarea sigue con su primera ocurrencia futura.
- **Traslape.** `omitir` (la de siempre): si la tarea ya tiene una ejecución activa (`pendiente`, `en_curso` o `esperando_reintento`), la nueva ocurrencia se registra como `omitida` ("la anterior sigue activa"). `permitir`: se crea igual, hasta `Limites:ActivasPorTarea` (10). "Ejecutar ahora" ignora el traslape, porque es una orden explícita.
- **Límites:** 200 tareas; nombre de 3 a 100 caracteres; descripción de hasta 500; parámetros de hasta 8 KB; intervalo mínimo de 10 s (en un cron, la distancia entre dos ocurrencias seguidas).
- **Pausar** una tarea detiene la planificación, no lo que ya está en cola. **Reanudar** calcula la próxima ocurrencia desde ese momento: lo que cayó durante la pausa no cuenta como perdido.

---

## 6. Reintentos

```jsonc
"reintentos": {
  "maximoDeIntentos": 5,         // 1 = sin reintentos; hasta 10
  "estrategia": "exponencial",   // fija | lineal | exponencial
  "esperaInicialSegundos": 5,
  "factor": 2,                   // solo exponencial (de 1.1 a 10)
  "esperaMaximaSegundos": 300,
  "jitter": "completo"           // ninguno | parcial | completo
}
```

- **Espera después del fallo *k*** (1, 2, 3...): fija = `inicial`; lineal = `inicial × k`; exponencial = `inicial × factor^(k−1)`. Siempre sin pasar de la máxima. Con 5 s, factor 2 y tope de 60 s: 5, 10, 20, 40, 60.
- **Jitter** (para que cien reintentos no lleguen todos a la vez): `ninguno` usa la espera tal cual; `parcial`, entre la mitad y la espera completa; `completo`, entre 0 y la espera completa.
- **`Retry-After`** (RFC 9110) de una respuesta 429 o 503: la espera es la mayor entre la calculada y la que pidió el servidor, sin pasar de la máxima.
- **Qué se reintenta.** Un `ErrorTransitorio` se reintenta: HTTP 408, 425, 429 y 5xx, una red caída, un tiempo agotado y cualquier excepción inesperada. Un `ErrorPermanente` no: HTTP 4xx distinto de los anteriores, parámetros que ya no son válidos, un tipo que no existe o una dirección que la guardia de red rechaza. La ejecución termina `fallida` sin gastar más intentos.
- **Tiempo límite por intento:** 60 s por omisión (de 1 a 3,600). Al vencer se cancela el manejador y el intento cuenta como fallo transitorio.
- **Qué cuenta como fallo:** que el manejador falle, que se agote el tiempo y que el arrendamiento venza (un trabajador caído). Que se agoten los intentos hace `fallida` la ejecución. No cuentan: cancelar desde el panel ni el apagado ordenado de un trabajador; el intento se anota como `cancelado` o `interrumpido` y no gasta presupuesto.
- **A mano.** Una ejecución `fallida` o `cancelada` se reintenta desde el panel con presupuesto nuevo y la configuración actual de la tarea. Una `esperando_reintento` se adelanta con "Reintentar ahora".

---

## 7. Concurrencia y recuperación

- **Reclamar.** Una sola sentencia con `FOR UPDATE SKIP LOCKED`: cada trabajador salta las filas que otro ya tiene bloqueadas, así que nadie espera a nadie y nadie recibe la misma ejecución. Se piden tantas como lugares libres tenga el trabajador (`Concurrencia`, 4 por omisión).
- **Arrendamiento.** Reclamar pone `arrendada_hasta = ahora + 30 s`. Mientras el manejador corre, cada 10 s un latido lo renueva con `WHERE intentos = @n AND trabajador_id = @yo AND estado = 'en_curso'`. Si ninguna fila cambia, el trabajador perdió la ejecución: cancela el manejador y descarta su resultado.
- **Cercado.** El número de intento hace de *token de cercado*: solo el intento vigente puede escribir el resultado. Un trabajador pausado que despierta cuando otro ya recuperó su ejecución no pisa nada.
- **Recuperar.** Cada 10 s cualquier trabajador busca `en_curso` con `arrendada_hasta` vencida, cierra el intento como `interrumpido` y aplica la política (cuenta como fallo). Así una tarea que tumba el proceso en cada intento se agota en vez de repetirse sin fin.
- **Apagado ordenado.** Al recibir la señal de apagado el trabajador deja de reclamar, cancela los manejadores y espera hasta `ApagadoSegundos` (25). Lo que no termine vuelve a `pendiente` sin gastar un intento, para que otro lo tome de inmediato. Compose da 40 s antes de matar el contenedor.
- **Garantía: al menos una vez.** Un manejador puede correr dos veces si un trabajador pierde el arrendamiento a media tarea (una red que se cae, una pausa larga). Por eso `http` manda `Idempotency-Key: <id de la ejecución>` en cada intento y los manejadores deben tolerar repeticiones.
- **El reloj.** Todo el tiempo sale de `TimeProvider` y viaja como parámetro SQL, no como `now()`: las pruebas lo adelantan sin esperar. En producción los relojes deben estar sincronizados (NTP); un arrendamiento de 30 s tolera unos segundos de diferencia.
- **Un trabajador de más o de menos** no cambia nada: el panel muestra cuántos están vivos (último latido de hace menos de 30 s) y avisa cuando no hay ninguno, porque entonces las ejecuciones se acumulan en `pendiente`.

---

## 8. Tipos de tarea

| Tipo | Parámetros | Qué hace |
|---|---|---|
| `http` | `metodo`, `url`, `encabezados`, `cuerpo`, `estadosExitosos` | Hace una solicitud HTTP(S) y juzga la respuesta |
| `espera` | `segundos` (1 a 600) | Espera, anotando su avance. Sirve para ver tiempos límite, cancelación y latidos |
| `falla` | `fallosAntesDeExito`, `tipo` (`transitorio` o `permanente`), `duracionMs` | Falla los primeros intentos y después sale bien. Sirve para ver los reintentos |
| `purga` | `conservarDias` (1 a 365) | Borra ejecuciones terminadas más viejas que eso, junto con sus intentos, y los trabajadores detenidos |

**`http`.** Solo `http` y `https`. No sigue redirecciones. Lee hasta 64 KB de la respuesta. El éxito es un estado dentro de `estadosExitosos` (por omisión `200-299`); 408, 425, 429 y 5xx son transitorios (con `Retry-After`); los demás 4xx, permanentes; un fallo de red o un tiempo agotado, transitorios. Manda `Idempotency-Key`. Hasta 10 encabezados y 8 KB de cuerpo. La URL, el cuerpo y los valores de los encabezados aceptan marcadores:

| Marcador | Vale |
|---|---|
| `{{ejecucion}}` | El id de la ejecución (igual en todos sus intentos) |
| `{{tarea}}` | El id de la tarea |
| `{{intento}}` | El número del intento |
| `{{programada}}` | La hora programada, en UTC (ISO 8601) |
| `{{secreto:NOMBRE}}` | Un valor de la configuración del trabajador (`Secretos:NOMBRE`; en Docker, `Secretos__NOMBRE`) |

Los encabezados sensibles (`Authorization`, `Proxy-Authorization`, `Cookie`, `X-Api-Key` y parecidos) solo aceptan `{{secreto:...}}`: la definición de una tarea nunca contiene un secreto, y la API, el historial y los registros nunca lo muestran.

**Guardia contra SSRF.** El trabajador solo conecta con un host de `Http:HostsPermitidos` o con una dirección pública. La revisión se hace **al conectar**, sobre la IP que resolvió el DNS, y no antes sobre el nombre, para que un DNS que cambia de respuesta (DNS rebinding) no la esquive. Se rechazan `127.0.0.0/8`, `::1`, las redes privadas, `169.254.0.0/16` (incluida la dirección de metadatos de la nube), las direcciones de enlace local, las únicas locales de IPv6 y las IPv4 mapeadas a IPv6.

**Agregar un tipo.** Un `IManejadorDeTarea` con su `Tipo`, la descripción de sus campos (con eso el panel arma el formulario), `Validar` y `EjecutarAsync`, registrado en la inyección de dependencias. El README muestra uno de 30 líneas.

---

## 9. API

| Método y ruta | Para qué |
|---|---|
| `GET /api/health` | Saber si la API responde y llega a la base |
| `GET /api/tipos` | Los tipos de tarea, con sus campos y un ejemplo de cada uno |
| `GET /api/tareas?estado=&tipo=&q=&pagina=` | Las tareas, con su última ejecución y su éxito de siete días |
| `POST /api/tareas` | Crear una tarea |
| `GET /api/tareas/{id}` | Una tarea |
| `PUT /api/tareas/{id}` | Reemplazarla (lleva la `version`; 409 si alguien la cambió) |
| `DELETE /api/tareas/{id}` | Borrarla con su historial |
| `POST /api/tareas/{id}/pausar` y `/reanudar` | Detener y reanudar su planificación |
| `POST /api/tareas/{id}/ejecutar` | "Ejecutar ahora": 202 con la ejecución creada |
| `POST /api/programaciones/vista-previa` | Una programación → su descripción en español y las próximas cinco ocurrencias |
| `POST /api/reintentos/vista-previa` | Una política → la espera de cada intento (con el rango del jitter) |
| `GET /api/ejecuciones?tareaId=&estado=&desde=&hasta=&pagina=` | El historial |
| `GET /api/ejecuciones/{id}` | Una ejecución con sus intentos y su salida |
| `POST /api/ejecuciones/{id}/reintentar` · `/adelantar` · `/cancelar` | Reintentar con presupuesto nuevo, reintentar ahora, cancelar |
| `GET /api/panel/resumen?horas=24` | Indicadores: en curso, en cola, reintentando, fallidas, éxito, duración mediana y p95 |
| `GET /api/panel/serie?horas=24` | Ejecuciones por hora y estado, para la gráfica |
| `GET /api/panel/trabajadores` | Las instancias y su último latido |
| `GET /api/eventos` | Eventos del servidor (SSE): avisos de que algo cambió |
| `GET /api/practica/...` | El servicio de práctica: `ok`, `inestable`, `lento`, `limitado` y `permanente` |
| `GET /api/openapi/v1.json` · `GET /api/scalar` | La descripción OpenAPI y la página para probar la API |

Errores con `ProblemDetails` en español: 400 con los errores por campo (`reintentos.maximoDeIntentos`, `parametros.url`), 404, 409 (versión distinta o nombre repetido), 413, 415, 422 (esa acción no se puede hacer en ese estado) y 429 con `Retry-After`. Las fechas viajan en UTC (ISO 8601) y el panel las muestra en la zona del navegador.

---

## 10. Panel (Angular 22)

| Ruta | Pantalla |
|---|---|
| `/` | **Resumen.** Indicadores, gráfica de ejecuciones por hora y estado, lo que corre ahora, lo que viene, lo último que falló y los trabajadores. En vivo |
| `/tareas` | **Tareas.** Tabla con búsqueda y filtros; por cada una, su programación en palabras, la próxima ejecución, el resultado de la última y su éxito de siete días; ejecutar ahora, pausar y reanudar |
| `/tareas/nueva` · `/tareas/:id/editar` | **Formulario.** El tipo decide los campos; la programación muestra sus próximas ocurrencias; los reintentos muestran la espera de cada intento |
| `/tareas/:id` | **Detalle.** La configuración, la gráfica de duraciones y el historial de esa tarea |
| `/historial` | **Historial.** Todas las ejecuciones, con filtros por estado, tarea y fechas |
| `/ejecuciones/:id` | **Una ejecución.** La línea de tiempo de sus intentos: resultado, error, salida y la espera hasta el siguiente; cancelar, reintentar y reintentar ahora |

Prácticas, las mismas que en Reporteador, Mediateca y Comprobante: componentes standalone, signals, `@if` y `@for`, rutas con carga diferida, Angular Material (Material 3) con claro u oscuro, Signal Forms, la identidad visual de mi sitio (morado y Atkinson Hyperlegible) y diseño adaptable. El estado de una ejecución no se comunica solo con el color: lleva texto e ícono. Las gráficas son SVG propios con su tabla de datos para lectores de pantalla. Una conexión SSE que se cae se reabre sola y, al reabrir, el panel vuelve a leer todo (una pestaña que lleva un minuto oculta suelta la suya y la reabre al volver a verse); los avisos solo dicen "algo cambió", nunca llevan datos.

---

## 11. Seguridad

- **Sin cuentas, para una red interna.** Quien llega a la API puede crear tareas, así que lo que una tarea puede hacer está acotado: solo HTTP(S) hacia hosts permitidos o públicos (guardia contra SSRF en la conexión), sin redirecciones, sin comandos, sin SQL y sin scripts. Poner un inicio de sesión delante es una extensión; el README explica cómo cerrar el acceso mientras tanto (la API y la base solo escuchan en `127.0.0.1`).
- **Secretos por referencia.** Ver el apartado de `http`. Un encabezado sensible con un valor literal se rechaza con un 400.
- **Límites:** tamaño del cuerpo (64 KB), tareas (200), ejecuciones activas por tarea, salida por intento (16 KB), conexiones SSE (50) y solicitudes por IP y por minuto (cubetas para leer, escribir y una global).
- **nginx:** `Content-Security-Policy`, `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options`, `Permissions-Policy`, COOP y CORP, `limit_req`, tope de cuerpo y sin `Server`; el aviso SSE sin búfer.
- **Registros:** en la API, método, ruta, estado y duración. En el trabajador, ids, tipo, número de intento, estado y duración. Nunca parámetros, encabezados, cuerpos ni respuestas.
- **Contenedores** sin privilegios; la base de datos y la API publicadas solo en `127.0.0.1`.
- **Sin datos personales:** las tareas de ejemplo son inventadas y la app no guarda nada de las personas que la usan.

---

## 12. Pruebas

- **Unitarias (xUnit):** programaciones (cron con horario de verano en dos zonas, intervalos sin deriva, una vez, manual, y su descripción en español); política de reintentos y esperas (las tres estrategias, topes, jitter con azar fijo, `Retry-After`); `DecisionDeFallo`; el planificador de ocurrencias como funciones puras (perdidas, traslape, límites); validación de tareas; los manejadores (`http` con un `HttpMessageHandler` falso: éxitos, 4xx, 5xx, `Retry-After`, tiempo agotado; `falla`; `espera` con `FakeTimeProvider`); la guardia contra SSRF (IPv4, IPv6, mapeadas, privadas, loopback, metadatos de la nube, un DNS que cambia); marcadores y secretos; y el planificador y el ejecutor contra una cola falsa en memoria.
- **Integración (Testcontainers con PostgreSQL 18 y `FakeTimeProvider`):** las migraciones; planear la misma ocurrencia desde varios planificadores a la vez (queda una ejecución); reclamar con varios trabajadores en paralelo (cada ejecución, una vez); un arrendamiento vencido que se recupera y un "zombi" que no puede escribir; el flujo completo de reintentos (falla, espera, falla, éxito) adelantando el reloj; el apagado ordenado; la cancelación; la API (CRUD, validación, 404, 409, 422, acciones, resumen y serie contra SQL directo, y el SSE recibiendo el aviso de un cambio); el sembrado idempotente; la purga.
- **Frontend (Vitest):** los modelos, el cliente de la API, el servicio de eventos y los componentes.
- **A mano y automatizado:** el panel con dos trabajadores, matando uno a media ejecución; el navegador en 375 px y en escritorio, en claro y oscuro, sin fallas de contraste, desbordes ni controles sin nombre.
- **CI (GitHub Actions):** compilar y probar el backend, probar y compilar Angular, y una prueba de humo con todos los contenedores (crear una tarea por la API, ejecutarla y ver su reintento y su éxito).

---

## 13. Configuración

```jsonc
// appsettings.json de la API: sin secretos (la base de desarrollo es local)
{
  "ConnectionStrings": {
    "Cronista": "Host=localhost;Port=5437;Database=cronista;Username=cronista;Password=cronista-dev"
  },
  "Datos": { "Migrar": true, "SembrarEjemplos": true, "HistorialDeEjemplo": true },
  "Http": { "HostsPermitidos": [] },
  "Limites": {
    "Tareas": 200,
    "ActivasPorTarea": 10,
    "ConexionesDeEventos": 50,
    "Solicitudes": { "Leer": 300, "Escribir": 60, "Global": 600 }
  }
}

// appsettings.json del trabajador
{
  "Trabajador": {
    "Concurrencia": 4,
    "SondeoMilisegundos": 1000,
    "ArriendoSegundos": 30,
    "LatidoSegundos": 10,
    "RecuperacionSegundos": 10,
    "ToleranciaSegundos": 60,
    "ApagadoSegundos": 25
  },
  "Http": { "HostsPermitidos": [] },
  "Secretos": {}
}
```

En Docker, los puertos, la contraseña y el número de trabajadores se cambian con un archivo `.env` (no va a git): `WEB_PORT=8083`, `API_PORT=5083` y `DB_PORT=5437` por omisión, distintos a los de Mediateca (8080, 5080, 5433), Comprobante (8081, 5081, 5435) y Reporteador (8082, 5082, 5436) para correr los cuatro a la vez, y `TRABAJADORES=2`.

---

## 14. Fases

Cada fase entrega algo que funciona, con pruebas. El trabajo va en la rama `implementacion`, que sale de `main`, y se une con un pull request.

**Dónde vamos (2 de diciembre de 2026).** El plan, la licencia y la configuración, en `main`. En `implementacion`, las fases 1 y 2: el núcleo, con 327 pruebas unitarias (el horario de verano de Nueva York y Madrid incluido), y los datos, con 61 pruebas contra un PostgreSQL 18 real (carreras entre planificadores y entre trabajadores, un trabajador "zombi" que no puede escribir y la recuperación de arrendamientos vencidos). Después, la fase 3: el trabajador (planificador, ejecutor con latido, tiempo límite y cancelación, recuperador, apagado ordenado y `/salud`), con 41 pruebas unitarias más contra una cola en memoria y 12 de integración (reintentos de punta a punta, un trabajador que muere a media ejecución y otro que la recupera, apagado ordenado, el trabajador arrancado como en producción). Después, la fase 4: la API (tareas con control de versión, ejecuciones y sus acciones, vistas previas de programación y de reintentos, indicadores y serie del panel, eventos en vivo por SSE con reconexión, el servicio de práctica, límites y las tareas de ejemplo), con 116 pruebas de integración más contra la API real y PostgreSQL: 368 unitarias y 189 de integración en total. Después, la fase 5: el panel en Angular 22 (resumen, tareas, formulario con Signal Forms y vistas previas en vivo, detalle, historial y ejecución, todo actualizado por SSE), con 275 pruebas de Vitest y una revisión en el navegador de contraste, desbordes, objetivos táctiles y nombres accesibles a 320, 375, 768, 1024 y 1280 px, en claro y en oscuro. Después, la fase 6: las imágenes (la API y el trabajador salen del mismo Dockerfile), Compose con cinco contenedores (dos trabajadores) y nginx con los avisos en vivo sin búfer, y una prueba de humo (`scripts/prueba-de-humo.sh`) que corre en la CI y comprueba de punta a punta los reintentos, la guardia contra SSRF, el aviso del trabajador hasta el navegador y los límites de nginx. Después, la fase 7: el historial de ejemplo (una semana inventada y siempre igual, 1,106 ejecuciones de origen «ejemplo» con la misma salida que dejan los manejadores de verdad), el README con su banner y sus capturas, tomados de la app corriendo con los scripts de docs/, y la pausa de la conexión de eventos de una pestaña oculta más de un minuto (con HTTP/1.1, la séptima pestaña se quedaba en «Cargando…»). Quedan 388 pruebas unitarias, 191 de integración y 281 de Vitest. Después, la fase 8: el artículo en español e inglés y la tarjeta como terminada, en la rama `proyecto-cronista` de MiSitio2 (el sitio compila sin advertencias y la prueba de datos del curso pasa). Falta lo que hace el dueño: agregar el remoto, subir las ramas, abrir los pull requests y revisar el sitio publicado.

### Fase 0. Base
- [x] Repositorio con `main`, `.gitignore`, `.editorconfig`, licencia MIT y este plan.
- [x] Solución .NET 11 y proyectos; app de Angular 22; Docker Compose con `web`, `api`, `trabajador` y `db`.

### Fase 1. Núcleo
- [x] Programaciones (cron, intervalo, una vez, manual), su descripción en español y las próximas ocurrencias.
- [x] Política de reintentos, esperas, `DecisionDeFallo` y la clasificación de errores.
- [x] Estados, planificador de ocurrencias, manejadores (`http`, `espera`, `falla`), marcadores, secretos y guardia contra SSRF; pruebas unitarias.

### Fase 2. Datos
- [x] Esquema, migraciones e índices con EF Core.
- [x] La cola en SQL: planificar, reclamar, arrendar, cerrar con cercado, recuperar, y los avisos con `pg_notify`.
- [x] Pruebas contra un PostgreSQL real, con carreras.

### Fase 3. Trabajador
- [x] Planificador, ejecutor (concurrencia, latido, tiempo límite, cancelación), recuperador, latido del trabajador y apagado ordenado.
- [x] `/salud`; la purga; pruebas con la base real y el reloj adelantado.

### Fase 4. API
- [x] Tareas, ejecuciones, vistas previas, resumen, serie y trabajadores; eventos SSE; servicio de práctica; errores en español y límites.
- [x] Sembrado de tareas de ejemplo; pruebas de integración.

### Fase 5. Frontend
- [x] Resumen, tareas, formulario, detalle, historial y ejecución; en vivo; pruebas con Vitest.

### Fase 6. Docker, CI y pulido
- [x] Imágenes, Compose con dos trabajadores y nginx con SSE; CI con prueba de humo.
- [x] Accesibilidad, pantallas angostas y revisión en el navegador.
- [ ] Probar con un lector de pantalla (lo tiene que hacer una persona).

### Fase 7. Cierre para el portafolio
- [x] README con banner, capturas, diagramas, decisiones y cómo correrlo; el historial de ejemplo.
- [ ] Decidir si hay demo pública (decisión del dueño del proyecto).

### Fase 8. Ponerlo en mi sitio
- [x] Artículo en español e inglés y el proyecto como terminado en `_data/projects.yml`, en la rama `proyecto-cronista` de `MiSitio2`, que sale de `origin/main` (commit d78b672, con tres capturas en WebP).
- [ ] Subir la rama, unirla a `main` y revisar el sitio publicado, después de publicar el repositorio.

### Extensiones
- [ ] Encolar traslapes (serializar por tarea) y prioridades.
- [ ] Avisos cuando una tarea falla (correo, webhook).
- [ ] Inicio de sesión y roles; métricas para Prometheus.
- [ ] Dependencias entre tareas.

---

## 15. Decisiones

Confirmadas el 2 de diciembre de 2026:

1. **Nombre y repositorio:** Cronista, en `RafaelLeonTorres/cronista`.
2. **Ramas:** `implementacion` (en este repositorio) y `proyecto-cronista` (en `MiSitio2`) las crea Claude con `git branch` y `git switch`, por encargo del dueño del proyecto. Los push, el remoto y los pull requests los hace el dueño; los commits, Claude.

Tomadas al planear (se pueden cambiar):

3. **La cola es PostgreSQL, no un broker** (RabbitMQ, Redis): una pieza menos que operar, y la cola, el historial y la definición de las tareas cambian juntos en una misma transacción. A cambio, se sondea cada segundo y el techo está en cientos de ejecuciones por segundo, de sobra para este alcance.
4. **El trabajador es un proceso aparte de la API:** se escala y se mata sin tocar el panel, y la API sigue respondiendo con los trabajadores caídos.
5. **Los reintentos viven en la base, no en Polly:** Polly reintenta dentro de un solo intento y lo olvida si el proceso muere; aquí la espera se anota y sobrevive a un reinicio.
6. **Cron con Cronos y no a mano:** el horario de verano, los nombres de meses y días y `L`, `W` y `#` ya están bien resueltos y probados; el valor del proyecto está en lo que se construye encima.
7. **`SKIP LOCKED`, arrendamiento y cercado** en lugar de un candado distribuido: los tres se apoyan en la misma base y no hay una segunda fuente de verdad que pueda discrepar.
8. **El tiempo sale de `TimeProvider` y viaja como parámetro SQL:** así las pruebas adelantan el reloj en vez de esperar; el costo es que los relojes de los trabajadores deben estar sincronizados.
9. **Al menos una vez, con `Idempotency-Key`:** "exactamente una vez" no existe sin la cooperación del destino, y fingirlo sería peor.
10. **Cada ejecución guarda una copia de lo que hay que correr**, y reintentar a mano toma la configuración actual.
11. **`LISTEN/NOTIFY` + SSE** y no WebSockets ni sondeo desde el navegador: una conexión de un solo sentido que el navegador reabre sola, y avisos que solo dicen "algo cambió".
12. **Traslape: omitir o permitir;** encolar queda como extensión.
13. **Sin Prometheus:** el panel es el monitoreo. Las métricas son una extensión.
14. **Sin `.env.example`:** las variables se documentan en `docker-compose.yml` y en el README (los permisos de Claude no dejan escribir archivos `.env`).

---

## 16. Criterios de aceptación del MVP

1. `docker compose up -d --build --wait` levanta la web, la API, dos trabajadores y la base, con tareas de ejemplo corriendo sin configurar nada.
2. En el panel se ve una ejecución con reintentos: falla, espera creciente y éxito (o fallo definitivo), con cada intento y su salida.
3. Con dos o más trabajadores, ninguna ocurrencia se ejecuta dos veces (prueba de integración con carreras).
4. Si un trabajador se detiene a media ejecución (`docker kill`), otro la recupera cuando vence el arrendamiento y la ejecución termina.
5. Los reintentos sobreviven a reiniciar los trabajadores: la espera sigue contando.
6. Una tarea `http` no puede alcanzar `127.0.0.1`, `169.254.169.254` ni una red privada que no esté permitida.
7. El panel se actualiza solo cuando algo cambia.
8. Las pruebas de backend y de frontend pasan en GitHub Actions.

---

## 17. Riesgos

| Riesgo | Cómo se mitiga |
|---|---|
| Dos trabajadores ejecutan lo mismo | Planificación bajo `SKIP LOCKED` más una restricción única, reclamo atómico y pruebas con carreras |
| Un trabajador "zombi" pisa el resultado de otro | Cercado por número de intento |
| Una tarea que tumba el proceso en cada intento | Recuperar un arrendamiento vencido cuenta como fallo: se agota |
| Relojes distintos entre contenedores | Arrendamiento de 30 s, mismo reloj del anfitrión en Compose y NTP documentado |
| SSRF desde las tareas `http` | Guardia en la conexión, hosts permitidos, sin redirecciones y pruebas con direcciones peligrosas |
| La base se llena de historial | Purga diaria y límites |
| Cron con horario de verano | Cronos y pruebas en dos zonas con horario de verano |
| `LISTEN/NOTIFY` pierde avisos si la conexión se cae | Los avisos solo dicen "algo cambió"; al reconectar, el panel vuelve a leer todo |
| Una avalancha de reintentos al volver un servicio caído | Jitter y tope de espera |
| Fugas de secretos en la definición, el historial o los registros | Secretos por referencia, encabezados sensibles que rechazan valores literales, y registros sin parámetros |

---

## 18. Fuentes

- PostgreSQL 18, `SELECT ... FOR UPDATE SKIP LOCKED` (la cláusula de bloqueo): <https://www.postgresql.org/docs/18/sql-select.html#SQL-FOR-UPDATE-SHARE>
- PostgreSQL 18, `NOTIFY` y `LISTEN`: <https://www.postgresql.org/docs/18/sql-notify.html>
- Cronos (expresiones cron con zonas horarias y horario de verano): <https://github.com/HangfireIO/Cronos>
- Exponential Backoff And Jitter (AWS Architecture Blog): <https://aws.amazon.com/blogs/architecture/exponential-backoff-and-jitter/>
- `Retry-After` en RFC 9110: <https://www.rfc-editor.org/rfc/rfc9110#section-10.2.3>
- Martin Kleppmann, "How to do distributed locking" (los tokens de cercado): <https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html>
- Server-Sent Events (HTML Standard): <https://html.spec.whatwg.org/multipage/server-sent-events.html>
- `TimeProvider` y `FakeTimeProvider`: <https://learn.microsoft.com/dotnet/standard/datetime/timeprovider-overview>
- Problem Details para APIs HTTP (RFC 9457): <https://www.rfc-editor.org/rfc/rfc9457>
- OWASP, Server-Side Request Forgery Prevention Cheat Sheet: <https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html>
