using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Cronista.Api.Eventos;
using Cronista.Api.Errores;

namespace Cronista.Api.Endpoints;

internal static class EndpointsDeEventos
{
    private static readonly TimeSpan CadaCuantoSeAvisaQueSigueVivo = TimeSpan.FromSeconds(15);

    public static IEndpointRouteBuilder MapEventos(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/eventos", Eventos)
            .WithTags("Eventos")
            .WithSummary("Eventos del servidor (SSE): avisos de que cambiaron las ejecuciones, las tareas o los trabajadores. No llevan datos, solo qué cambió.");
        return app;
    }

    private static IResult Eventos(ConcentradorDeEventos concentrador, HttpContext http, CancellationToken cancelacion)
    {
        var suscripcion = concentrador.Suscribir();
        if (suscripcion is null)
        {
            http.Response.Headers.RetryAfter = "5";
            return Results.Problem(
                detail: "Hay demasiadas conexiones de eventos abiertas. Cierra alguna pestaña del panel o espera unos segundos.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        http.Response.Headers.CacheControl = "no-store";
        // nginx no debe guardar los avisos en un búfer: tienen que llegar al navegador en el momento.
        http.Response.Headers["X-Accel-Buffering"] = "no";
        return TypedResults.ServerSentEvents(Flujo(suscripcion, cancelacion));
    }

    private static async IAsyncEnumerable<SseItem<string>> Flujo(SuscripcionDeEventos suscripcion, [EnumeratorCancellation] CancellationToken cancelacion)
    {
        using (suscripcion)
        {
            // Lo primero que recibe el navegador: la conexión está lista (y puede leer todo, por si se perdió algo).
            yield return new SseItem<string>("{}", "listo");

            while (!cancelacion.IsCancellationRequested)
            {
                var respuesta = await EsperarAsync(suscripcion.Lector, cancelacion);
                if (respuesta == Espera.Cerrada)
                {
                    yield break;
                }

                if (respuesta == Espera.NadaNuevo)
                {
                    // Un evento de vez en cuando mantiene viva la conexión a través de nginx y de los intermediarios.
                    yield return new SseItem<string>("{}", "latido");
                    continue;
                }

                while (suscripcion.Lector.TryRead(out var evento))
                {
                    yield return new SseItem<string>(evento.Datos, evento.Tipo);
                }
            }
        }
    }

    private enum Espera
    {
        HayEventos,
        NadaNuevo,
        Cerrada,
    }

    private static async Task<Espera> EsperarAsync(ChannelReader<EventoDelPanel> lector, CancellationToken cancelacion)
    {
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        plazo.CancelAfter(CadaCuantoSeAvisaQueSigueVivo);
        try
        {
            return await lector.WaitToReadAsync(plazo.Token) ? Espera.HayEventos : Espera.Cerrada;
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            return Espera.NadaNuevo;
        }
        catch (OperationCanceledException)
        {
            return Espera.Cerrada;
        }
    }
}
