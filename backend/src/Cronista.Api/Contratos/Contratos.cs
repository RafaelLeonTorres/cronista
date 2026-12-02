using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Cronista.Datos.Lectura;
using Cronista.Datos.Modelo;

namespace Cronista.Api.Contratos;

/// <summary>Lo que se envía para crear una tarea o reemplazar una (con la <c>version</c> que se leyó).</summary>
/// <param name="Reintentos">Si falta, la política de siempre: tres intentos con espera exponencial.</param>
/// <param name="Activa">Solo al crear: si empieza activa (por omisión, sí).</param>
/// <param name="Version">Solo al reemplazar: la versión de la tarea que se leyó; si ya cambió, no se guarda.</param>
public sealed record SolicitudDeTarea(
    string? Nombre,
    string? Descripcion,
    string? Tipo,
    JsonElement Parametros,
    Programacion? Programacion,
    PoliticaDeReintentos? Reintentos,
    PoliticaDeTraslape? Traslape,
    PoliticaDeOcurrenciasPerdidas? OcurrenciasPerdidas,
    int? TiempoLimiteSegundos,
    bool? Activa,
    int? Version)
{
    public DefinicionDeTarea ADefinicion() =>
        new(
            Nombre ?? "",
            Descripcion,
            Tipo ?? "",
            Parametros,
            Programacion!,
            Reintentos ?? new PoliticaDeReintentos(),
            Traslape ?? PoliticaDeTraslape.Omitir,
            OcurrenciasPerdidas ?? PoliticaDeOcurrenciasPerdidas.EjecutarUna,
            TiempoLimiteSegundos ?? LimitesDeTarea.TiempoLimitePorOmisionSegundos);
}

/// <summary>Una tarea completa.</summary>
public sealed record TareaDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    string Tipo,
    JsonElement Parametros,
    Programacion Programacion,
    string ProgramacionEnPalabras,
    PoliticaDeReintentos Reintentos,
    PoliticaDeTraslape Traslape,
    PoliticaDeOcurrenciasPerdidas OcurrenciasPerdidas,
    int TiempoLimiteSegundos,
    bool Activa,
    bool EsDelSistema,
    DateTimeOffset? ProximaEjecucion,
    DateTimeOffset CreadaEn,
    DateTimeOffset ActualizadaEn,
    int Version)
{
    public static TareaDto De(TareaEntidad t) =>
        new(t.Id, t.Nombre, t.Descripcion, t.Tipo, t.Parametros, t.Programacion, t.Programacion.Describir(), t.Reintentos, t.Traslape,
            t.OcurrenciasPerdidas, t.TiempoLimiteSegundos, t.Activa, t.EsDelSistema, t.ProximaEjecucion, t.CreadaEn, t.ActualizadaEn, t.Version);
}

/// <summary>Una tarea en la lista, con su última ejecución y su éxito de los últimos siete días.</summary>
public sealed record TareaResumenDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    string Tipo,
    Programacion Programacion,
    string ProgramacionEnPalabras,
    bool Activa,
    bool EsDelSistema,
    DateTimeOffset? ProximaEjecucion,
    int Version,
    UltimaEjecucion? Ultima,
    int Exitosas7Dias,
    int Terminadas7Dias)
{
    public static TareaResumenDto De(TareaResumen t) =>
        new(t.Id, t.Nombre, t.Descripcion, t.Tipo, t.Programacion, t.Programacion.Describir(), t.Activa, t.EsDelSistema, t.ProximaEjecucion,
            t.Version, t.Ultima, t.Exitosas7Dias, t.Terminadas7Dias);
}

/// <summary>Lo que contesta "Ejecutar ahora".</summary>
public sealed record EjecucionCreadaDto(Guid Id, Guid TareaId, EstadoDeEjecucion Estado, OrigenDeEjecucion Origen);

/// <summary>Una ejecución con sus intentos y lo que se puede hacer con ella en el estado en que está.</summary>
public sealed record EjecucionDetalleDto(
    EjecucionResumen Ejecucion,
    PoliticaDeReintentos Reintentos,
    int TiempoLimiteSegundos,
    bool CancelacionSolicitada,
    IReadOnlyList<IntentoDetalle> Intentos,
    DateTimeOffset? SiguienteIntentoEn,
    bool PuedeReintentar,
    bool PuedeAdelantar,
    bool PuedeCancelar)
{
    public static EjecucionDetalleDto De(EjecucionDetalle d)
    {
        var estado = d.Ejecucion.Estado;
        return new EjecucionDetalleDto(
            d.Ejecucion,
            d.Reintentos,
            d.TiempoLimiteSegundos,
            d.CancelacionSolicitada,
            d.Intentos,
            estado == EstadoDeEjecucion.EsperandoReintento ? d.Ejecucion.DisponibleDesde : null,
            PuedeReintentar: estado is EstadoDeEjecucion.Fallida or EstadoDeEjecucion.Cancelada,
            PuedeAdelantar: estado == EstadoDeEjecucion.EsperandoReintento,
            PuedeCancelar: !d.CancelacionSolicitada
                && estado is EstadoDeEjecucion.Pendiente or EstadoDeEjecucion.EnCurso or EstadoDeEjecucion.EsperandoReintento);
    }
}

public sealed record SolicitudDePreviaDeProgramacion(Programacion? Programacion, int? Cantidad, DateTimeOffset? Desde);

/// <summary>Cómo quedaría una programación: en palabras y con sus próximas ocurrencias. Si no es válida, dice por qué.</summary>
public sealed record PreviaDeProgramacion(bool Valida, IReadOnlyList<ErrorDeCampo> Errores, string? Descripcion, IReadOnlyList<DateTimeOffset> Proximas);

public sealed record SolicitudDePreviaDeReintentos(PoliticaDeReintentos? Reintentos);

/// <summary>Lo que se espera después del fallo número <paramref name="DespuesDelFallo"/>, con el rango que puede dar el jitter.</summary>
public sealed record EsperaDeReintento(int DespuesDelFallo, double BaseSegundos, double MinimaSegundos, double MaximaSegundos);

public sealed record PreviaDeReintentos(bool Valida, IReadOnlyList<ErrorDeCampo> Errores, IReadOnlyList<EsperaDeReintento> Esperas);
