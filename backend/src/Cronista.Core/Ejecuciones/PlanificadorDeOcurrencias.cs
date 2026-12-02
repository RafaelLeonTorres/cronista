using System.Globalization;
using Cronista.Core.Programaciones;
using Cronista.Core.Tareas;

namespace Cronista.Core.Ejecuciones;

/// <summary>Una tarea cuya hora ya llegó, con lo que el planificador necesita saber de ella.</summary>
/// <param name="EjecucionesActivas">Cuántas ejecuciones de esta tarea están pendientes, en curso o esperando un reintento.</param>
public sealed record TareaPorPlanificar(
    Guid Id,
    Programacion Programacion,
    DateTimeOffset ProximaEjecucion,
    PoliticaDeTraslape Traslape,
    PoliticaDeOcurrenciasPerdidas OcurrenciasPerdidas,
    int EjecucionesActivas);

/// <summary>Una ocurrencia que hay que registrar: para ejecutarse o, si <see cref="Omitida"/>, como constancia de que no se ejecutó.</summary>
/// <param name="Mensaje">El motivo de una omisión o una nota ("se ejecuta con retraso") que se guarda en la ejecución.</param>
public sealed record OcurrenciaPlanificada(DateTimeOffset ProgramadaPara, bool Omitida, string? Mensaje);

/// <summary>Las ocurrencias que hay que crear y la próxima hora de la tarea (<c>null</c> si ya no tiene).</summary>
public sealed record PlanDeOcurrencias(IReadOnlyList<OcurrenciaPlanificada> Ocurrencias, DateTimeOffset? ProximaEjecucion);

/// <summary>
/// Decide, para una tarea cuya hora ya llegó, qué ejecuciones crear: aplica la política de ocurrencias perdidas (si el
/// servicio estuvo apagado) y la de traslape (si la anterior sigue corriendo). Es una función pura: no toca la base de datos
/// ni lee el reloj, así que se prueba con fechas escritas a mano.
/// </summary>
public static class PlanificadorDeOcurrencias
{
    /// <summary>Tras tantas ocurrencias vencidas no se cuentan más: después de un apagón largo, las demás se saltan.</summary>
    public const int OcurrenciasMaximasPorCiclo = 1_000;

    /// <param name="tolerancia">Cuánto retraso se acepta antes de considerar perdida una ocurrencia (el planificador corre cada segundo).</param>
    /// <param name="maximoDeActivas">Cuántas ejecuciones activas puede tener una tarea con traslape permitido.</param>
    public static PlanDeOcurrencias Planificar(
        TareaPorPlanificar tarea, DateTimeOffset ahora, TimeSpan tolerancia, int maximoDeActivas)
    {
        if (tarea.ProximaEjecucion > ahora)
        {
            return new PlanDeOcurrencias([], tarea.ProximaEjecucion);
        }

        // Todas las ocurrencias cuya hora ya llegó, y la primera que queda por delante.
        var vencidas = new List<DateTimeOffset>();
        var hayMas = false;
        DateTimeOffset? siguiente = tarea.ProximaEjecucion;
        while (siguiente is { } hora && hora <= ahora)
        {
            if (vencidas.Count == OcurrenciasMaximasPorCiclo)
            {
                hayMas = true;
                siguiente = tarea.Programacion.Siguiente(ahora);
                break;
            }

            vencidas.Add(hora);
            siguiente = tarea.Programacion.Siguiente(hora);
        }

        var perdidas = vencidas.Where(hora => ahora - hora > tolerancia).ToList();
        var vigentes = vencidas.Where(hora => ahora - hora <= tolerancia).ToList();

        var ocurrencias = new List<OcurrenciaPlanificada>();
        var activas = tarea.EjecucionesActivas;

        void Agregar(DateTimeOffset hora, string? nota)
        {
            if (tarea.Traslape == PoliticaDeTraslape.Omitir && activas > 0)
            {
                ocurrencias.Add(new(hora, true, "La ejecución anterior sigue activa."));
            }
            else if (activas >= maximoDeActivas)
            {
                ocurrencias.Add(new(hora, true,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Ya hay {activas} ejecuciones activas de esta tarea, que es el máximo.")));
            }
            else
            {
                ocurrencias.Add(new(hora, false, nota));
                activas++;
            }
        }

        if (perdidas.Count > 0)
        {
            if (tarea.OcurrenciasPerdidas == PoliticaDeOcurrenciasPerdidas.Omitir)
            {
                ocurrencias.Add(new(perdidas[0], true, MensajeDeOmitidas(perdidas.Count, hayMas)));
            }
            else
            {
                Agregar(perdidas[0], MensajeDeRetraso(perdidas.Count - 1, hayMas));
            }
        }

        foreach (var hora in vigentes)
        {
            Agregar(hora, null);
        }

        return new PlanDeOcurrencias(ocurrencias, siguiente);
    }

    private static string MensajeDeOmitidas(int cantidad, bool hayMas) =>
        hayMas
            ? string.Create(CultureInfo.InvariantCulture,
                $"El servicio estuvo detenido: se omitieron más de {cantidad:N0} ocurrencias.")
            : cantidad == 1
                ? "El servicio estuvo detenido: se omitió 1 ocurrencia."
                : string.Create(CultureInfo.InvariantCulture,
                    $"El servicio estuvo detenido: se omitieron {cantidad:N0} ocurrencias.");

    private static string MensajeDeRetraso(int otras, bool hayMas) =>
        "Se ejecuta con retraso: el servicio estuvo detenido."
        + (hayMas
            ? string.Create(CultureInfo.InvariantCulture, $" Se saltaron más de {otras:N0} ocurrencias.")
            : otras switch
            {
                0 => "",
                1 => " Se saltó 1 ocurrencia más.",
                _ => string.Create(CultureInfo.InvariantCulture, $" Se saltaron {otras:N0} ocurrencias más."),
            });
}
