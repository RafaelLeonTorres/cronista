using Cronista.Datos.Lectura;
using Npgsql;

namespace Cronista.Api.Endpoints;

internal static class EndpointsDelPanel
{
    public static IEndpointRouteBuilder MapPanel(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", Salud)
            .WithTags("Salud")
            .WithSummary("Responde ok cuando la API ya arrancó, migró la base de datos y llega a ella.");

        var panel = app.MapGroup("/api/panel").WithTags("Panel");
        panel.MapGet("/resumen", async (int? horas, LectorDelPanel lector, CancellationToken cancelacion) =>
                Results.Ok(await lector.ResumenAsync(horas ?? 24, cancelacion)))
            .WithSummary("Los indicadores de las últimas horas: lo que corre ahora, lo que terminó, el éxito y la duración mediana y p95.");
        panel.MapGet("/serie", async (int? horas, LectorDelPanel lector, CancellationToken cancelacion) =>
                Results.Ok(await lector.SerieAsync(horas ?? 24, cancelacion)))
            .WithSummary("Las ejecuciones que terminaron en cada franja de tiempo, por estado, para la gráfica.");
        panel.MapGet("/trabajadores", async (LectorDelPanel lector, CancellationToken cancelacion) =>
                Results.Ok(await lector.TrabajadoresAsync(cancelacion)))
            .WithSummary("Las instancias del trabajador de las últimas 24 horas y su último latido.");
        panel.MapGet("/proximas", async (int? cantidad, LectorDelPanel lector, CancellationToken cancelacion) =>
                Results.Ok(await lector.ProximasAsync(cantidad ?? 8, cancelacion)))
            .WithSummary("Las tareas que se van a ejecutar primero.");
        return app;
    }

    private static async Task<IResult> Salud(NpgsqlDataSource datos, CancellationToken cancelacion)
    {
        await using var comando = datos.CreateCommand("SELECT 1");
        await comando.ExecuteScalarAsync(cancelacion);
        return Results.Ok(new { estado = "ok" });
    }
}
