using System.Globalization;
using Cronista.Core.Comun;
using Cronista.Core.Tareas;

namespace Cronista.Core.Programaciones;

/// <summary>
/// Cada <see cref="Segundos"/> segundos, contados desde un ancla y sin deriva: la ocurrencia <c>k</c> es
/// <c>ancla + k × intervalo</c>, aunque la anterior se haya atrasado. Sin ancla vale el 1 de enero de 1970, así que
/// "cada 5 minutos" cae en :00, :05, :10...
/// </summary>
public sealed record ProgramacionIntervalo(int Segundos, DateTimeOffset? Ancla = null) : Programacion
{
    private const int SegundosPorAno = 365 * 24 * 3600;

    public override DateTimeOffset? Siguiente(DateTimeOffset despues)
    {
        if (Segundos <= 0)
        {
            throw new InvalidOperationException("El intervalo debe ser de al menos un segundo.");
        }

        var ancla = (Ancla ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
        if (despues < ancla)
        {
            return ancla;
        }

        var paso = TimeSpan.FromSeconds(Segundos).Ticks;
        var pasos = (despues - ancla).Ticks / paso + 1;
        return ancla.AddTicks(pasos * paso);
    }

    public override IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "programacion")
    {
        var errores = new List<ErrorDeCampo>();
        if (Segundos is < LimitesDeTarea.IntervaloMinimoSegundos or > SegundosPorAno)
        {
            errores.Add(new($"{prefijo}.segundos",
                $"El intervalo va de {LimitesDeTarea.IntervaloMinimoSegundos} segundos a un año (31,536,000 segundos)."));
        }

        if (Ancla is { } ancla && (ancla.Year < 2000 || ancla.Year > 2100))
        {
            errores.Add(new($"{prefijo}.ancla", "El ancla debe estar entre los años 2000 y 2100."));
        }

        return errores;
    }

    public override string Describir() => Segundos switch
    {
        > 0 when Segundos % 86_400 == 0 => Cada(Segundos / 86_400, "día", "días"),
        > 0 when Segundos % 3_600 == 0 => Cada(Segundos / 3_600, "hora", "horas"),
        > 0 when Segundos % 60 == 0 => Cada(Segundos / 60, "minuto", "minutos"),
        _ => Cada(Segundos, "segundo", "segundos"),
    };

    private static string Cada(int cantidad, string singular, string plural) =>
        cantidad == 1 ? $"Cada {singular}" : $"Cada {cantidad.ToString("N0", CultureInfo.InvariantCulture)} {plural}";
}
