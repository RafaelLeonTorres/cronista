using System.Text.Json;
using Cronista.Core.Comun;

namespace Cronista.Core.Manejadores;

/// <summary>Cómo se captura un parámetro en el formulario del panel.</summary>
public enum TipoDeCampo
{
    Texto,
    TextoLargo,
    Entero,
    Seleccion,

    /// <summary>Pares nombre y valor, como los encabezados de una solicitud HTTP.</summary>
    Encabezados,
}

/// <summary>Un parámetro de un tipo de tarea. Con esto el panel arma el formulario sin saber nada de cada tipo.</summary>
public sealed record CampoDeTipo(
    string Nombre,
    string Etiqueta,
    TipoDeCampo Tipo,
    bool Obligatorio = false,
    string? Ayuda = null,
    IReadOnlyList<string>? Opciones = null,
    double? Minimo = null,
    double? Maximo = null);

/// <summary>Un tipo de tarea explicado: su nombre, qué hace, sus campos y un ejemplo de parámetros.</summary>
public sealed record DescripcionDeTipo(
    string Tipo,
    string Nombre,
    string Resumen,
    IReadOnlyList<CampoDeTipo> Campos,
    JsonElement ParametrosDeEjemplo);

/// <summary>
/// Lo que sabe correr un tipo de tarea (<c>http</c>, <c>espera</c>...). Agregar un tipo es implementar esta interfaz y
/// registrarla en la inyección de dependencias: el catálogo, la validación al crear tareas y el formulario del panel salen
/// de aquí.
/// </summary>
public interface IManejadorDeTarea
{
    /// <summary>La clave del tipo, como se guarda en la tarea.</summary>
    string Tipo { get; }

    DescripcionDeTipo Descripcion { get; }

    /// <summary>Los errores de los parámetros, con el nombre del campo sin prefijo (<c>url</c>).</summary>
    IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros);

    /// <summary>
    /// Corre un intento. Termina bien si regresa; si falla, lanza un <see cref="ErrorTransitorio"/> (se reintenta) o un
    /// <see cref="ErrorPermanente"/> (no). Debe respetar <paramref name="cancelacion"/>: ahí llegan el tiempo límite, la
    /// cancelación desde el panel y el apagado del trabajador. Puede correr dos veces la misma ejecución (la garantía es
    /// "al menos una vez"), así que debe tolerar repeticiones.
    /// </summary>
    Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion);
}
