using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Cronista.Core.Programaciones;

/// <summary>Busca zonas horarias IANA (<c>America/Mexico_City</c>) sin dejar que un nombre raro llegue al sistema de archivos.</summary>
public static partial class ZonasHorarias
{
    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Encontradas = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>La zona con ese nombre, o <c>null</c> si no existe.</summary>
    public static TimeZoneInfo? Buscar(string? id)
    {
        if (id is null || !NombreValido().IsMatch(id) || id.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        if (Encontradas.TryGetValue(id, out var conocida))
        {
            return conocida;
        }

        try
        {
            // Solo se guardan las que existen: guardar también las que no dejaría que quien manda nombres inventados
            // llene la memoria.
            return Encontradas.GetOrAdd(id, TimeZoneInfo.FindSystemTimeZoneById(id));
        }
        catch (Exception excepcion) when (excepcion is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_+\-]*(/[A-Za-z0-9_+\-]+){0,2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NombreValido();
}
