using System.Text.Json.Serialization;
using Cronista.Core.Comun;

namespace Cronista.Core.Programaciones;

/// <summary>
/// Cuándo corre una tarea. Cuatro formas: <see cref="ProgramacionCron"/>, <see cref="ProgramacionIntervalo"/>,
/// <see cref="ProgramacionUnaVez"/> y <see cref="ProgramacionManual"/>. Se guarda como JSON con un campo <c>tipo</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo")]
[JsonDerivedType(typeof(ProgramacionCron), "cron")]
[JsonDerivedType(typeof(ProgramacionIntervalo), "intervalo")]
[JsonDerivedType(typeof(ProgramacionUnaVez), "una_vez")]
[JsonDerivedType(typeof(ProgramacionManual), "manual")]
public abstract record Programacion
{
    /// <summary>La primera ocurrencia estrictamente posterior a <paramref name="despues"/> (en UTC), o <c>null</c> si ya no hay.</summary>
    public abstract DateTimeOffset? Siguiente(DateTimeOffset despues);

    /// <summary>Los errores de la programación, con la ruta de cada campo (<c>programacion.expresion</c>).</summary>
    public abstract IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "programacion");

    /// <summary>La programación en palabras: "Todos los días a las 02:00".</summary>
    public abstract string Describir();

    /// <summary>Las próximas <paramref name="cantidad"/> ocurrencias después de <paramref name="desde"/>.</summary>
    public IReadOnlyList<DateTimeOffset> Proximas(DateTimeOffset desde, int cantidad)
    {
        var resultado = new List<DateTimeOffset>(cantidad);
        var actual = desde;
        while (resultado.Count < cantidad && Siguiente(actual) is { } siguiente)
        {
            resultado.Add(siguiente);
            actual = siguiente;
        }

        return resultado;
    }
}
