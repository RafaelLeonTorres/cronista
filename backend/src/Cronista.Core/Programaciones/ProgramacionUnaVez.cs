using Cronista.Core.Comun;

namespace Cronista.Core.Programaciones;

/// <summary>Una sola ocurrencia, en un instante. Después, la tarea queda sin próxima ejecución.</summary>
public sealed record ProgramacionUnaVez(DateTimeOffset En) : Programacion
{
    public override DateTimeOffset? Siguiente(DateTimeOffset despues) =>
        En > despues ? En.ToUniversalTime() : null;

    public override IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "programacion") =>
        En.Year is < 2000 or > 2100
            ? [new($"{prefijo}.en", "La fecha debe estar entre los años 2000 y 2100.")]
            : [];

    public override string Describir() => "Una sola vez";
}

/// <summary>Sin hora: solo corre cuando alguien pulsa "Ejecutar ahora".</summary>
public sealed record ProgramacionManual : Programacion
{
    public override DateTimeOffset? Siguiente(DateTimeOffset despues) => null;

    public override IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "programacion") => [];

    public override string Describir() => "Solo a pedido";
}
