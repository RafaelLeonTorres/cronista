using System.Collections.Concurrent;
using System.Globalization;
using Cronista.Api.Errores;

namespace Cronista.Api.Endpoints;

/// <summary>
/// El servicio de práctica: a quién llaman las tareas <c>http</c> de ejemplo, y con qué probar los reintentos sin depender de internet.
/// Cuenta las llamadas por clave (en la tarea de ejemplo, el id de la ejecución, que es igual en todos sus intentos): así "falla las
/// dos primeras veces" es por ejecución y no para siempre.
/// </summary>
internal sealed class ServicioDePractica(TimeProvider reloj)
{
    private const int ClavesMaximas = 5_000;
    private const int LongitudMaximaDeLaClave = 100;
    private static readonly TimeSpan Vigencia = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, (int Llamadas, DateTimeOffset Visto)> _contadores = new();

    /// <summary>Cuenta una llamada más con esa clave y dice cuántas lleva, esta incluida.</summary>
    public int Contar(string clave)
    {
        var ahora = reloj.GetUtcNow();
        if (_contadores.Count >= ClavesMaximas)
        {
            // Se olvidan las claves viejas; si aun así hay demasiadas, las más viejas de todas.
            foreach (var (vieja, _) in _contadores.Where(par => ahora - par.Value.Visto > Vigencia).ToList())
            {
                _contadores.TryRemove(vieja, out _);
            }

            if (_contadores.Count >= ClavesMaximas)
            {
                foreach (var (vieja, _) in _contadores.OrderBy(par => par.Value.Visto).Take(ClavesMaximas / 5).ToList())
                {
                    _contadores.TryRemove(vieja, out _);
                }
            }
        }

        return _contadores.AddOrUpdate(clave, _ => (1, ahora), (_, actual) => (actual.Llamadas + 1, ahora)).Llamadas;
    }

    public static bool ClaveValida(string? clave) => clave is null || (clave.Length <= LongitudMaximaDeLaClave && !clave.Any(char.IsControl));
}

internal static class EndpointsDePractica
{
    private static readonly string[] Metodos = ["GET", "POST"];

    public static IEndpointRouteBuilder MapPractica(this IEndpointRouteBuilder app)
    {
        var practica = app.MapGroup("/api/practica").WithTags("Servicio de práctica");

        practica.MapMethods("/ok", Metodos, () => Results.Ok(new { estado = "ok" }))
            .WithSummary("Siempre responde 200.");

        practica.MapMethods("/inestable", Metodos, (string? clave, int? fallos, ServicioDePractica servicio) =>
            {
                if (!ServicioDePractica.ClaveValida(clave))
                {
                    return Problemas.Validacion("clave", "La clave pesa más de 100 caracteres o tiene caracteres de control.");
                }

                var quePasan = Math.Clamp(fallos ?? 2, 0, 20);
                var llamada = servicio.Contar($"inestable:{clave}");
                return llamada <= quePasan
                    ? Results.Problem(
                        detail: string.Create(CultureInfo.InvariantCulture, $"Servicio de práctica caído a propósito: es la llamada {llamada} de las {quePasan} que fallan."),
                        statusCode: StatusCodes.Status503ServiceUnavailable)
                    : Results.Ok(new { estado = "ok", llamada });
            })
            .WithSummary("Responde 503 las primeras llamadas con la misma clave (por omisión, 2) y después 200.");

        practica.MapMethods("/limitado", Metodos, (string? clave, int? esperar, ServicioDePractica servicio, HttpContext http) =>
            {
                if (!ServicioDePractica.ClaveValida(clave))
                {
                    return Problemas.Validacion("clave", "La clave pesa más de 100 caracteres o tiene caracteres de control.");
                }

                if (servicio.Contar($"limitado:{clave}") > 1)
                {
                    return Results.Ok(new { estado = "ok" });
                }

                var segundos = Math.Clamp(esperar ?? 15, 1, 300);
                http.Response.Headers.RetryAfter = segundos.ToString(CultureInfo.InvariantCulture);
                return Results.Problem(
                    detail: $"Demasiadas solicitudes (de mentira): espera {segundos} segundos.",
                    statusCode: StatusCodes.Status429TooManyRequests);
            })
            .WithSummary("Responde 429 con Retry-After la primera llamada con la misma clave y después 200.");

        practica.MapMethods("/permanente", Metodos, () => Results.Problem(
                detail: "El banco rechazó el cobro (de mentira): repetirlo daría lo mismo.",
                statusCode: StatusCodes.Status422UnprocessableEntity))
            .WithSummary("Siempre responde 422: un error que no tiene caso reintentar.");

        practica.MapMethods("/lento", Metodos, async (int? ms, CancellationToken cancelacion) =>
            {
                await Task.Delay(Math.Clamp(ms ?? 1_000, 0, 30_000), cancelacion);
                return Results.Ok(new { estado = "ok" });
            })
            .WithSummary("Tarda los milisegundos que se pidan (hasta 30,000) y responde 200.");

        practica.MapMethods("/error", Metodos, () => Results.Problem(
                detail: "Error del servicio de práctica (de mentira).", statusCode: StatusCodes.Status500InternalServerError))
            .WithSummary("Siempre responde 500.");
        return app;
    }
}
