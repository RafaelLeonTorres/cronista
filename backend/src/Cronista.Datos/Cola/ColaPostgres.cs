using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Reintentos;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Cola;

/// <summary>
/// La cola de ejecuciones sobre PostgreSQL. Cada operación es SQL a mano, porque lo que importa está en el SQL:
/// <c>FOR UPDATE SKIP LOCKED</c> para que dos trabajadores nunca reciban la misma ejecución, un arrendamiento que
/// renueva un latido, y un cercado (la ejecución solo la cierra quien sigue siendo dueño de ese intento).
/// </summary>
public sealed class ColaPostgres(NpgsqlDataSource datos, ILogger<ColaPostgres> registro) : IColaDeEjecuciones
{
    private const int MensajeMaximo = 2_000;

    // MATERIALIZED: sin él, PostgreSQL puede volver a evaluar la subconsulta con FOR UPDATE ... LIMIT al actualizar y
    // tomar más filas de las que se pidieron.
    private const string SqlReclamar = """
        WITH candidatas AS MATERIALIZED (
            SELECT id
            FROM ejecuciones
            WHERE estado IN ('pendiente', 'esperando_reintento')
              AND disponible_desde <= @ahora
            ORDER BY disponible_desde, creada_en
            LIMIT @cantidad
            FOR UPDATE SKIP LOCKED
        ),
        reclamadas AS (
            UPDATE ejecuciones e
            SET estado = 'en_curso',
                trabajador_id = @trabajador,
                arrendada_hasta = @vence,
                intentos_hechos = e.intentos_hechos + 1,
                iniciada_en = COALESCE(e.iniciada_en, @ahora),
                terminada_en = NULL
            FROM candidatas c
            WHERE e.id = c.id
            RETURNING e.id, e.tarea_id, e.tipo, e.parametros, e.intentos_hechos, e.fallos, e.intentos_maximos,
                      e.reintentos, e.tiempo_limite_segundos, e.programada_para
        ),
        intentos_nuevos AS (
            INSERT INTO intentos (ejecucion_id, numero, iniciado_en, estado, trabajador_id, salida)
            SELECT id, intentos_hechos, @ahora, 'en_curso', @trabajador, ''
            FROM reclamadas
        )
        SELECT r.id, r.tarea_id, t.nombre, r.tipo, r.parametros::text, r.intentos_hechos, r.fallos, r.intentos_maximos,
               r.reintentos::text, r.tiempo_limite_segundos, r.programada_para
        FROM reclamadas r
        JOIN tareas t ON t.id = r.tarea_id
        ORDER BY r.programada_para
        """;

    private const string SqlRenovar = """
        UPDATE ejecuciones
        SET arrendada_hasta = @vence
        WHERE id = @id AND estado = 'en_curso' AND trabajador_id = @trabajador AND intentos_hechos = @intento
        RETURNING cancelacion_solicitada
        """;

    // El cercado: la ejecución solo cambia si sigue en curso, con este trabajador y en este intento. Si otro ya la
    // recuperó, no cambia nada y el intento tampoco: el resultado de un trabajador "zombi" se descarta.
    private const string SqlTerminar = """
        WITH cambio AS (
            UPDATE ejecuciones
            SET estado = @estado,
                fallos = fallos + @suma_fallo,
                disponible_desde = COALESCE(@disponible, disponible_desde),
                trabajador_id = NULL,
                arrendada_hasta = NULL,
                terminada_en = @terminada,
                mensaje = @mensaje
            WHERE id = @id AND estado = 'en_curso' AND trabajador_id = @trabajador AND intentos_hechos = @intento
            RETURNING tarea_id
        )
        UPDATE intentos i
        SET estado = @estado_intento,
            terminado_en = @cuando,
            duracion_ms = @duracion_ms,
            error = @error,
            salida = @salida
        FROM cambio
        WHERE i.ejecucion_id = @id AND i.numero = @intento
        RETURNING cambio.tarea_id
        """;

    private const string SqlHuerfanas = """
        SELECT id, tarea_id, intentos_hechos, fallos, intentos_maximos, reintentos::text, trabajador_id, cancelacion_solicitada
        FROM ejecuciones
        WHERE estado = 'en_curso' AND arrendada_hasta < @ahora
        ORDER BY arrendada_hasta
        LIMIT @lote
        FOR UPDATE SKIP LOCKED
        """;

    private const string SqlRecuperarEjecucion = """
        UPDATE ejecuciones
        SET estado = @estado,
            fallos = fallos + @suma_fallo,
            disponible_desde = COALESCE(@disponible, disponible_desde),
            trabajador_id = NULL,
            arrendada_hasta = NULL,
            terminada_en = @terminada,
            mensaje = @mensaje
        WHERE id = @id
        """;

    private const string SqlRecuperarIntento = """
        UPDATE intentos
        SET estado = 'interrumpido', terminado_en = @ahora, error = @error
        WHERE ejecucion_id = @id AND numero = @intento AND estado = 'en_curso'
        """;

