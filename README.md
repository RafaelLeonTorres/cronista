<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/banner-oscuro.png">
    <img src="docs/banner-claro.png" alt="Cronista: tareas programadas con reintentos y un panel de monitoreo en vivo" width="100%">
  </picture>
</p>

# Cronista

[![CI](https://github.com/RafaelLeonTorres/cronista/actions/workflows/ci.yml/badge.svg)](https://github.com/RafaelLeonTorres/cronista/actions/workflows/ci.yml)

Servicio de **tareas programadas con reintentos** y un **panel de monitoreo**: programas una tarea (con cron, cada cierto tiempo, una sola vez o a pedido), el servicio la ejecuta a su hora, la **reintenta con espera creciente** si falla y el panel te muestra en vivo qué corrió, qué falló y qué está esperando.

Proyecto de portafolio con **.NET 11**, **EF Core 11**, **PostgreSQL 19** y **Angular 22**, en cinco contenedores de Docker. Varios trabajadores corren a la vez sobre la misma base sin ejecutar nada dos veces, y si uno se cae a media tarea, otro la recoge. Su diseño visual es el de [mi sitio](https://rafaelleontorres.github.io/mi-sitio2/) y su estructura la de [Reporteador](https://github.com/RafaelLeonTorres/reporteador), [Comprobante](https://github.com/RafaelLeonTorres/comprobante) y [Mediateca](https://github.com/RafaelLeonTorres/mediateca).

> **Tareas de práctica.** Las tareas de ejemplo (`http` contra un servicio de práctica incluido, `espera` y `falla`) no hacen nada útil: existen para ver reintentos, tiempos límite y fallos en el panel. La primera semana de historial es inventada y se marca como «De ejemplo».

## Capturas

Un recorrido de medio minuto: el resumen, la lista de tareas, una ejecución de «Servicio inestable» que falló dos veces y salió bien a la tercera, y el formulario de una tarea nueva, con la vista previa de sus próximas ejecuciones y la espera de cada reintento. El mismo recorrido, en video y con más resolución, está en el [artículo de mi sitio](https://rafaelleontorres.github.io/mi-sitio2/blog/como-funciona-cronista/).

![Recorrido animado por el resumen, las tareas, una ejecución con reintentos y el formulario de una tarea nueva](docs/capturas/demo.gif)

| | |
|---|---|
| [![Resumen: indicadores, ejecuciones por franja de tiempo, lo que corre, lo que viene, lo último que falló y los trabajadores](docs/capturas/resumen.png)](docs/capturas/resumen.png) | [![El mismo resumen en tema oscuro](docs/capturas/resumen-oscuro.png)](docs/capturas/resumen-oscuro.png) |
| [![Una ejecución que falló dos veces con un 503 y salió bien al tercer intento, con lo que esperó entre uno y otro](docs/capturas/ejecucion.png)](docs/capturas/ejecucion.png) | [![Una ejecución cuyos tres intentos se cortaron por el tiempo límite, en tema oscuro](docs/capturas/ejecucion-fallida.png)](docs/capturas/ejecucion-fallida.png) |
| [![Formulario: la programación con sus próximas ocurrencias y los reintentos con la espera de cada uno](docs/capturas/formulario.png)](docs/capturas/formulario.png) | [![Tareas en el celular: cada fila es una tarjeta](docs/capturas/movil.png)](docs/capturas/movil.png) |

Además: [las tareas](docs/capturas/tareas.png) y [el historial](docs/capturas/historial.png). Cómo se toman: [docs/capturas/LEEME.md](docs/capturas/LEEME.md).

## Qué hace

- **Cuatro formas de programar:** cron de 5 campos (o 6, con segundos) con zona horaria y horario de verano; intervalo fijo sin deriva; una sola vez; y a pedido («Ejecutar ahora» existe en todas).
- **Reintentos que sobreviven a un reinicio:** hasta 10 intentos con espera fija, lineal o exponencial, tope y *jitter*. Los errores se separan en transitorios (se reintentan) y permanentes (no), `Retry-After` alarga la espera y cada intento tiene su tiempo límite. El siguiente intento queda anotado en la base de datos, no en la memoria de un proceso.
- **Varios trabajadores sin duplicar:** cada ejecución la toma uno solo (`FOR UPDATE SKIP LOCKED`) con un arrendamiento que renueva un latido; si el trabajador muere, otro la recupera, y el número de intento impide que uno «zombi» escriba un resultado viejo.
- **Qué hacer cuando…** la ocurrencia anterior sigue corriendo (omitir o permitir) y cuando el servicio estuvo apagado (ejecutar una vez o omitir). Lo omitido queda en el historial con su motivo.
- **Cuatro tipos de tarea:** `http` (con guardia contra SSRF y secretos por referencia), `espera`, `falla` y `purga`. Agregar otro es implementar una interfaz: el formulario del panel sale de su descripción.
- **Panel en vivo (Angular 22):** indicadores, gráfica por franja, tareas (crear, editar, pausar, ejecutar ahora, borrar), historial con cada intento, su error y su salida, y los trabajadores vivos. Se actualiza solo: PostgreSQL avisa con `LISTEN/NOTIFY`, la API lo reparte por SSE y el panel vuelve a leer.
- **API REST** documentada con OpenAPI y [Scalar](https://scalar.com/) en `/api/scalar`.

## Estado

Terminado el MVP (2 de diciembre de 2026) y pasado a PostgreSQL 19 el 4 de diciembre: 388 pruebas unitarias y 191 de integración en el backend (contra un PostgreSQL 19 real, con carreras entre planificadores y entre trabajadores, un trabajador que muere a media ejecución y el reloj adelantado), 281 en Angular y una prueba de humo que levanta los cinco contenedores en la CI. El panel se revisó en el navegador a 320, 375, 768, 1024 y 1280 px, en claro y en oscuro (contraste, desbordes, objetivos táctiles y nombres accesibles). Falta probarlo con un lector de pantalla (lo tiene que hacer una persona) y decidir si habrá demo pública: por ahora se corre en local con Docker. El detalle y las fases están en [PLAN.md](PLAN.md).

## Cómo está armado

```mermaid
flowchart LR
  subgraph Navegador
    UI["Angular 22: panel"]
  end
  subgraph Compose["Docker Compose"]
    WEB["web: nginx con el build de Angular"]
    API["api: ASP.NET Core 11"]
    T1["trabajador 1"]
    T2["trabajador 2"]
    DB[("db: PostgreSQL 19")]
  end
  UI -- "páginas, /api y eventos (SSE)" --> WEB
  WEB -- "/api" --> API
  API -- "tareas, historial y acciones" --> DB
  T1 & T2 -- "planifican, reclaman, ejecutan y recuperan" --> DB
  DB -. "LISTEN/NOTIFY: algo cambió" .-> API
  T1 & T2 -- "HTTP" --> DEST["servicios de destino y el servicio de práctica"]
```

**La base de datos es la cola, el reloj y la memoria.** Los trabajadores no se hablan entre sí ni con la API: se coordinan con filas y bloqueos de PostgreSQL, y por eso se pueden multiplicar o matar sin ceremonia. El recorrido de una ejecución:

1. **Planificar.** Cada trabajador, cada segundo, toma con `FOR UPDATE SKIP LOCKED` las tareas cuya próxima hora ya llegó y crea la ejecución de cada ocurrencia, con una restricción única `(tarea, hora)`: planear dos veces lo mismo es imposible.
2. **Reclamar.** El ejecutor toma ejecuciones disponibles, les pone un arrendamiento y suma el intento, todo en una transacción.
3. **Correr.** El manejador del tipo corre con tiempo límite y cancelación; un latido renueva el arrendamiento.
4. **Cerrar.** El resultado se escribe con un cercado: solo quien sigue siendo dueño de *ese* intento puede cerrarlo. Si falló, la política elige entre `esperando_reintento` (con la hora del siguiente intento) y `fallida`.
5. **Recuperar.** Las ejecuciones en curso con el arrendamiento vencido se cierran como intento interrumpido y siguen la política.
6. **Avisar.** Cada cambio hace `pg_notify` dentro de su transacción.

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

### La cola en SQL

Reclamar es una sola sentencia. Cada trabajador salta las filas que otro ya tiene bloqueadas, así que nadie espera a nadie y nadie recibe la misma ejecución:

```sql
WITH candidatas AS MATERIALIZED (        -- MATERIALIZED: sin él, PostgreSQL puede volver a evaluar
    SELECT id FROM ejecuciones           -- el LIMIT al actualizar y tomar más filas de las pedidas
    WHERE estado IN ('pendiente', 'esperando_reintento') AND disponible_desde <= @ahora
    ORDER BY disponible_desde, creada_en
    LIMIT @cantidad
    FOR UPDATE SKIP LOCKED
), reclamadas AS (
    UPDATE ejecuciones e
    SET estado = 'en_curso', trabajador_id = @trabajador, arrendada_hasta = @vence,
        intentos_hechos = e.intentos_hechos + 1
    FROM candidatas c WHERE e.id = c.id
    RETURNING e.id, e.intentos_hechos, ...
)
INSERT INTO intentos (ejecucion_id, numero, iniciado_en, estado, trabajador_id)
SELECT id, intentos_hechos, @ahora, 'en_curso', @trabajador FROM reclamadas;
```

El número de intento hace de *token de cercado*: el resultado se escribe con `WHERE intentos_hechos = @n AND trabajador_id = @yo AND estado = 'en_curso'`. Un trabajador pausado que despierta cuando otro ya recuperó su ejecución no pisa nada. Todo el tiempo sale de `TimeProvider` y viaja como parámetro SQL (no como `now()`): las pruebas lo adelantan sin esperar.

### Reintentos

```jsonc
"reintentos": {
  "maximoDeIntentos": 5,         // 1 = sin reintentos; hasta 10
  "estrategia": "exponencial",   // fija | lineal | exponencial
  "esperaInicialSegundos": 5,
  "factor": 2,                   // solo exponencial
  "esperaMaximaSegundos": 60,
  "jitter": "completo"           // ninguno | parcial | completo
}
```

Con esa política la espera después de cada fallo es 5, 10, 20, 40 y 60 s (el tope), movida al azar entre 0 y esa espera por el *jitter* completo, para que cien reintentos no lleguen todos a la vez. Un 429 o un 503 con `Retry-After` alarga la espera a lo que pidió el servidor. Un 4xx distinto de 408, 425 y 429 es un error **permanente**: la ejecución queda `fallida` en el primer intento, sin gastar los demás.

### Agregar un tipo de tarea

Un tipo es una clase con su descripción (con ella el panel arma el formulario), su validación y lo que hace:

```csharp
public sealed class ManejadorDeSaludo : IManejadorDeTarea
{
    private sealed record Parametros(string? Nombre);

    public string Tipo => "saludo";

    public DescripcionDeTipo Descripcion { get; } = new(
        "saludo", "Saludo", "Escribe un saludo en la salida del intento.",
        [new("nombre", "Nombre", TipoDeCampo.Texto, Obligatorio: true)],
        ElementosJson.Desde("""{ "nombre": "mundo" }"""));

    public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros) =>
        LectorDeParametros.Leer<Parametros>(parametros, out var error) is { Nombre.Length: > 0 }
            ? [] : [error ?? new("nombre", "Escribe un nombre.")];

    public Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
    {
        var parametros = LectorDeParametros.Leer<Parametros>(contexto.Parametros, out var error)
            ?? throw new ErrorPermanente(error!.Mensaje);   // permanente: no se reintenta
        contexto.Registrar($"Hola, {parametros.Nombre}.");
        return Task.CompletedTask;                          // un ErrorTransitorio sí se reintenta
    }
}
```

Se registra con `AddSingleton<IManejadorDeTarea, ManejadorDeSaludo>()` en la API (que valida y describe) y en el trabajador (que ejecuta).

## Cómo correrlo

Hace falta Docker. Sin configurar nada:

```bash
docker compose up -d --build --wait
```

y abre <http://localhost:8083>. En unos segundos las tareas de ejemplo empiezan a correr solas; el panel ya trae una semana de historial inventado.

| Servicio | Dirección | Notas |
|---|---|---|
| Panel | <http://localhost:8083> | nginx: la app y la API comparten origen |
| API | <http://127.0.0.1:5083> | OpenAPI y Scalar en `/api/scalar`; solo desde este equipo |
| PostgreSQL | `127.0.0.1:5437` | usuario y base `cronista`, contraseña `cronista-dev`; solo desde este equipo |

Un archivo `.env` (no va a git) cambia `POSTGRES_PASSWORD`, `WEB_PORT`, `API_PORT`, `DB_PORT` y `TRABAJADORES` (dos por omisión). Los puertos no chocan con los de Mediateca, Comprobante y Reporteador: se pueden correr los cuatro a la vez.

**Si ya habías levantado una versión anterior** (con PostgreSQL 18), ejecuta antes `docker compose down -v`: la imagen de la 19 no arranca sobre una base creada con la 18 (el contenedor `db` se detiene con un error que dice que hay datos en `/var/lib/postgresql/18/docker`). Se borran las tareas que hayas creado; las de ejemplo y su semana de historial se vuelven a sembrar.

**Un experimento.** Mata un trabajador a media ejecución y mira cómo el otro la recoge cuando vence su arrendamiento (30 s):

```bash
docker kill cronista-trabajador-1     # el panel lo marca «Sin latir» y la ejecución queda con un intento «Interrumpido»
```

**Crear una tarea por la API** (esta se ejecuta solo a pedido, y falla dos veces antes de salir bien):

```bash
curl -X POST http://localhost:5083/api/tareas -H 'Content-Type: application/json' -d '{
  "nombre": "Mi primera tarea", "tipo": "falla",
  "parametros": { "fallosAntesDeExito": 2, "tipo": "transitorio", "duracionMs": 200 },
  "programacion": { "tipo": "manual" },
  "reintentos": { "maximoDeIntentos": 3, "estrategia": "fija", "esperaInicialSegundos": 2, "factor": 2, "esperaMaximaSegundos": 2, "jitter": "ninguno" },
  "traslape": "omitir", "ocurrenciasPerdidas": "omitir", "tiempoLimiteSegundos": 30 }'
```

**Llamar a otro servicio de tu red.** Las tareas `http` no pueden llamar a redes privadas ni al propio equipo (guardia contra SSRF) salvo a los hosts de `Http__HostsPermitidos__N` del servicio `trabajador` en [docker-compose.yml](docker-compose.yml). Los secretos que una tarea usa como `{{secreto:NOMBRE}}` salen de variables `Secretos__NOMBRE` del trabajador: la definición de una tarea nunca contiene un secreto.

### Desarrollo

```bash
docker compose up -d db                              # solo la base, en 127.0.0.1:5437
dotnet run --project backend/src/Cronista.Api        # http://localhost:5083
dotnet run --project backend/src/Cronista.Trabajador # http://localhost:5183/salud
cd frontend && npm ci && npm start                   # http://localhost:4200, con /api hacia el 5083
```

### Probar

```bash
dotnet test backend/Cronista.slnx          # unitarias e integración (Testcontainers levanta un PostgreSQL 19)
cd frontend && npx ng test --watch=false   # Vitest
bash scripts/prueba-de-humo.sh             # con los contenedores arriba: reintentos, SSRF, SSE y nginx de punta a punta
```

## Configuración

| Dónde | Clave | Por omisión |
|---|---|---|
| API | `Datos:Migrar` · `Datos:SembrarEjemplos` · `Datos:HistorialDeEjemplo` | `true` (se siembra solo en una base vacía) |
| API | `Limites:Tareas` · `Limites:ActivasPorTarea` · `Limites:ConexionesDeEventos` | 200 · 10 · 50 |
| API | `Limites:Solicitudes:Leer` · `Escribir` · `Global` (por IP y por minuto) | 300 · 60 · 600 |
| Trabajador | `Trabajador:Concurrencia` | 4 ejecuciones a la vez |
| Trabajador | `ArriendoSegundos` · `LatidoSegundos` · `RecuperacionSegundos` | 30 · 10 · 10 |
| Trabajador | `ToleranciaSegundos` (una ocurrencia con más retraso se considera perdida) | 60 |
| Trabajador | `ApagadoSegundos` (apagado ordenado; Compose da 40 s) | 25 |
| Trabajador | `Http:HostsPermitidos` · `Secretos:*` | vacíos |

## API

| Método y ruta | Para qué |
|---|---|
| `GET /api/tipos` | Los tipos de tarea, con sus campos y un ejemplo de cada uno |
| `GET/POST /api/tareas` · `GET/PUT/DELETE /api/tareas/{id}` | Listar, crear, ver, reemplazar (con la `version`; 409 si alguien la cambió) y borrar |
| `POST /api/tareas/{id}/pausar` · `/reanudar` · `/ejecutar` | Detener, reanudar y «Ejecutar ahora» (202) |
| `POST /api/programaciones/vista-previa` · `/api/reintentos/vista-previa` | Una programación en palabras y sus próximas ocurrencias; la espera de cada reintento |
| `GET /api/ejecuciones` · `GET /api/ejecuciones/{id}` | El historial; una ejecución con sus intentos y su salida |
| `POST /api/ejecuciones/{id}/reintentar` · `/adelantar` · `/cancelar` | Reintentar con presupuesto nuevo, reintentar ya, cancelar |
| `GET /api/panel/resumen` · `/serie` · `/trabajadores` · `/proximas` | Lo que muestra el resumen |
| `GET /api/eventos` | Eventos del servidor (SSE): avisos de que algo cambió, nunca datos |

Los errores son `ProblemDetails` en español: 400 con los errores por campo (`reintentos.maximoDeIntentos`, `parametros.url`), 404, 409, 413, 415, 422 (esa acción no se puede hacer en ese estado) y 429 con `Retry-After`. Las fechas viajan en UTC y el panel las muestra en la zona del navegador.

## Seguridad

Cronista no tiene cuentas: está pensado para una red interna. Quien llega a la API puede crear tareas, así que lo que una tarea puede hacer está acotado: solo HTTP(S), sin redirecciones, sin comandos, sin SQL y sin scripts.

- **Guardia contra SSRF.** Solo se conecta con un host permitido o con una dirección pública. La revisión se hace **al conectar**, sobre la IP que resolvió el DNS, para que un DNS que cambia de respuesta (*DNS rebinding*) no la esquive. Se rechazan loopback, redes privadas, `169.254.0.0/16` (la dirección de metadatos de la nube), enlace local y las IPv4 mapeadas a IPv6.
- **Secretos por referencia.** Un encabezado sensible (`Authorization`, `Cookie`, `X-Api-Key`…) solo acepta `{{secreto:NOMBRE}}`; la API, el historial y los registros nunca lo muestran.
- **Límites** de cuerpo (64 KB), tareas, ejecuciones activas por tarea, salida por intento (16 KB), conexiones de eventos y solicitudes por IP.
- **nginx** con `Content-Security-Policy`, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, COOP y CORP, `limit_req` (429 y 413 en problem+json), sin `Server` y con el registro de accesos sin IP.
- **Contenedores** sin privilegios; la API y la base solo escuchan en `127.0.0.1`. Los registros guardan ids, tipos, estados y duraciones; nunca parámetros, encabezados ni respuestas.

## Decisiones

- **La base de datos es la cola**, y no un agente de mensajes: una sola pieza que operar, y los reintentos, el historial y el panel salen de las mismas filas. A cambio, el límite es el de PostgreSQL (miles de ejecuciones por minuto, no cientos de miles).
- **Al menos una vez**, no exactamente una: un manejador puede correr dos veces si un trabajador pierde el arrendamiento a media tarea. Por eso `http` manda `Idempotency-Key: <id de la ejecución>`.
- **Cada ejecución guarda una copia** del tipo, los parámetros y la política con los que nació: editar una tarea no cambia lo que ya está en cola ni a medio reintentar.
- **`version` explícita** para las ediciones simultáneas, y no `xmin`: el planificador también actualiza la fila de la tarea.
- **EF Core para el esquema y los CRUD; SQL a mano para la cola.** Lo que importa de la cola (`SKIP LOCKED`, el cercado, `MATERIALIZED`) está en el SQL a la vista.
- **Los avisos en vivo no llevan datos**: solo dicen «algo cambió» y el panel vuelve a leer. Si se pierde uno, el siguiente (o la reconexión) lo arregla. Una pestaña oculta más de un minuto suelta su conexión: con HTTP/1.1 el navegador permite seis por servidor y la séptima pestaña se quedaría esperando.
- **SVG propio para las gráficas**, con su tabla de datos para lectores de pantalla; el estado de una ejecución lleva texto e ícono, no solo color.

## Límites conocidos

- Sin cuentas ni roles; sin dependencias entre tareas, prioridades ni avisos cuando algo falla; los traslapes se omiten o se permiten, no se encolan.
- Los relojes de los trabajadores deben estar sincronizados (NTP): un arrendamiento de 30 s tolera unos segundos de diferencia.
- Detrás de TLS con HTTP/2 el límite de conexiones por servidor sube a unas 100; este Compose sirve HTTP/1.1 en el puerto 8083.

## Estructura

```text
Cronista/
├── PLAN.md                       el plan por fases
├── docker-compose.yml            web, api, trabajador (dos réplicas) y db
├── .github/workflows/ci.yml      pruebas y prueba de humo de los contenedores
├── scripts/prueba-de-humo.sh     lo que comprueba la CI a través de nginx
├── docs/                         banner y capturas (con los scripts que los hacen)
├── backend/
│   ├── Dockerfile                dos imágenes: api y trabajador
│   ├── src/Cronista.Core/        programaciones, reintentos, estados, manejadores y guardia SSRF
│   ├── src/Cronista.Datos/       EF Core, la cola en SQL, el panel y los ejemplos
│   ├── src/Cronista.Trabajador/  planificador, ejecutor, recuperador y latido
│   ├── src/Cronista.Api/         endpoints, eventos en vivo, servicio de práctica y límites
│   └── tests/                    unitarias e integración
└── frontend/                     Angular 22 y nginx
```

## Licencia

[MIT](LICENSE).
