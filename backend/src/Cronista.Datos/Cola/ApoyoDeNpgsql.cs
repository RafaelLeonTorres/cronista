using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Cronista.Datos.Cola;

internal static class ApoyoDeNpgsql
{
    /// <summary>Agrega un parámetro con su tipo explícito (con un <c>NULL</c> sin tipo, PostgreSQL no sabe qué es) y fechas siempre en UTC.</summary>
    public static NpgsqlParameter Parametro(this NpgsqlCommand comando, string nombre, NpgsqlDbType tipo, object? valor)
    {
        var parametro = new NpgsqlParameter(nombre, tipo)
        {
            Value = valor switch
            {
                null => DBNull.Value,
                DateTimeOffset fecha => fecha.ToUniversalTime(),
                _ => valor,
            },
        };
        comando.Parameters.Add(parametro);
        return parametro;
    }

    public static string? Truncar(this string? texto, int maximo) =>
        texto is null || texto.Length <= maximo ? texto : texto[..(maximo - 1)] + "…";

    /// <summary>El instante de UTC que guarda PostgreSQL; Npgsql solo escribe <c>timestamptz</c> con desfase cero.</summary>
    public static DateTimeOffset Utc(this DateTimeOffset fecha) => fecha.ToUniversalTime();
}

/// <summary>
/// Los avisos de cambio: <c>pg_notify</c> dentro de la misma transacción que el cambio, así que solo llegan si el cambio
/// se confirmó. La carga es mínima (qué cambió y de qué tarea): quien escucha vuelve a leer lo que le interesa.
/// </summary>
public static class Avisos
{
    /// <summary>El canal de <c>LISTEN</c>/<c>NOTIFY</c>.</summary>
    public const string Canal = "cronista";

    /// <summary>Cambió una ejecución (nació, se reclamó, avanzó o terminó). Lleva la tarea a la que pertenece.</summary>
    public const string Ejecuciones = "ejecuciones";

    /// <summary>Se creó, se editó, se pausó, se reanudó o se borró una tarea.</summary>
    public const string Tareas = "tareas";

    /// <summary>Un trabajador empezó, latió o se detuvo.</summary>
    public const string Trabajadores = "trabajadores";

    private const int TareasPorAviso = 20;

    public static string Carga(string tipo, Guid? tarea = null) =>
        tarea is { } id
            ? JsonSerializer.Serialize(new Dictionary<string, string> { ["t"] = tipo, ["j"] = id.ToString() })
            : JsonSerializer.Serialize(new Dictionary<string, string> { ["t"] = tipo });

    /// <summary>Emite un aviso por cada tarea afectada (o uno solo, sin tarea, si son muchas).</summary>
    public static async Task EmitirAsync(
        NpgsqlConnection conexion, NpgsqlTransaction? transaccion, string tipo, IEnumerable<Guid> tareas, CancellationToken cancelacion)
    {
        var distintas = tareas.Distinct().ToList();
        if (distintas.Count == 0 || distintas.Count > TareasPorAviso)
        {
            await EmitirUnoAsync(conexion, transaccion, Carga(tipo), cancelacion);
            return;
        }

        foreach (var tarea in distintas)
        {
            await EmitirUnoAsync(conexion, transaccion, Carga(tipo, tarea), cancelacion);
        }
    }

    public static Task EmitirAsync(NpgsqlConnection conexion, NpgsqlTransaction? transaccion, string tipo, CancellationToken cancelacion) =>
        EmitirUnoAsync(conexion, transaccion, Carga(tipo), cancelacion);

    private static async Task EmitirUnoAsync(NpgsqlConnection conexion, NpgsqlTransaction? transaccion, string carga, CancellationToken cancelacion)
    {
        await using var comando = new NpgsqlCommand("SELECT pg_notify(@canal, @carga)", conexion, transaccion);
        comando.Parametro("canal", NpgsqlDbType.Text, Canal);
        comando.Parametro("carga", NpgsqlDbType.Text, carga);
        await comando.ExecuteNonQueryAsync(cancelacion);
    }
}
