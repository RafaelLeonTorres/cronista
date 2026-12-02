using Cronista.Api.Contratos;
using Cronista.Api.Errores;
using Cronista.Api.Seguridad;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Cronista.Datos.Lectura;
using Cronista.Datos.Modelo;
using Cronista.Datos.Tareas;
using Microsoft.Extensions.Options;

namespace Cronista.Api.Endpoints;

internal static class EndpointsDeTareas
{
    public static IEndpointRouteBuilder MapTareas(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/tipos", (CatalogoDeManejadores catalogo) => catalogo.Todos.Select(manejador => manejador.Descripcion))
            .WithTags("Tipos")
            .WithSummary("Los tipos de tarea, con sus campos y un ejemplo de parámetros de cada uno.");

        api.MapPost("/programaciones/vista-previa", VistaPreviaDeProgramacion)
            .WithTags("Vistas previas")
            .WithSummary("Una programación en palabras y sus próximas ocurrencias (o por qué no es válida).");
        api.MapPost("/reintentos/vista-previa", VistaPreviaDeReintentos)
            .WithTags("Vistas previas")
            .WithSummary("La espera de cada intento de una política de reintentos, con el rango del jitter.");

        var tareas = api.MapGroup("/tareas").WithTags("Tareas");
        tareas.MapGet("", Listar).WithSummary("Las tareas, con su última ejecución y su éxito de siete días.");
        tareas.MapPost("", Crear).WithSummary("Crea una tarea.");
        tareas.MapGet("/{id:guid}", Obtener).WithSummary("Una tarea.");
        tareas.MapPut("/{id:guid}", Reemplazar).WithSummary("Reemplaza una tarea. Lleva la versión que se leyó; si ya cambió, responde 409.");
        tareas.MapDelete("/{id:guid}", Borrar).WithSummary("Borra una tarea con todo su historial.");
        tareas.MapPost("/{id:guid}/pausar", Pausar).WithSummary("Detiene su planificación (lo que ya está en cola sigue).");
        tareas.MapPost("/{id:guid}/reanudar", Reanudar).WithSummary("Reanuda su planificación desde ahora.");
        tareas.MapPost("/{id:guid}/ejecutar", EjecutarAhora).WithSummary("\"Ejecutar ahora\": crea una ejecución manual.");
        return app;
    }

    private static async Task<IResult> Listar(
        string? q, string? tipo, string? estado, int? pagina, int? tamano, LectorDelPanel lector, CancellationToken cancelacion)
    {
        bool? activa = null;
        if (!string.IsNullOrWhiteSpace(estado))
        {
            activa = estado.Trim().ToLowerInvariant() switch
            {
                "activa" or "activas" => true,
                "pausada" or "pausadas" => false,
                _ => null,
            };
            if (activa is null)
            {
                return Problemas.Validacion("estado", "El estado es «activa» o «pausada».");
            }
        }

        var resultado = await lector.TareasAsync(new FiltroDeTareas(q, tipo, activa, pagina ?? 1, tamano ?? 25), cancelacion);
        return Results.Ok(new Pagina<TareaResumenDto>(
            resultado.Total, resultado.NumeroDePagina, resultado.Tamano, [.. resultado.Elementos.Select(TareaResumenDto.De)]));
    }

    private static async Task<IResult> Obtener(Guid id, RepositorioDeTareas repositorio, CancellationToken cancelacion) =>
        await repositorio.ObtenerAsync(id, cancelacion) is { } tarea ? Results.Ok(TareaDto.De(tarea)) : NoExiste;

