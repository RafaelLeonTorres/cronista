using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Datos.Cola;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Lectura;

/// <summary>
/// Las consultas del panel: los indicadores, la serie de ejecuciones por franja de tiempo, los trabajadores, lo que viene y la lista
/// de tareas con su última ejecución. SQL a mano, porque lo que importa (agregados con <c>FILTER</c>, percentiles, <c>date_bin</c>
/// y uniones laterales) se escribe mejor así que con LINQ.
/// </summary>
public sealed class LectorDelPanel(NpgsqlDataSource datos, TimeProvider reloj)
{
    /// <summary>Un trabajador cuenta como vivo si latió hace menos de esto.</summary>
    public static readonly TimeSpan UmbralDeVida = TimeSpan.FromSeconds(30);

    public const int HorasMaximas = 24 * 7;

    private const string SqlEnCola = """
        SELECT count(*) FILTER (WHERE estado = 'en_curso'),
               count(*) FILTER (WHERE estado = 'pendiente'),
               count(*) FILTER (WHERE estado = 'esperando_reintento')
        FROM ejecuciones
        WHERE estado IN ('pendiente', 'en_curso', 'esperando_reintento')
        """;

    private const string SqlTerminadas = """
        SELECT count(*) FILTER (WHERE estado = 'exitosa'),
               count(*) FILTER (WHERE estado = 'fallida'),
               count(*) FILTER (WHERE estado = 'cancelada'),
               count(*) FILTER (WHERE estado = 'omitida')
        FROM ejecuciones
        WHERE terminada_en >= @desde AND estado IN ('exitosa', 'fallida', 'cancelada', 'omitida')
        """;

    private const string SqlIntentos = """
        SELECT count(*),
               count(*) FILTER (WHERE estado IN ('fallido', 'tiempo_agotado')),
               percentile_cont(0.5) WITHIN GROUP (ORDER BY duracion_ms) FILTER (WHERE estado = 'exitoso'),
               percentile_cont(0.95) WITHIN GROUP (ORDER BY duracion_ms) FILTER (WHERE estado = 'exitoso')
        FROM intentos
        WHERE terminado_en >= @desde AND estado <> 'en_curso'
        """;

    private const string SqlTareas = """
        SELECT count(*) FILTER (WHERE activa), count(*) FILTER (WHERE NOT activa) FROM tareas
        """;

    private const string SqlVivos = """
        SELECT count(*) FROM trabajadores WHERE detenido_en IS NULL AND ultimo_latido > @vivos
        """;

    private const string SqlSerie = """
        SELECT date_bin(make_interval(secs => @cubeta), terminada_en, @origen) AS inicio, estado, count(*)
        FROM ejecuciones
        WHERE terminada_en >= @inicio AND terminada_en < @fin AND estado IN ('exitosa', 'fallida', 'cancelada', 'omitida')
        GROUP BY 1, 2
        """;

    private const string SqlTrabajadores = """
        SELECT id, host, version_del_servicio, capacidad, en_curso, iniciado_en, ultimo_latido, detenido_en
        FROM trabajadores
        WHERE ultimo_latido > @desde
        ORDER BY detenido_en NULLS FIRST, id
        """;

    private const string SqlProximas = """
        SELECT id, nombre, tipo, proxima_ejecucion
        FROM tareas
        WHERE activa AND proxima_ejecucion IS NOT NULL
        ORDER BY proxima_ejecucion
        LIMIT @cantidad
        """;

