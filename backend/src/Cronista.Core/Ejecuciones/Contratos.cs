using System.Text.Json;
using Cronista.Core.Reintentos;

namespace Cronista.Core.Ejecuciones;

/// <summary>Una ejecución que un trabajador acaba de tomar, con todo lo que necesita para correr un intento.</summary>
/// <param name="Intento">El número de este intento, desde 1; sigue creciendo aunque se reintente a mano.</param>
/// <param name="Fallos">Los fallos que llevaba antes de este intento.</param>
/// <param name="IntentosMaximos">Los intentos que permite la política con la que nació la ejecución.</param>
public sealed record EjecucionReclamada(
    Guid EjecucionId,
    Guid TareaId,
    string NombreDeTarea,
    string Tipo,
    JsonElement Parametros,
    int Intento,
    int Fallos,
    int IntentosMaximos,
    PoliticaDeReintentos Reintentos,
    int TiempoLimiteSegundos,
    DateTimeOffset ProgramadaPara);

/// <summary>La respuesta a un latido: si el trabajador sigue siendo dueño del intento y si alguien pidió cancelarlo.</summary>
public sealed record LatidoDeEjecucion(bool Vigente, bool CancelacionSolicitada);

/// <summary>Una ejecución en curso cuyo arrendamiento venció: su trabajador murió o quedó aislado.</summary>
public sealed record EjecucionHuerfana(
    Guid EjecucionId,
    Guid TareaId,
    int Intento,
    int Fallos,
    int IntentosMaximos,
    PoliticaDeReintentos Reintentos,
    string? TrabajadorId);

/// <summary>Cómo terminó el intento desde el punto de vista de la ejecución.</summary>
public enum ResultadoDelIntento
{
    /// <summary>Salió bien: la ejecución queda exitosa.</summary>
    Exito,

    /// <summary>Falló: la <see cref="TerminoDeIntento.Decision"/> dice si se reintenta o se rinde.</summary>
    Fallo,

    /// <summary>Alguien lo canceló: la ejecución queda cancelada.</summary>
    Cancelado,

    /// <summary>El trabajador se apaga: la ejecución vuelve a la cola sin gastar un intento.</summary>
    Devuelto,
}

/// <summary>Lo que se escribe cuando un trabajador termina (o suelta) un intento.</summary>
/// <param name="EstadoDelIntento">Cómo se anota el intento (<c>exitoso</c>, <c>fallido</c>, <c>tiempo_agotado</c>...).</param>
/// <param name="Decision">Solo con <see cref="ResultadoDelIntento.Fallo"/>.</param>
public sealed record TerminoDeIntento(
    Guid EjecucionId,
    int Intento,
    string TrabajadorId,
    DateTimeOffset Cuando,
    ResultadoDelIntento Resultado,
    EstadoDeIntento EstadoDelIntento,
    string Salida,
    TimeSpan Duracion,
    string? Error,
    DecisionDeFallo? Decision);

/// <summary>La cola de ejecuciones, desde el punto de vista de un trabajador que las toma y las corre.</summary>
public interface IColaDeEjecuciones
{
    /// <summary>
    /// Toma hasta <paramref name="cantidad"/> ejecuciones disponibles (<c>pendiente</c>, o <c>esperando_reintento</c> cuya
    /// hora llegó), las pone en curso con un arrendamiento de <paramref name="arriendo"/> y registra el intento. Dos
    /// trabajadores nunca reciben la misma.
    /// </summary>
    Task<IReadOnlyList<EjecucionReclamada>> ReclamarAsync(
        string trabajadorId, int cantidad, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion);

    /// <summary>Renueva el arrendamiento de un intento. Si ya no es del trabajador, <see cref="LatidoDeEjecucion.Vigente"/> es <c>false</c>.</summary>
    Task<LatidoDeEjecucion> RenovarAsync(
        Guid ejecucionId, int intento, string trabajadorId, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion);

    /// <summary>
    /// Cierra el intento y mueve la ejecución. Solo lo logra quien sigue siendo dueño del intento (cercado): devuelve
    /// <c>false</c> si otro ya lo recuperó, y entonces el resultado se descarta.
    /// </summary>
    Task<bool> TerminarAsync(TerminoDeIntento termino, CancellationToken cancelacion);

    /// <summary>
    /// Busca las ejecuciones en curso con el arrendamiento vencido, cierra su intento como interrumpido y aplica lo que
    /// decida <paramref name="decidir"/> (cuenta como un fallo). Devuelve cuántas recuperó.
    /// </summary>
    Task<int> RecuperarVencidasAsync(
        DateTimeOffset ahora, Func<EjecucionHuerfana, DecisionDeFallo> decidir, int lote, CancellationToken cancelacion);
}

/// <summary>Las tareas cuya hora ya llegó, desde el punto de vista del planificador.</summary>
public interface IPlanificacion
{
    /// <summary>
    /// Toma las tareas vencidas (sin esperar a las que otro planificador tiene bloqueadas), crea las ejecuciones que decida
    /// <paramref name="planificar"/> y deja a cada tarea con su próxima hora. Devuelve cuántas tareas planificó.
    /// </summary>
    Task<int> PlanificarAsync(
        DateTimeOffset ahora, int lote, Func<TareaPorPlanificar, PlanDeOcurrencias> planificar, CancellationToken cancelacion);
}

/// <summary>Una instancia del trabajador, tal como se anota en la base de datos.</summary>
public sealed record InstanciaDeTrabajador(
    string Id,
    string Host,
    string Version,
    int Capacidad,
    int EnCurso,
    DateTimeOffset IniciadoEn);

/// <summary>Dónde anotan su latido los trabajadores, para que el panel sepa cuántos hay vivos.</summary>
public interface IRegistroDeTrabajadores
{
    Task LatirAsync(InstanciaDeTrabajador instancia, DateTimeOffset ahora, CancellationToken cancelacion);

    Task DetenerAsync(string id, DateTimeOffset ahora, CancellationToken cancelacion);
}
