using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Cola;

/// <summary>
/// El planificador sobre PostgreSQL: toma las tareas cuya hora ya llegó con <c>FOR UPDATE SKIP LOCKED</c> (así dos
/// planificadores nunca planean la misma tarea a la vez) y crea sus ejecuciones. Si aun así dos llegaran a planear la misma
/// ocurrencia, la restricción única <c>(tarea_id, programada_para)</c> deja pasar solo una.
/// </summary>
public sealed class PlanificacionPostgres(NpgsqlDataSource datos, ILogger<PlanificacionPostgres> registro) : IPlanificacion
{
    private const string SqlVencidas = """
        SELECT t.id, t.programacion::text, t.proxima_ejecucion, t.traslape, t.ocurrencias_perdidas, t.reintentos::text,
               (SELECT count(*)::int
                FROM ejecuciones e
                WHERE e.tarea_id = t.id AND e.estado IN ('pendiente', 'en_curso', 'esperando_reintento')) AS activas
        FROM tareas t
        WHERE t.activa AND t.proxima_ejecucion IS NOT NULL AND t.proxima_ejecucion <= @ahora
        ORDER BY t.proxima_ejecucion
        LIMIT @lote
        FOR UPDATE OF t SKIP LOCKED
        """;

    // La ejecución lleva una copia de lo que hay que correr: editar la tarea no cambia lo que ya está en cola.
    private const string SqlCrearEjecucion = """
        INSERT INTO ejecuciones (id, tarea_id, programada_para, origen, estado, intentos_hechos, fallos, intentos_maximos,
                                 disponible_desde, tipo, parametros, reintentos, tiempo_limite_segundos, creada_en,
                                 terminada_en, nota)
        SELECT @id, t.id, @programada, 'programada', @estado, 0, 0, @intentos_maximos,
               @ahora, t.tipo, t.parametros, t.reintentos, t.tiempo_limite_segundos, @ahora,
               @terminada, @nota
        FROM tareas t
        WHERE t.id = @tarea
        ON CONFLICT (tarea_id, programada_para) WHERE origen = 'programada' DO NOTHING
        """;

    private const string SqlProxima = "UPDATE tareas SET proxima_ejecucion = @proxima WHERE id = @id";

    /// <summary>Si planificar una tarea falla (una zona horaria que el sistema no tiene, por ejemplo), se vuelve a intentar hasta dentro de este tiempo.</summary>
    private static readonly TimeSpan EsperaDespuesDeUnError = TimeSpan.FromMinutes(5);

    private sealed record Fila(Guid Id, string Programacion, DateTimeOffset ProximaEjecucion, string Traslape, string OcurrenciasPerdidas, string Reintentos, int Activas);

    public async Task<int> PlanificarAsync(
        DateTimeOffset ahora, int lote, Func<TareaPorPlanificar, PlanDeOcurrencias> planificar, CancellationToken cancelacion)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        var filas = new List<Fila>();
        await using (var comando = new NpgsqlCommand(SqlVencidas, conexion, transaccion))
        {
            comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
            comando.Parametro("lote", NpgsqlDbType.Integer, lote);

            await using var lector = await comando.ExecuteReaderAsync(cancelacion);
            while (await lector.ReadAsync(cancelacion))
            {
                filas.Add(new Fila(
                    lector.GetGuid(0),
                    lector.GetString(1),
                    lector.GetFieldValue<DateTimeOffset>(2),
                    lector.GetString(3),
                    lector.GetString(4),
                    lector.GetString(5),
                    lector.GetInt32(6)));
            }
        }

        var conCambios = new List<Guid>();
        foreach (var fila in filas)
        {
            PlanDeOcurrencias plan;
            int intentosMaximos;
            try
            {
                var tarea = new TareaPorPlanificar(
                    fila.Id,
                    JsonSerializer.Deserialize<Programacion>(fila.Programacion, OpcionesJson.Predeterminadas)!,
                    fila.ProximaEjecucion,
                    NombresDeEnum.Valor<PoliticaDeTraslape>(fila.Traslape),
                    NombresDeEnum.Valor<PoliticaDeOcurrenciasPerdidas>(fila.OcurrenciasPerdidas),
                    fila.Activas);
                intentosMaximos = JsonSerializer.Deserialize<PoliticaDeReintentos>(fila.Reintentos, OpcionesJson.Predeterminadas)!.MaximoDeIntentos;
                plan = planificar(tarea);
            }
            catch (Exception excepcion) when (excepcion is not OperationCanceledException)
            {
                // Una tarea que no se puede planificar no debe frenar a las demás: se vuelve a intentar más tarde.
                registro.LogError(excepcion, "No se pudo planificar la tarea {Tarea}; se reintenta en {Espera}", fila.Id, EsperaDespuesDeUnError);
                plan = new PlanDeOcurrencias([], ahora + EsperaDespuesDeUnError);
                intentosMaximos = 1;
            }

            foreach (var ocurrencia in plan.Ocurrencias)
            {
                await using var comando = new NpgsqlCommand(SqlCrearEjecucion, conexion, transaccion);
                comando.Parametro("id", NpgsqlDbType.Uuid, Guid.CreateVersion7());
                comando.Parametro("tarea", NpgsqlDbType.Uuid, fila.Id);
                comando.Parametro("programada", NpgsqlDbType.TimestampTz, ocurrencia.ProgramadaPara);
                comando.Parametro("estado", NpgsqlDbType.Text, ocurrencia.Omitida ? "omitida" : "pendiente");
                comando.Parametro("intentos_maximos", NpgsqlDbType.Integer, intentosMaximos);
                comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
                comando.Parametro("terminada", NpgsqlDbType.TimestampTz, ocurrencia.Omitida ? ahora : null);
                comando.Parametro("nota", NpgsqlDbType.Text, ocurrencia.Mensaje.Truncar(2_000));
                await comando.ExecuteNonQueryAsync(cancelacion);
            }

            await using (var comando = new NpgsqlCommand(SqlProxima, conexion, transaccion))
            {
                comando.Parametro("proxima", NpgsqlDbType.TimestampTz, plan.ProximaEjecucion);
                comando.Parametro("id", NpgsqlDbType.Uuid, fila.Id);
                await comando.ExecuteNonQueryAsync(cancelacion);
            }

            if (plan.Ocurrencias.Count > 0)
            {
                conCambios.Add(fila.Id);
            }
        }

        if (conCambios.Count > 0)
        {
            await Avisos.EmitirAsync(conexion, transaccion, Avisos.Ejecuciones, conCambios, cancelacion);
        }

        await transaccion.CommitAsync(cancelacion);
        return filas.Count;
    }
}
