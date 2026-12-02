using Cronista.Api.Contratos;
using Cronista.Api.Errores;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Datos.Lectura;
using Cronista.Datos.Tareas;

namespace Cronista.Api.Endpoints;

internal static class EndpointsDeEjecuciones
{
    public static IEndpointRouteBuilder MapEjecuciones(this IEndpointRouteBuilder app)
    {
        var ejecuciones = app.MapGroup("/api/ejecuciones").WithTags("Ejecuciones");
        ejecuciones.MapGet("", Listar).WithSummary("El historial de ejecuciones, de la más reciente a la más vieja.");
        ejecuciones.MapGet("/{id:guid}", Obtener).WithSummary("Una ejecución con sus intentos, su salida y lo que se puede hacer con ella.");
        ejecuciones.MapPost("/{id:guid}/reintentar", Reintentar)
            .WithSummary("Reintenta una ejecución fallida o cancelada, con presupuesto nuevo y la configuración actual de su tarea.");
        ejecuciones.MapPost("/{id:guid}/adelantar", Adelantar)
            .WithSummary("\"Reintentar ahora\": adelanta el siguiente intento de una ejecución que está esperándolo.");
        ejecuciones.MapPost("/{id:guid}/cancelar", Cancelar)
            .WithSummary("Cancela una ejecución en cola o esperando un reintento; si está corriendo, se lo pide al trabajador.");
        return app;
    }

    private static async Task<IResult> Listar(
        Guid? tareaId, string? estado, DateTimeOffset? desde, DateTimeOffset? hasta, int? pagina, int? tamano,
        ConsultasDeEjecuciones consultas, CancellationToken cancelacion)
    {
        List<EstadoDeEjecucion>? estados = null;
        if (!string.IsNullOrWhiteSpace(estado))
        {
            estados = [];
            foreach (var texto in estado.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!NombresDeEnum.TryValor<EstadoDeEjecucion>(texto, out var valor))
                {
                    return Problemas.Validacion(
                        "estado", $"«{texto}» no es un estado. Los estados son: {string.Join(", ", NombresDeEnum.Opciones<EstadoDeEjecucion>())}.");
                }

                estados.Add(valor);
            }
        }

        var resultado = await consultas.ListarAsync(
            new FiltroDeEjecuciones(tareaId, estados, desde, hasta, pagina ?? 1, tamano ?? 25), cancelacion);
        return Results.Ok(resultado);
    }

    private static async Task<IResult> Obtener(Guid id, ConsultasDeEjecuciones consultas, CancellationToken cancelacion) =>
        await consultas.ObtenerAsync(id, cancelacion) is { } detalle ? Results.Ok(EjecucionDetalleDto.De(detalle)) : NoExiste;

    private static Task<IResult> Reintentar(Guid id, AccionesDeEjecuciones acciones, CancellationToken cancelacion) =>
        Responder(acciones.ReintentarAsync(id, cancelacion), "Solo se reintentan las ejecuciones fallidas o canceladas");

    private static Task<IResult> Adelantar(Guid id, AccionesDeEjecuciones acciones, CancellationToken cancelacion) =>
        Responder(acciones.AdelantarAsync(id, cancelacion), "Solo se adelanta una ejecución que está esperando su reintento");

    private static Task<IResult> Cancelar(Guid id, AccionesDeEjecuciones acciones, CancellationToken cancelacion) =>
        Responder(acciones.CancelarAsync(id, cancelacion), "Solo se cancela lo que está en cola, esperando un reintento o corriendo");

    private static async Task<IResult> Responder(Task<RespuestaDeAccion> accion, string regla)
    {
        var respuesta = await accion;
        return respuesta.Resultado switch
        {
            ResultadoDeAccion.Hecho => Results.NoContent(),
            ResultadoDeAccion.PedidaAlTrabajador => Results.Accepted(),
            ResultadoDeAccion.NoPermitida => Problemas.NoSePuede($"{regla}; esta está {Texto(respuesta.EstadoActual)}."),
            _ => NoExiste,
        };
    }

    private static string Texto(EstadoDeEjecucion? estado) =>
        estado is { } e ? NombresDeEnum.Texto(e).Replace('_', ' ') : "en un estado desconocido";

    private static IResult NoExiste => Problemas.NoEncontrado("No existe esa ejecución. Puede que el historial ya la haya purgado.");
}