    private static async Task<IResult> Crear(
        SolicitudDeTarea solicitud,
        ValidadorDeTarea validador,
        RepositorioDeTareas repositorio,
        IOptions<LimitesOptions> limites,
        TimeProvider reloj,
        CancellationToken cancelacion)
    {
        var definicion = solicitud.ADefinicion();
        var errores = Errores(validador, definicion, reloj.GetUtcNow(), actual: null);
        if (errores.Count > 0)
        {
            return Problemas.Validacion(errores);
        }

        if (await repositorio.ContarAsync(cancelacion) >= limites.Value.Tareas)
        {
            return Problemas.NoSePuede($"Ya hay {limites.Value.Tareas} tareas, que es el máximo. Borra alguna antes de crear otra.");
        }

        return await repositorio.CrearAsync(definicion, solicitud.Activa ?? true, cancelacion) switch
        {
            ResultadoDeTarea.Guardada guardada => Results.Created($"/api/tareas/{guardada.Tarea.Id}", TareaDto.De(guardada.Tarea)),
            ResultadoDeTarea.NombreRepetido => NombreRepetido,
            var otro => throw new InvalidOperationException($"Resultado inesperado al crear: {otro}"),
        };
    }

    private static async Task<IResult> Reemplazar(
        Guid id,
        SolicitudDeTarea solicitud,
        ValidadorDeTarea validador,
        RepositorioDeTareas repositorio,
        TimeProvider reloj,
        CancellationToken cancelacion)
    {
        if (solicitud.Version is not { } version)
        {
            return Problemas.Validacion("version", "Falta la versión de la tarea que editas: la que leíste al abrirla.");
        }

        var actual = await repositorio.ObtenerAsync(id, cancelacion);
        if (actual is null)
        {
            return NoExiste;
        }

        var definicion = solicitud.ADefinicion();
        var errores = Errores(validador, definicion, reloj.GetUtcNow(), actual);
        if (errores.Count > 0)
        {
            return Problemas.Validacion(errores);
        }

        return await repositorio.ReemplazarAsync(id, definicion, version, cancelacion) switch
        {
            ResultadoDeTarea.Guardada guardada => Results.Ok(TareaDto.De(guardada.Tarea)),
            ResultadoDeTarea.NoExiste => NoExiste,
            ResultadoDeTarea.VersionDistinta => Problemas.Conflicto("La tarea cambió mientras la editabas. Ábrela de nuevo para ver los cambios y vuelve a hacer los tuyos."),
            ResultadoDeTarea.NombreRepetido => NombreRepetido,
            ResultadoDeTarea.NoPermitido noPermitido => Problemas.NoSePuede(noPermitido.Motivo),
            var otro => throw new InvalidOperationException($"Resultado inesperado al reemplazar: {otro}"),
        };
    }

    private static async Task<IResult> Borrar(Guid id, RepositorioDeTareas repositorio, CancellationToken cancelacion) =>
        await repositorio.BorrarAsync(id, cancelacion) switch
        {
            ResultadoDeTarea.Guardada => Results.NoContent(),
            ResultadoDeTarea.NoPermitido noPermitido => Problemas.NoSePuede(noPermitido.Motivo),
            _ => NoExiste,
        };

    private static Task<IResult> Pausar(Guid id, RepositorioDeTareas repositorio, CancellationToken cancelacion) =>
        CambiarActiva(id, activa: false, repositorio, cancelacion);

    private static Task<IResult> Reanudar(Guid id, RepositorioDeTareas repositorio, CancellationToken cancelacion) =>
        CambiarActiva(id, activa: true, repositorio, cancelacion);

    private static async Task<IResult> CambiarActiva(Guid id, bool activa, RepositorioDeTareas repositorio, CancellationToken cancelacion) =>
        await repositorio.CambiarActivaAsync(id, activa, cancelacion) is ResultadoDeTarea.Guardada guardada ? Results.Ok(TareaDto.De(guardada.Tarea)) : NoExiste;

