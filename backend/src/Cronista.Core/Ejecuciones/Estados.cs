namespace Cronista.Core.Ejecuciones;

/// <summary>
/// En qué va una ejecución, que es una ocurrencia de una tarea. Se guarda y se muestra en snake_case
/// (<c>esperando_reintento</c>).
/// </summary>
public enum EstadoDeEjecucion
{
    /// <summary>Lista para que un trabajador la reclame.</summary>
    Pendiente,

    /// <summary>Un trabajador la está corriendo (con un arrendamiento que renueva un latido).</summary>
    EnCurso,

    /// <summary>Un intento falló y queda otro anotado para una hora futura.</summary>
    EsperandoReintento,

    Exitosa,

    /// <summary>Se agotaron los intentos o el error era permanente.</summary>
    Fallida,

    Cancelada,

    /// <summary>No se ejecutó a propósito: la anterior seguía activa o el servicio estuvo apagado.</summary>
    Omitida,
}

/// <summary>Cómo terminó una vez que se corrió una ejecución.</summary>
public enum EstadoDeIntento
{
    EnCurso,
    Exitoso,
    Fallido,
    TiempoAgotado,

    /// <summary>El trabajador se apagó o murió a media ejecución.</summary>
    Interrumpido,

    Cancelado,
}

/// <summary>De dónde salió una ejecución.</summary>
public enum OrigenDeEjecucion
{
    /// <summary>La planificó el reloj, según la programación de la tarea.</summary>
    Programada,

    /// <summary>Alguien pulsó "Ejecutar ahora".</summary>
    Manual,

    /// <summary>Historial inventado que se carga para que el panel no esté vacío.</summary>
    Ejemplo,
}

public static class EstadosExtensiones
{
    /// <summary>Todavía puede cambiar sin que nadie haga nada: está en cola, corriendo o esperando su reintento.</summary>
    public static bool EsActiva(this EstadoDeEjecucion estado) =>
        estado is EstadoDeEjecucion.Pendiente or EstadoDeEjecucion.EnCurso or EstadoDeEjecucion.EsperandoReintento;

    public static bool EsTerminal(this EstadoDeEjecucion estado) => !estado.EsActiva();
}
