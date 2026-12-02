using Cronista.Core.Comun;
using Cronista.Core.Tareas;
using Cronos;

namespace Cronista.Core.Programaciones;

/// <summary>
/// Una expresión cron de 5 campos (minuto, hora, día del mes, mes y día de la semana) o de 6 con los segundos al
/// principio, evaluada en una zona horaria. Cronos resuelve el horario de verano: una hora que no existe corre al terminar el
/// salto, y una hora repetida corre una sola vez.
/// </summary>
public sealed record ProgramacionCron(string Expresion, string ZonaHoraria = ProgramacionCron.ZonaPorOmision) : Programacion
{
    public const string ZonaPorOmision = "America/Mexico_City";

    // Para revisar la distancia entre ocurrencias: una fecha fija, para que la respuesta no dependa del día en que se pregunte.
    private static readonly DateTimeOffset Referencia = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const int OcurrenciasQueSeRevisan = 24;

    public override DateTimeOffset? Siguiente(DateTimeOffset despues)
    {
        var cron = Analizar(Expresion) ?? throw new InvalidOperationException("La expresión cron no es válida.");
        var zona = ZonasHorarias.Buscar(ZonaHoraria) ?? throw new InvalidOperationException("La zona horaria no existe.");
        return Siguiente(cron, zona, despues);
    }

    public override IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "programacion")
    {
        var errores = new List<ErrorDeCampo>();
        var cron = Analizar(Expresion);
        var zona = ZonasHorarias.Buscar(ZonaHoraria);

        if (cron is null)
        {
            errores.Add(new($"{prefijo}.expresion",
                "La expresión cron no es válida. Usa 5 campos (minuto, hora, día del mes, mes y día de la semana) "
                + "o 6, con los segundos al principio."));
        }

        if (zona is null)
        {
            errores.Add(new($"{prefijo}.zonaHoraria", "No existe esa zona horaria. Usa un nombre como America/Mexico_City."));
        }

        if (cron is null || zona is null)
        {
            return errores;
        }

        var ocurrencias = new List<DateTimeOffset>(OcurrenciasQueSeRevisan);
        var actual = Referencia;
        while (ocurrencias.Count < OcurrenciasQueSeRevisan && Siguiente(cron, zona, actual) is { } siguiente)
        {
            ocurrencias.Add(siguiente);
            actual = siguiente;
        }

        if (ocurrencias.Count == 0)
        {
            errores.Add(new($"{prefijo}.expresion", "Esa expresión nunca se cumple (por ejemplo, un 31 de febrero)."));
        }
        else if (ocurrencias.Count > 1)
        {
            var minima = ocurrencias.Zip(ocurrencias.Skip(1), (antes, despues) => despues - antes).Min();
            if (minima < TimeSpan.FromSeconds(LimitesDeTarea.IntervaloMinimoSegundos))
            {
                errores.Add(new($"{prefijo}.expresion",
                    $"Esa expresión se cumple con menos de {LimitesDeTarea.IntervaloMinimoSegundos} segundos entre una "
                    + "ocurrencia y la siguiente, y es lo más frecuente que se permite."));
            }
        }

        return errores;
    }

    public override string Describir() => DescriptorDeCron.Describir(Expresion, ZonaHoraria);

    private static DateTimeOffset? Siguiente(CronExpression cron, TimeZoneInfo zona, DateTimeOffset despues) =>
        cron.GetNextOccurrence(despues.UtcDateTime, zona) is { } utc ? new DateTimeOffset(utc, TimeSpan.Zero) : null;

    /// <summary>La expresión analizada, o <c>null</c> si no es válida. Los atajos (<c>@daily</c>) también valen.</summary>
    internal static CronExpression? Analizar(string? expresion)
    {
        if (string.IsNullOrWhiteSpace(expresion) || expresion.Length > 120)
        {
            return null;
        }

        var campos = expresion.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var formato = campos.Length switch
        {
            5 => CronFormat.Standard,
            6 => CronFormat.IncludeSeconds,
            1 when campos[0].StartsWith('@') => CronFormat.IncludeSeconds,
            _ => (CronFormat?)null,
        };

        return formato is { } f && CronExpression.TryParse(expresion, f, out var cron) ? cron : null;
    }
}