    public async Task<IReadOnlyList<EjecucionReclamada>> ReclamarAsync(
        string trabajadorId, int cantidad, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        if (cantidad <= 0)
        {
            return [];
        }

        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        var reclamadas = new List<EjecucionReclamada>();
        await using (var comando = new NpgsqlCommand(SqlReclamar, conexion, transaccion))
        {
            comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
            comando.Parametro("vence", NpgsqlDbType.TimestampTz, ahora + arriendo);
            comando.Parametro("trabajador", NpgsqlDbType.Text, trabajadorId);
            comando.Parametro("cantidad", NpgsqlDbType.Integer, cantidad);

            await using var lector = await comando.ExecuteReaderAsync(cancelacion);
            while (await lector.ReadAsync(cancelacion))
            {
                reclamadas.Add(new EjecucionReclamada(
                    EjecucionId: lector.GetGuid(0),
                    TareaId: lector.GetGuid(1),
                    NombreDeTarea: lector.GetString(2),
                    Tipo: lector.GetString(3),
                    Parametros: ElementosJson.Desde(lector.GetString(4)),
                    Intento: lector.GetInt32(5),
                    Fallos: lector.GetInt32(6),
                    IntentosMaximos: lector.GetInt32(7),
                    Reintentos: JsonSerializer.Deserialize<PoliticaDeReintentos>(lector.GetString(8), OpcionesJson.Predeterminadas)!,
                    TiempoLimiteSegundos: lector.GetInt32(9),
                    ProgramadaPara: lector.GetFieldValue<DateTimeOffset>(10)));
            }
        }

        if (reclamadas.Count > 0)
        {
            await Avisos.EmitirAsync(conexion, transaccion, Avisos.Ejecuciones, reclamadas.Select(r => r.TareaId), cancelacion);
        }

        await transaccion.CommitAsync(cancelacion);
        return reclamadas;
    }

    public async Task<LatidoDeEjecucion> RenovarAsync(
        Guid ejecucionId, int intento, string trabajadorId, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        await using var comando = datos.CreateCommand(SqlRenovar);
        comando.Parametro("vence", NpgsqlDbType.TimestampTz, ahora + arriendo);
        comando.Parametro("id", NpgsqlDbType.Uuid, ejecucionId);
        comando.Parametro("trabajador", NpgsqlDbType.Text, trabajadorId);
        comando.Parametro("intento", NpgsqlDbType.Integer, intento);

        return await comando.ExecuteScalarAsync(cancelacion) is bool cancelar
            ? new LatidoDeEjecucion(Vigente: true, CancelacionSolicitada: cancelar)
            : new LatidoDeEjecucion(Vigente: false, CancelacionSolicitada: false);
    }

    public async Task<bool> TerminarAsync(TerminoDeIntento termino, CancellationToken cancelacion)
    {
        var (estado, sumaFallo, disponible, terminada, mensaje) = termino.Resultado switch
        {
            ResultadoDelIntento.Exito => ("exitosa", 0, (DateTimeOffset?)null, (DateTimeOffset?)termino.Cuando, (string?)null),
            ResultadoDelIntento.Cancelado => ("cancelada", 0, null, termino.Cuando, "La ejecución se canceló."),
            ResultadoDelIntento.Devuelto => ("pendiente", 0, termino.Cuando, null, "El trabajador se apagó: la ejecución volvió a la cola."),
            ResultadoDelIntento.Fallo when termino.Decision is DecisionDeFallo.Reintentar reintento =>
                ("esperando_reintento", 1, reintento.Cuando, null, termino.Error),
            ResultadoDelIntento.Fallo when termino.Decision is DecisionDeFallo.Rendirse => ("fallida", 1, null, termino.Cuando, termino.Error),
            _ => throw new ArgumentException("Un fallo necesita una decisión.", nameof(termino)),
        };

        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        Guid? tarea;
        await using (var comando = new NpgsqlCommand(SqlTerminar, conexion, transaccion))
        {
            comando.Parametro("estado", NpgsqlDbType.Text, estado);
            comando.Parametro("suma_fallo", NpgsqlDbType.Integer, sumaFallo);
            comando.Parametro("disponible", NpgsqlDbType.TimestampTz, disponible);
            comando.Parametro("terminada", NpgsqlDbType.TimestampTz, terminada);
            comando.Parametro("mensaje", NpgsqlDbType.Text, mensaje.Truncar(MensajeMaximo));
            comando.Parametro("id", NpgsqlDbType.Uuid, termino.EjecucionId);
            comando.Parametro("trabajador", NpgsqlDbType.Text, termino.TrabajadorId);
            comando.Parametro("intento", NpgsqlDbType.Integer, termino.Intento);
            comando.Parametro("estado_intento", NpgsqlDbType.Text, NombresDeEnum.Texto(termino.EstadoDelIntento));
            comando.Parametro("cuando", NpgsqlDbType.TimestampTz, termino.Cuando);
            comando.Parametro("duracion_ms", NpgsqlDbType.Integer, (int)Math.Min(termino.Duracion.TotalMilliseconds, int.MaxValue));
            comando.Parametro("error", NpgsqlDbType.Text, termino.Error.Truncar(MensajeMaximo));
            comando.Parametro("salida", NpgsqlDbType.Text, termino.Salida);
            tarea = await comando.ExecuteScalarAsync(cancelacion) as Guid?;
        }

        if (tarea is null)
        {
            // Otro trabajador ya la recuperó (o la borraron): el resultado ya no cuenta.
            await transaccion.RollbackAsync(cancelacion);
            registro.LogWarning(
                "El intento {Intento} de la ejecución {Ejecucion} ya no era de {Trabajador}: se descarta su resultado",
                termino.Intento, termino.EjecucionId, termino.TrabajadorId);
            return false;
        }

        await Avisos.EmitirAsync(conexion, transaccion, Avisos.Ejecuciones, [tarea.Value], cancelacion);
        await transaccion.CommitAsync(cancelacion);
        return true;
    }