    // Cada tarea con su última ejecución y cómo le fue en los últimos siete días, sin una consulta por tarea.
    private const string SqlTareasConUltima = """
        SELECT t.id, t.nombre, t.descripcion, t.tipo, t.programacion::text, t.activa, t.es_del_sistema, t.proxima_ejecucion, t.version,
               u.id, u.estado, u.programada_para, u.iniciada_en, u.terminada_en,
               COALESCE(s.exitosas, 0), COALESCE(s.terminadas, 0)
        FROM tareas t
        LEFT JOIN LATERAL (
            SELECT e.id, e.estado, e.programada_para, e.iniciada_en, e.terminada_en
            FROM ejecuciones e
            WHERE e.tarea_id = t.id
            ORDER BY e.creada_en DESC
            LIMIT 1
        ) u ON true
        LEFT JOIN LATERAL (
            SELECT count(*) FILTER (WHERE e.estado = 'exitosa')::int AS exitosas,
                   count(*) FILTER (WHERE e.estado IN ('exitosa', 'fallida'))::int AS terminadas
            FROM ejecuciones e
            WHERE e.tarea_id = t.id AND e.creada_en >= @desde
        ) s ON true
        WHERE (@texto::text IS NULL OR t.nombre ILIKE '%' || @texto || '%' OR t.descripcion ILIKE '%' || @texto || '%')
          AND (@tipo::text IS NULL OR t.tipo = @tipo)
          AND (@activa::boolean IS NULL OR t.activa = @activa)
        ORDER BY lower(t.nombre)
        LIMIT @tamano OFFSET @salto
        """;

    private const string SqlContarTareas = """
        SELECT count(*)
        FROM tareas t
        WHERE (@texto::text IS NULL OR t.nombre ILIKE '%' || @texto || '%' OR t.descripcion ILIKE '%' || @texto || '%')
          AND (@tipo::text IS NULL OR t.tipo = @tipo)
          AND (@activa::boolean IS NULL OR t.activa = @activa)
        """;

    public async Task<ResumenDelPanel> ResumenAsync(int horas, CancellationToken cancelacion)
    {
        horas = Math.Clamp(horas, 1, HorasMaximas);
        var ahora = reloj.GetUtcNow();
        var desde = ahora.AddHours(-horas);

        await using var lote = datos.CreateBatch();
        AgregarAlLote(lote, SqlEnCola);
        AgregarAlLote(lote, SqlTerminadas, ("desde", NpgsqlDbType.TimestampTz, desde));
        AgregarAlLote(lote, SqlIntentos, ("desde", NpgsqlDbType.TimestampTz, desde));
        AgregarAlLote(lote, SqlTareas);
        AgregarAlLote(lote, SqlVivos, ("vivos", NpgsqlDbType.TimestampTz, ahora - UmbralDeVida));

        await using var lector = await lote.ExecuteReaderAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        var (enCurso, enCola, reintentando) = (lector.GetInt64(0), lector.GetInt64(1), lector.GetInt64(2));

        await lector.NextResultAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        var (exitosas, fallidas, canceladas, omitidas) = (lector.GetInt64(0), lector.GetInt64(1), lector.GetInt64(2), lector.GetInt64(3));

        await lector.NextResultAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        var (intentos, intentosFallidos) = (lector.GetInt64(0), lector.GetInt64(1));
        double? mediana = lector.IsDBNull(2) ? null : lector.GetDouble(2);
        double? p95 = lector.IsDBNull(3) ? null : lector.GetDouble(3);

        await lector.NextResultAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        var (activas, pausadas) = (lector.GetInt64(0), lector.GetInt64(1));

        await lector.NextResultAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        var vivos = lector.GetInt64(0);

        var conResultado = exitosas + fallidas;
        return new ResumenDelPanel(
            horas, (int)enCurso, (int)enCola, (int)reintentando, (int)exitosas, (int)fallidas, (int)canceladas, (int)omitidas,
            conResultado == 0 ? null : Math.Round(100.0 * exitosas / conResultado, 1),
            (int)intentos, (int)intentosFallidos, mediana, p95, (int)activas, (int)pausadas, (int)vivos);
    }

