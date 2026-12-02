using System.Text.Json;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;

namespace Cronista.Datos.Modelo;

/// <summary>Una tarea: lo que corre, cuándo, y qué hacer si falla. Tabla <c>tareas</c>.</summary>
public sealed class TareaEntidad
{
    public Guid Id { get; set; }

    public string Nombre { get; set; } = "";

    public string? Descripcion { get; set; }

    public string Tipo { get; set; } = "";

    public JsonElement Parametros { get; set; }

    public Programacion Programacion { get; set; } = new ProgramacionManual();

    public PoliticaDeReintentos Reintentos { get; set; } = new();

    public PoliticaDeTraslape Traslape { get; set; }

    public PoliticaDeOcurrenciasPerdidas OcurrenciasPerdidas { get; set; }

    public int TiempoLimiteSegundos { get; set; } = LimitesDeTarea.TiempoLimitePorOmisionSegundos;

    public bool Activa { get; set; } = true;

    /// <summary>La crea el sistema (la purga del historial): se puede pausar y ejecutar, pero no borrar.</summary>
    public bool EsDelSistema { get; set; }

    /// <summary>La próxima hora en la que el planificador debe crear una ejecución; <c>null</c> si no tiene.</summary>
    public DateTimeOffset? ProximaEjecucion { get; set; }

    public DateTimeOffset CreadaEn { get; set; }

    public DateTimeOffset ActualizadaEn { get; set; }

    /// <summary>
    /// Control de versión para editar: solo cambia cuando una persona edita la tarea. No es <c>xmin</c>, porque el
    /// planificador también actualiza la fila (su próxima hora) y cada edición chocaría con él.
    /// </summary>
    public int Version { get; set; }

    public List<EjecucionEntidad> Ejecuciones { get; set; } = [];
}

/// <summary>Una ocurrencia de una tarea, con su estado, su arrendamiento y la copia de lo que hay que correr. Tabla <c>ejecuciones</c>.</summary>
public sealed class EjecucionEntidad
{
    public Guid Id { get; set; }

    public Guid TareaId { get; set; }

    public TareaEntidad? Tarea { get; set; }

    /// <summary>La hora de la ocurrencia. Junto con la tarea, no se repite entre las programadas.</summary>
    public DateTimeOffset ProgramadaPara { get; set; }

    public OrigenDeEjecucion Origen { get; set; }

    public EstadoDeEjecucion Estado { get; set; }

    /// <summary>Cuántas veces se empezó a correr; es el número del último intento.</summary>
    public int IntentosHechos { get; set; }

    /// <summary>Cuántos intentos fallaron desde que nació la ejecución o desde el último "Reintentar" a mano.</summary>
    public int Fallos { get; set; }

    public int IntentosMaximos { get; set; }

    /// <summary>Desde cuándo se puede reclamar: ahora si está pendiente; la hora del reintento si está esperando uno.</summary>
    public DateTimeOffset DisponibleDesde { get; set; }

    public string? TrabajadorId { get; set; }

    public DateTimeOffset? ArrendadaHasta { get; set; }

    public bool CancelacionSolicitada { get; set; }

    // La copia de lo que hay que correr: editar la tarea no cambia lo que ya está en cola.
    public string Tipo { get; set; } = "";

    public JsonElement Parametros { get; set; }

    public PoliticaDeReintentos Reintentos { get; set; } = new();

    public int TiempoLimiteSegundos { get; set; }

    public DateTimeOffset CreadaEn { get; set; }

    public DateTimeOffset? IniciadaEn { get; set; }

    public DateTimeOffset? TerminadaEn { get; set; }

    /// <summary>El último error (o lo que pasó con la ejecución: "Se canceló"). Una ejecución que termina bien lo borra.</summary>
    public string? Mensaje { get; set; }

    /// <summary>
    /// Lo que dejó dicho el planificador al crearla: por qué se omitió ("La ejecución anterior sigue activa.") o que se
    /// ejecuta con retraso. No cambia después, ni cuando la ejecución termina bien.
    /// </summary>
    public string? Nota { get; set; }

    public List<IntentoEntidad> Intentos { get; set; } = [];
}

/// <summary>Cada vez que se corrió una ejecución. Tabla <c>intentos</c>, con llave (ejecución, número).</summary>
public sealed class IntentoEntidad
{
    public Guid EjecucionId { get; set; }

    public EjecucionEntidad? Ejecucion { get; set; }

    public int Numero { get; set; }

    public DateTimeOffset IniciadoEn { get; set; }

    public DateTimeOffset? TerminadoEn { get; set; }

    public EstadoDeIntento Estado { get; set; }

    public string TrabajadorId { get; set; } = "";

    public string? Error { get; set; }

    public string Salida { get; set; } = "";

    public int? DuracionMs { get; set; }
}

/// <summary>Una instancia del trabajador y su último latido. Tabla <c>trabajadores</c>.</summary>
public sealed class TrabajadorEntidad
{
    public string Id { get; set; } = "";

    public string Host { get; set; } = "";

    public string VersionDelServicio { get; set; } = "";

    public int Capacidad { get; set; }

    public int EnCurso { get; set; }

    public DateTimeOffset IniciadoEn { get; set; }

    public DateTimeOffset UltimoLatido { get; set; }

    public DateTimeOffset? DetenidoEn { get; set; }
}
