using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace Cronista.Api.Errores;

/// <summary>Los errores esperables, explicados: la base de datos caída.</summary>
internal sealed class ManejadorDeErrores(IProblemDetailsService problemas, ILogger<ManejadorDeErrores> registro) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception excepcion, CancellationToken cancelacion)
    {
        // Una excepción de Npgsql que no es de PostgreSQL (un error SQL) es de conexión: la base de datos no responde.
        if (excepcion is not (NpgsqlException and not PostgresException) && excepcion.InnerException is not (NpgsqlException and not PostgresException))
        {
            return false;
        }

        registro.LogError(excepcion, "La base de datos no respondió");
        http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails =
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Detail = "La base de datos no responde. Inténtalo en unos segundos.",
            },
        });
    }
}
