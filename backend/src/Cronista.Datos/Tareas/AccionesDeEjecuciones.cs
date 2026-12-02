using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Datos.Cola;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Tareas;

/// <summary>Lo que pasó al pedir una acción sobre una ejecución.</summary>
public enum ResultadoDeAccion
{
    Hecho,

    /// <summary>La ejecución está corriendo: se le avisó al trabajador, que la cancelará en su siguiente latido.</summary>
    PedidaAlTrabajador,

    NoExiste,

    /// <summary>En el estado en que está, no se puede.</summary>
    NoPermitida,
}

public sealed record RespuestaDeAccion(ResultadoDeAccion Resultado, EstadoDeEjecucion? EstadoActual = null);

/// <summary>Reintentar, adelantar un reintento y cancelar: lo que se puede hacer a mano con una ejecución desde el panel.</summary>
public sealed class AccionesDeEjecuciones(NpgsqlDataSource datos, TimeProvider reloj)
{
    // "Reintentar" da presupuesto nuevo (fallos en cero y los intentos que permite la política actual) y toma la
    // configuración actual de la tarea: lo que se quiere después de corregir una dirección equivocada.
    private const string SqlReintentar = """
        UPDATE ejecuciones e
        SET estado = 'pendiente',
            fallos = 0,
            disponible_desde = @ahora,
            terminada_en = NULL,
            mensaje = NULL,
            cancelacion_solicitada = false,
            trabajador_id = NULL,
            arrendada_hasta = NULL,
            intentos_maximos = GREATEST(1, COALESCE((t.reintentos ->> 'maximoDeIntentos')::int, 1)),
            tipo = t.tipo,
            parametros = t.parametros,
            reintentos = t.reintentos,
            tiempo_limite_segundos = t.tiempo_limite_segundos
        FROM tareas t
        WHERE e.id = @id AND t.id = e.tarea_id AND e.estado IN ('fallida', 'cancelada')
        RETURNING e.tarea_id
        """;

    private const string SqlAdelantar = """
        UPDATE ejecuciones
        SET disponible_desde = LEAST(disponible_desde, @ahora)
        WHERE id = @id AND estado = 'esperando_reintento'
        RETURNING tarea_id
        """;

    private const string SqlCancelarEnCola = """
        UPDATE ejecuciones
        SET estado = 'cancelada', terminada_en = @ahora, mensaje = 'Se canceló desde el panel.'
        WHERE id = @id AND estado IN ('pendiente', 'esperando_reintento')
        RETURNING tarea_id
        """;

    private const string SqlPedirCancelacion = """
        UPDATE ejecuciones
        SET cancelacion_solicitada = true
        WHERE id = @id AND estado = 'en_curso'
        RETURNING tarea_id
        """;

    private const string SqlEstado = "SELECT estado FROM ejecuciones WHERE id = @id";

    public Task<RespuestaDeAccion> ReintentarAsync(Guid id, CancellationToken cancelacion) =>
        EjecutarAsync(id, [SqlReintentar], laSegundaPideAlTrabajador: false, cancelacion);

    public Task<RespuestaDeAccion> AdelantarAsync(Guid id, CancellationToken cancelacion) =>
        EjecutarAsync(id, [SqlAdelantar], laSegundaPideAlTrabajador: false, cancelacion);

    /// <summary>Cancela lo que está en cola o esperando un reintento; lo que está corriendo se le pide al trabajador, que lo detiene en su siguiente latido.</summary>
    public Task<RespuestaDeAccion> CancelarAsync(Guid id, CancellationToken cancelacion) =>
        EjecutarAsync(id, [SqlCancelarEnCola, SqlPedirCancelacion], laSegundaPideAlTrabajador: true, cancelacion);

    private async Task<RespuestaDeAccion> EjecutarAsync(Guid id, string[] sentencias, bool laSegundaPideAlTrabajador, CancellationToken cancelacion)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        // Se prueban en orden: la primera que encuentre la ejecución en el estado que le toca es la que cuenta.
        for (var i = 0; i < sentencias.Length; i++)
        {
            await using var comando = new NpgsqlCommand(sentencias[i], conexion, transaccion);
            comando.Parametro("id", NpgsqlDbType.Uuid, id);
            if (sentencias[i].Contains("@ahora", StringComparison.Ordinal))
            {
                comando.Parametro("ahora", NpgsqlDbType.TimestampTz, reloj.GetUtcNow());
            }

            if (await comando.ExecuteScalarAsync(cancelacion) is Guid tarea)
            {
                await Avisos.EmitirAsync(conexion, transaccion, Avisos.Ejecuciones, [tarea], cancelacion);
                await transaccion.CommitAsync(cancelacion);
                return new RespuestaDeAccion(laSegundaPideAlTrabajador && i == 1 ? ResultadoDeAccion.PedidaAlTrabajador : ResultadoDeAccion.Hecho);
            }
        }

        await using var consulta = new NpgsqlCommand(SqlEstado, conexion, transaccion);
        consulta.Parametro("id", NpgsqlDbType.Uuid, id);
        var estado = await consulta.ExecuteScalarAsync(cancelacion) as string;
        await transaccion.RollbackAsync(cancelacion);

        return estado is null
            ? new RespuestaDeAccion(ResultadoDeAccion.NoExiste)
            : new RespuestaDeAccion(ResultadoDeAccion.NoPermitida, NombresDeEnum.Valor<EstadoDeEjecucion>(estado));
    }
}
