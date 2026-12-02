using Cronista.Core.Ejecuciones;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Cola;

/// <summary>Donde cada instancia del trabajador anota que sigue viva. El panel cuenta como vivas las que latieron hace poco.</summary>
public sealed class RegistroDeTrabajadoresPostgres(NpgsqlDataSource datos) : IRegistroDeTrabajadores
{
    private const string SqlLatir = """
        INSERT INTO trabajadores (id, host, version_del_servicio, capacidad, en_curso, iniciado_en, ultimo_latido, detenido_en)
        VALUES (@id, @host, @version, @capacidad, @en_curso, @iniciado, @ahora, NULL)
        ON CONFLICT (id) DO UPDATE
        SET host = EXCLUDED.host,
            version_del_servicio = EXCLUDED.version_del_servicio,
            capacidad = EXCLUDED.capacidad,
            en_curso = EXCLUDED.en_curso,
            ultimo_latido = EXCLUDED.ultimo_latido,
            detenido_en = NULL
        """;

    private const string SqlDetener = """
        UPDATE trabajadores SET detenido_en = @ahora, en_curso = 0 WHERE id = @id
        """;

    public async Task LatirAsync(InstanciaDeTrabajador instancia, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var comando = new NpgsqlCommand(SqlLatir, conexion);
        comando.Parametro("id", NpgsqlDbType.Text, instancia.Id);
        comando.Parametro("host", NpgsqlDbType.Text, instancia.Host);
        comando.Parametro("version", NpgsqlDbType.Text, instancia.Version);
        comando.Parametro("capacidad", NpgsqlDbType.Integer, instancia.Capacidad);
        comando.Parametro("en_curso", NpgsqlDbType.Integer, instancia.EnCurso);
        comando.Parametro("iniciado", NpgsqlDbType.TimestampTz, instancia.IniciadoEn);
        comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
        await comando.ExecuteNonQueryAsync(cancelacion);
        await Avisos.EmitirAsync(conexion, null, Avisos.Trabajadores, cancelacion);
    }

    public async Task DetenerAsync(string id, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using var comando = new NpgsqlCommand(SqlDetener, conexion);
        comando.Parametro("id", NpgsqlDbType.Text, id);
        comando.Parametro("ahora", NpgsqlDbType.TimestampTz, ahora);
        await comando.ExecuteNonQueryAsync(cancelacion);
        await Avisos.EmitirAsync(conexion, null, Avisos.Trabajadores, cancelacion);
    }
}
