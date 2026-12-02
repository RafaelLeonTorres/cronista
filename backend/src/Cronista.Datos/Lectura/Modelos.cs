using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;

namespace Cronista.Datos.Lectura;

/// <summary>Una página de resultados.</summary>
public sealed record Pagina<T>(int Total, int NumeroDePagina, int Tamano, IReadOnlyList<T> Elementos);

/// <summary>La última ejecución de una tarea, para la lista.</summary>
public sealed record UltimaEjecucion(Guid Id, EstadoDeEjecucion Estado, DateTimeOffset ProgramadaPara, DateTimeOffset? TerminadaEn, int? DuracionMs);

/// <summary>Una tarea en la lista, con su última ejecución y cómo le fue en los últimos siete días.</summary>
public sealed record TareaResumen(
    Guid Id,
    string Nombre,
    string? Descripcion,
    string Tipo,
    Programacion Programacion,
    bool Activa,
    bool EsDelSistema,
    DateTimeOffset? ProximaEjecucion,
    int Version,
    UltimaEjecucion? Ultima,
    int Exitosas7Dias,
    int Terminadas7Dias);

/// <summary>Los filtros de la lista de tareas.</summary>
public sealed record FiltroDeTareas(string? Texto = null, string? Tipo = null, bool? Activa = null, int Pagina = 1, int Tamano = 25);

/// <summary>Una ejecución en una lista.</summary>
public sealed record EjecucionResumen(
    Guid Id,
    Guid TareaId,
    string TareaNombre,
    string Tipo,
    EstadoDeEjecucion Estado,
    OrigenDeEjecucion Origen,
    DateTimeOffset ProgramadaPara,
    DateTimeOffset CreadaEn,
    DateTimeOffset? IniciadaEn,
    DateTimeOffset? TerminadaEn,
    int IntentosHechos,
    int IntentosMaximos,
    int Fallos,
    DateTimeOffset DisponibleDesde,
    string? Mensaje,
    string? Nota,
    string? TrabajadorId,
    int? DuracionMs);

/// <summary>Cada vez que se corrió una ejecución, con su salida.</summary>
public sealed record IntentoDetalle(
    int Numero,
    DateTimeOffset IniciadoEn,
    DateTimeOffset? TerminadoEn,
    EstadoDeIntento Estado,
    string TrabajadorId,
    string? Error,
    string Salida,
    int? DuracionMs);

/// <summary>Una ejecución completa: lo que hay que correr, sus intentos y qué se puede hacer con ella ahora.</summary>
public sealed record EjecucionDetalle(
    EjecucionResumen Ejecucion,
    string Tipo,
    PoliticaDeReintentos Reintentos,
    int TiempoLimiteSegundos,
    bool CancelacionSolicitada,
    IReadOnlyList<IntentoDetalle> Intentos);

/// <summary>Los filtros del historial de ejecuciones.</summary>
public sealed record FiltroDeEjecuciones(
    Guid? TareaId = null,
    IReadOnlyList<EstadoDeEjecucion>? Estados = null,
    DateTimeOffset? Desde = null,
    DateTimeOffset? Hasta = null,
    int Pagina = 1,
    int Tamano = 25);

/// <summary>Lo que se ve en los indicadores del panel.</summary>
public sealed record ResumenDelPanel(
    int Horas,
    int EnCurso,
    int EnCola,
    int Reintentando,
    int Exitosas,
    int Fallidas,
    int Canceladas,
    int Omitidas,
    double? PorcentajeDeExito,
    int Intentos,
    int IntentosFallidos,
    double? DuracionMedianaMs,
    double? DuracionP95Ms,
    int TareasActivas,
    int TareasPausadas,
    int TrabajadoresVivos);

/// <summary>Cuántas ejecuciones terminaron en una franja de tiempo, por estado.</summary>
public sealed record PuntoDeLaSerie(DateTimeOffset Inicio, int Exitosas, int Fallidas, int Canceladas, int Omitidas);

public sealed record SerieDelPanel(DateTimeOffset Desde, DateTimeOffset Hasta, int CubetaSegundos, IReadOnlyList<PuntoDeLaSerie> Puntos);

/// <summary>Una instancia del trabajador tal como la ve el panel.</summary>
public sealed record TrabajadorEnElPanel(
    string Id,
    string Host,
    string Version,
    int Capacidad,
    int EnCurso,
    DateTimeOffset IniciadoEn,
    DateTimeOffset UltimoLatido,
    DateTimeOffset? DetenidoEn,
    bool Vivo);

/// <summary>Una tarea que se va a ejecutar pronto.</summary>
public sealed record ProximaDelPanel(Guid TareaId, string Nombre, string Tipo, DateTimeOffset ProximaEjecucion);