    public async Task<int> RecuperarVencidasAsync(
        DateTimeOffset ahora, Func<EjecucionHuerfana, DecisionDeFallo> decidir, int lote, CancellationToken cancelacion)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        var huerfanas = new List<(EjecucionHuerfana Ejecucion, bool CancelacionSolicitada)>();
        await using (var comando = new NpgsqlCommand(SqlHuerfanas, conexion, transaccion))
        {
            comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
            comando.Parametro("lote", NpgsqlDbType.Integer, lote);

            await using var lector = await comando.ExecuteReaderAsync(cancelacion);
            while (await lector.ReadAsync(cancelacion))
            {
                huerfanas.Add((
                    new EjecucionHuerfana(
                        EjecucionId: lector.GetGuid(0),
                        TareaId: lector.GetGuid(1),
                        Intento: lector.GetInt32(2),
                        Fallos: lector.GetInt32(3),
                        IntentosMaximos: lector.GetInt32(4),
                        Reintentos: JsonSerializer.Deserialize<PoliticaDeReintentos>(lector.GetString(5), OpcionesJson.Predeterminadas)!,
                        TrabajadorId: lector.IsDBNull(6) ? null : lector.GetString(6)),
                    lector.GetBoolean(7)));
            }
        }

        foreach (var (huerfana, canceladaPorUnaPersona) in huerfanas)
        {
            // Si alguien había pedido cancelarla, no tiene caso reintentarla.
            var decision = canceladaPorUnaPersona ? null : decidir(huerfana);
            var (estado, sumaFallo, disponible, terminada, mensaje) = decision switch
            {
                null => ("cancelada", 0, (DateTimeOffset?)null, (DateTimeOffset?)ahora, "La ejecución se canceló."),
                DecisionDeFallo.Reintentar reintento => ("esperando_reintento", 1, reintento.Cuando, null, MensajeDeHuerfana(huerfana)),
                _ => ("fallida", 1, null, ahora, MensajeDeHuerfana(huerfana)),
            };

            await using (var comando = new NpgsqlCommand(SqlRecuperarEjecucion, conexion, transaccion))
            {
                comando.Parametro("estado", NpgsqlDbType.Text, estado);
                comando.Parametro("suma_fallo", NpgsqlDbType.Integer, sumaFallo);
                comando.Parametro("disponible", NpgsqlDbType.TimestampTz, disponible);
                comando.Parametro("terminada", NpgsqlDbType.TimestampTz, terminada);
                comando.Parametro("mensaje", NpgsqlDbType.Text, mensaje.Truncar(MensajeMaximo));
                comando.Parametro("id", NpgsqlDbType.Uuid, huerfana.EjecucionId);
                await comando.ExecuteNonQueryAsync(cancelacion);
            }

            await using (var comando = new NpgsqlCommand(SqlRecuperarIntento, conexion, transaccion))
            {
                comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
                comando.Parametro("error", NpgsqlDbType.Text, MensajeDeHuerfana(huerfana));
                comando.Parametro("id", NpgsqlDbType.Uuid, huerfana.EjecucionId);
                comando.Parametro("intento", NpgsqlDbType.Integer, huerfana.Intento);
                await comando.ExecuteNonQueryAsync(cancelacion);
            }

            registro.LogWarning(
                "Se recuperó la ejecución {Ejecucion} (intento {Intento}): venció el arrendamiento de {Trabajador}; ahora está {Estado}",
                huerfana.EjecucionId, huerfana.Intento, huerfana.TrabajadorId, estado);
        }

        if (huerfanas.Count > 0)
        {
            await Avisos.EmitirAsync(conexion, transaccion, Avisos.Ejecuciones, huerfanas.Select(h => h.Ejecucion.TareaId), cancelacion);
        }

        await transaccion.CommitAsync(cancelacion);
        return huerfanas.Count;
    }

    private static string MensajeDeHuerfana(EjecucionHuerfana huerfana) =>
        $"El trabajador {huerfana.TrabajadorId ?? "(desconocido)"} dejó de responder y venció su arrendamiento.";
}