    private static async Task<IResult> EjecutarAhora(
        Guid id, RepositorioDeTareas repositorio, IOptions<LimitesOptions> limites, CancellationToken cancelacion) =>
        await repositorio.EjecutarAhoraAsync(id, limites.Value.ActivasPorTarea, cancelacion) switch
        {
            ResultadoDeEjecutarAhora.Creada creada => Results.Accepted(
                $"/api/ejecuciones/{creada.Ejecucion.Id}",
                new EjecucionCreadaDto(creada.Ejecucion.Id, creada.Ejecucion.TareaId, creada.Ejecucion.Estado, creada.Ejecucion.Origen)),
            ResultadoDeEjecutarAhora.DemasiadasActivas demasiadas => Problemas.NoSePuede(
                $"Esta tarea ya tiene {demasiadas.Activas} ejecuciones activas, que es el máximo. Espera a que terminen o cancela alguna."),
            _ => NoExiste,
        };

    private static IResult VistaPreviaDeProgramacion(SolicitudDePreviaDeProgramacion solicitud, TimeProvider reloj)
    {
        var ahora = reloj.GetUtcNow();
        if (solicitud.Programacion is null)
        {
            return Results.Ok(new PreviaDeProgramacion(false, [new("programacion", "Falta la programación.")], null, []));
        }

        var errores = ErroresDeProgramacion(solicitud.Programacion, ahora, actual: null);
        if (errores.Count > 0)
        {
            return Results.Ok(new PreviaDeProgramacion(false, errores, null, []));
        }

        var cantidad = Math.Clamp(solicitud.Cantidad ?? 5, 1, 20);
        return Results.Ok(new PreviaDeProgramacion(
            true, [], solicitud.Programacion.Describir(), solicitud.Programacion.Proximas(solicitud.Desde ?? ahora, cantidad)));
    }

    private static IResult VistaPreviaDeReintentos(SolicitudDePreviaDeReintentos solicitud)
    {
        var politica = solicitud.Reintentos ?? new PoliticaDeReintentos();
        var errores = politica.Validar();
        if (errores.Count > 0)
        {
            return Results.Ok(new PreviaDeReintentos(false, errores, []));
        }

        var esperas = Enumerable.Range(1, politica.MaximoDeIntentos - 1)
            .Select(fallo =>
            {
                var (minima, maxima) = CalculadoraDeEspera.Rango(politica, fallo);
                return new EsperaDeReintento(fallo, CalculadoraDeEspera.Base(politica, fallo).TotalSeconds, minima.TotalSeconds, maxima.TotalSeconds);
            })
            .ToList();
        return Results.Ok(new PreviaDeReintentos(true, [], esperas));
    }

    private static List<ErrorDeCampo> Errores(ValidadorDeTarea validador, DefinicionDeTarea definicion, DateTimeOffset ahora, TareaEntidad? actual)
    {
        var errores = validador.Validar(definicion).ToList();
        if (ErrorDeFecha(definicion.Programacion, ahora, actual) is { } errorDeFecha)
        {
            errores.Add(errorDeFecha);
        }

        return errores;
    }

    private static List<ErrorDeCampo> ErroresDeProgramacion(Programacion programacion, DateTimeOffset ahora, TareaEntidad? actual)
    {
        var errores = programacion.Validar().ToList();
        if (ErrorDeFecha(programacion, ahora, actual) is { } errorDeFecha)
        {
            errores.Add(errorDeFecha);
        }

        return errores;
    }

    /// <summary>La fecha de una tarea de una sola vez tiene que estar por delante, salvo que no se esté cambiando (una que ya corrió se puede editar).</summary>
    private static ErrorDeCampo? ErrorDeFecha(Programacion? programacion, DateTimeOffset ahora, TareaEntidad? actual) =>
        programacion is ProgramacionUnaVez { En: var en } && en <= ahora && (actual is null || actual.Programacion != programacion)
            ? new ErrorDeCampo("programacion.en", "La fecha ya pasó: elige un momento en el futuro.")
            : null;

    private static IResult NoExiste => Problemas.NoEncontrado("No existe esa tarea. Puede que ya la hayan borrado.");

    private static IResult NombreRepetido => Problemas.Conflicto("nombre", "Ya existe una tarea con ese nombre.");
}