    /// <summary>Las ejecuciones que terminaron en cada franja, de la más vieja a la más nueva, con ceros donde no pasó nada.</summary>
    public async Task<SerieDelPanel> SerieAsync(int horas, CancellationToken cancelacion)
    {
        horas = Math.Clamp(horas, 1, HorasMaximas);
        var cubeta = horas switch { <= 6 => 600, <= 48 => 3_600, _ => 21_600 };
        var ahora = reloj.GetUtcNow();

        // Las franjas caen en múltiplos de su tamaño desde 1970, así que "las 14:00" siempre es una frontera.
        var paso = TimeSpan.FromSeconds(cubeta).Ticks;
        var inicio = new DateTimeOffset((ahora.AddHours(-horas).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / paso * paso + DateTimeOffset.UnixEpoch.UtcTicks, TimeSpan.Zero);
        var fin = new DateTimeOffset(((ahora.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / paso + 1) * paso + DateTimeOffset.UnixEpoch.UtcTicks, TimeSpan.Zero);

        var porInicio = new Dictionary<DateTimeOffset, int[]>();
        await using (var comando = datos.CreateCommand(SqlSerie))
        {
            comando.Parametro("cubeta", NpgsqlDbType.Double, (double)cubeta);
            comando.Parametro("origen", NpgsqlDbType.TimestampTz, DateTimeOffset.UnixEpoch);
            comando.Parametro("inicio", NpgsqlDbType.TimestampTz, inicio);
            comando.Parametro("fin", NpgsqlDbType.TimestampTz, fin);
            await using var lector = await comando.ExecuteReaderAsync(cancelacion);
            while (await lector.ReadAsync(cancelacion))
            {
                var franja = lector.GetFieldValue<DateTimeOffset>(0);
                var estado = NombresDeEnum.Valor<EstadoDeEjecucion>(lector.GetString(1));
                var cantidades = porInicio.TryGetValue(franja, out var existentes) ? existentes : porInicio[franja] = new int[4];
                cantidades[estado switch
                {
                    EstadoDeEjecucion.Exitosa => 0,
                    EstadoDeEjecucion.Fallida => 1,
                    EstadoDeEjecucion.Cancelada => 2,
                    _ => 3,
                }] = (int)lector.GetInt64(2);
            }
        }

        var puntos = new List<PuntoDeLaSerie>();
        for (var franja = inicio; franja < fin; franja = franja.AddSeconds(cubeta))
        {
            var c = porInicio.GetValueOrDefault(franja) ?? new int[4];
            puntos.Add(new PuntoDeLaSerie(franja, c[0], c[1], c[2], c[3]));
        }

        return new SerieDelPanel(inicio, fin, cubeta, puntos);
    }

    public async Task<IReadOnlyList<TrabajadorEnElPanel>> TrabajadoresAsync(CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        await using var comando = datos.CreateCommand(SqlTrabajadores);
        comando.Parametro("desde", NpgsqlDbType.TimestampTz, ahora.AddDays(-1));

        var trabajadores = new List<TrabajadorEnElPanel>();
        await using var lector = await comando.ExecuteReaderAsync(cancelacion);
        while (await lector.ReadAsync(cancelacion))
        {
            var latido = lector.GetFieldValue<DateTimeOffset>(6);
            DateTimeOffset? detenido = lector.IsDBNull(7) ? null : lector.GetFieldValue<DateTimeOffset>(7);
            trabajadores.Add(new TrabajadorEnElPanel(
                lector.GetString(0), lector.GetString(1), lector.GetString(2), lector.GetInt32(3), lector.GetInt32(4),
                lector.GetFieldValue<DateTimeOffset>(5), latido, detenido, Vivo: detenido is null && ahora - latido <= UmbralDeVida));
        }

        return trabajadores;
    }

    public async Task<IReadOnlyList<ProximaDelPanel>> ProximasAsync(int cantidad, CancellationToken cancelacion)
    {
        await using var comando = datos.CreateCommand(SqlProximas);
        comando.Parametro("cantidad", NpgsqlDbType.Integer, Math.Clamp(cantidad, 1, 50));

        var proximas = new List<ProximaDelPanel>();
        await using var lector = await comando.ExecuteReaderAsync(cancelacion);
        while (await lector.ReadAsync(cancelacion))
        {
            proximas.Add(new ProximaDelPanel(lector.GetGuid(0), lector.GetString(1), lector.GetString(2), lector.GetFieldValue<DateTimeOffset>(3)));
        }

        return proximas;
    }

    public async Task<Pagina<TareaResumen>> TareasAsync(FiltroDeTareas filtro, CancellationToken cancelacion)
    {
        var pagina = Math.Max(1, filtro.Pagina);
        var tamano = Math.Clamp(filtro.Tamano, 1, 100);
        var texto = string.IsNullOrWhiteSpace(filtro.Texto) ? null : EscaparParaLike(filtro.Texto.Trim());
        var desde = reloj.GetUtcNow().AddDays(-7);

        await using var lote = datos.CreateBatch();
        AgregarAlLote(
            lote, SqlTareasConUltima,
            ("desde", NpgsqlDbType.TimestampTz, desde), ("texto", NpgsqlDbType.Text, texto), ("tipo", NpgsqlDbType.Text, filtro.Tipo),
            ("activa", NpgsqlDbType.Boolean, filtro.Activa), ("tamano", NpgsqlDbType.Integer, tamano), ("salto", NpgsqlDbType.Integer, (pagina - 1) * tamano));
        AgregarAlLote(
            lote, SqlContarTareas, ("texto", NpgsqlDbType.Text, texto), ("tipo", NpgsqlDbType.Text, filtro.Tipo), ("activa", NpgsqlDbType.Boolean, filtro.Activa));

        var tareas = new List<TareaResumen>();
        await using var lector = await lote.ExecuteReaderAsync(cancelacion);
        while (await lector.ReadAsync(cancelacion))
        {
            UltimaEjecucion? ultima = null;
            if (!lector.IsDBNull(9))
            {
                DateTimeOffset? iniciada = lector.IsDBNull(12) ? null : lector.GetFieldValue<DateTimeOffset>(12);
                DateTimeOffset? terminada = lector.IsDBNull(13) ? null : lector.GetFieldValue<DateTimeOffset>(13);
                ultima = new UltimaEjecucion(
                    lector.GetGuid(9), NombresDeEnum.Valor<EstadoDeEjecucion>(lector.GetString(10)), lector.GetFieldValue<DateTimeOffset>(11),
                    terminada, iniciada is { } i && terminada is { } t ? (int)Math.Max(0, (t - i).TotalMilliseconds) : null);
            }

            tareas.Add(new TareaResumen(
                lector.GetGuid(0), lector.GetString(1), lector.IsDBNull(2) ? null : lector.GetString(2), lector.GetString(3),
                JsonSerializer.Deserialize<Programacion>(lector.GetString(4), OpcionesJson.Predeterminadas)!,
                lector.GetBoolean(5), lector.GetBoolean(6), lector.IsDBNull(7) ? null : lector.GetFieldValue<DateTimeOffset>(7),
                lector.GetInt32(8), ultima, lector.GetInt32(14), lector.GetInt32(15)));
        }

        await lector.NextResultAsync(cancelacion);
        await lector.ReadAsync(cancelacion);
        return new Pagina<TareaResumen>((int)lector.GetInt64(0), pagina, tamano, tareas);
    }

    /// <summary>Los comodines de <c>LIKE</c> (<c>%</c> y <c>_</c>) y la barra se buscan como texto, no como patrón.</summary>
    internal static string EscaparParaLike(string texto) =>
        texto.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static void AgregarAlLote(NpgsqlBatch lote, string sql, params (string Nombre, NpgsqlDbType Tipo, object? Valor)[] parametros)
    {
        var comando = new NpgsqlBatchCommand(sql);
        foreach (var (nombre, tipo, valor) in parametros)
        {
            comando.Parameters.Add(new NpgsqlParameter(nombre, tipo)
            {
                Value = valor switch
                {
                    null => DBNull.Value,
                    DateTimeOffset fecha => fecha.ToUniversalTime(),
                    _ => valor,
                },
            });
        }

        lote.BatchCommands.Add(comando);
    }
}
