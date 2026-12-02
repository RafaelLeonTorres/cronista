using System.Globalization;
using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Datos.Cola;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Manejadores;

/// <summary>
/// La tarea <c>purga</c>: borra las ejecuciones terminadas más viejas que <c>conservarDias</c> (con sus intentos, que se
/// van en cascada) y los trabajadores que dejaron de latir hace más de un día. Borra por lotes para no sostener bloqueos largos.
/// </summary>
public sealed class ManejadorPurga(NpgsqlDataSource datos) : IManejadorDeTarea
{
    public const string TipoPurga = "purga";

    private const int Lote = 5_000;

    private const string SqlBorrarEjecuciones = """
        DELETE FROM ejecuciones
        WHERE id IN (
            SELECT id FROM ejecuciones
            WHERE terminada_en < @limite AND estado IN ('exitosa', 'fallida', 'cancelada', 'omitida')
            LIMIT @lote)
        """;

    private const string SqlBorrarTrabajadores = "DELETE FROM trabajadores WHERE ultimo_latido < @limite";

    private static readonly DescripcionDeTipo DescripcionDelTipo = new(
        TipoPurga,
        "Purga del historial",
        "Borra las ejecuciones terminadas más viejas que los días que se conservan, con sus intentos, y los trabajadores que dejaron de latir.",
        [
            new("conservarDias", "Días que se conservan", TipoDeCampo.Entero, Obligatorio: true, Minimo: 1, Maximo: 365,
                Ayuda: "Lo que terminó hace más de estos días se borra."),
        ],
        ElementosJson.Desde("""{ "conservarDias": 30 }"""));

    private sealed record Parametros(int? ConservarDias);

    public string Tipo => TipoPurga;

    public DescripcionDeTipo Descripcion => DescripcionDelTipo;

    public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros)
    {
        var leidos = LeerParametros(parametros, out var error);
        if (leidos is null)
        {
            return [error!];
        }

        return leidos.ConservarDias is >= 1 and <= 365 ? [] : [new("conservarDias", "Los días que se conservan van de 1 a 365.")];
    }

    public async Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
    {
        var parametros = LeerParametros(contexto.Parametros, out var errorDeLectura)
            ?? throw new ErrorPermanente(errorDeLectura!.Mensaje);
        var dias = parametros.ConservarDias is >= 1 and <= 365
            ? parametros.ConservarDias.Value
            : throw new ErrorPermanente("Los días que se conservan van de 1 a 365.");

        var ahora = contexto.Reloj.GetUtcNow();
        var limite = ahora - TimeSpan.FromDays(dias);
        contexto.Registrar(string.Create(CultureInfo.InvariantCulture,
            $"Se borran las ejecuciones terminadas antes de {limite:yyyy-MM-dd HH:mm} UTC ({dias} días)."));

        var borradas = 0;
        int ultimoLote;
        do
        {
            await using var comando = datos.CreateCommand(SqlBorrarEjecuciones);
            comando.Parametro("limite", NpgsqlDbType.TimestampTz, limite);
            comando.Parametro("lote", NpgsqlDbType.Integer, Lote);
            ultimoLote = await comando.ExecuteNonQueryAsync(cancelacion);
            borradas += ultimoLote;
        }
        while (ultimoLote == Lote);

        int trabajadores;
        await using (var comando = datos.CreateCommand(SqlBorrarTrabajadores))
        {
            comando.Parametro("limite", NpgsqlDbType.TimestampTz, ahora - TimeSpan.FromDays(1));
            trabajadores = await comando.ExecuteNonQueryAsync(cancelacion);
        }

        contexto.Registrar(string.Create(CultureInfo.InvariantCulture,
            $"Listo: {borradas} ejecuciones y {trabajadores} trabajadores borrados."));
    }

    private static Parametros? LeerParametros(JsonElement parametros, out ErrorDeCampo? error)
    {
        error = null;
        try
        {
            if (parametros.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return new Parametros(null);
            }

            if (parametros.ValueKind == JsonValueKind.Object)
            {
                return parametros.Deserialize<Parametros>(OpcionesJson.Predeterminadas);
            }
        }
        catch (JsonException)
        {
        }

        error = new ErrorDeCampo("", "Los parámetros deben ser un objeto JSON con los campos del tipo y los valores del tipo que se pide.");
        return null;
    }
}
