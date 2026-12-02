namespace Cronista.Core.Tareas;

/// <summary>Qué hacer cuando llega la hora de una ocurrencia y la anterior sigue activa.</summary>
public enum PoliticaDeTraslape
{
    /// <summary>No ejecutar la nueva: queda en el historial como omitida, con su motivo.</summary>
    Omitir,

    /// <summary>Ejecutarla también, hasta el máximo de ejecuciones activas por tarea.</summary>
    Permitir,
}

/// <summary>Qué hacer con las ocurrencias que cayeron mientras el servicio estaba apagado.</summary>
public enum PoliticaDeOcurrenciasPerdidas
{
    /// <summary>Ejecutar una sola vez, con la hora de la primera que se perdió, y saltar las demás.</summary>
    EjecutarUna,

    /// <summary>No ejecutar ninguna: queda una ejecución omitida que dice cuántas se perdieron.</summary>
    Omitir,
}
