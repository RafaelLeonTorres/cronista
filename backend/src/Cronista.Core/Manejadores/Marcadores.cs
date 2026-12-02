using System.Globalization;
using System.Text.RegularExpressions;
using Cronista.Core.Comun;

namespace Cronista.Core.Manejadores;

/// <summary>
/// Los marcadores que acepta el texto de los parámetros (la URL, el cuerpo y los encabezados de una tarea <c>http</c>):
/// <c>{{ejecucion}}</c>, <c>{{tarea}}</c>, <c>{{intento}}</c>, <c>{{programada}}</c> y <c>{{secreto:NOMBRE}}</c>.
/// </summary>
public static partial class Marcadores
{
    private static readonly string[] Conocidos = ["ejecucion", "tarea", "intento", "programada"];

    /// <summary>Con qué se reemplaza un secreto en lo que se escribe en la salida y en los registros.</summary>
    public const string SecretoOculto = "***";

    /// <summary>
    /// Reemplaza los marcadores. Con <paramref name="incluirSecretos"/> en <c>false</c> los secretos salen como
    /// <c>***</c>: es lo que se puede escribir en la salida del intento.
    /// </summary>
    /// <exception cref="ErrorPermanente">Un marcador desconocido, o un secreto que el trabajador no tiene configurado.</exception>
    public static string Resolver(string plantilla, ContextoDeEjecucion contexto, bool incluirSecretos)
    {
        try
        {
            return Marcador().Replace(plantilla, coincidencia =>
            {
                var nombre = coincidencia.Groups["nombre"].Value;
                var argumento = coincidencia.Groups["argumento"].Value;
                return nombre switch
                {
                    "ejecucion" when argumento.Length == 0 => contexto.EjecucionId.ToString(),
                    "tarea" when argumento.Length == 0 => contexto.TareaId.ToString(),
                    "intento" when argumento.Length == 0 => contexto.Intento.ToString(CultureInfo.InvariantCulture),
                    "programada" when argumento.Length == 0 =>
                        contexto.ProgramadaPara.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    "secreto" when argumento.Length > 0 => incluirSecretos
                        ? contexto.Secretos.Obtener(argumento)
                            ?? throw new ErrorPermanente($"Falta el secreto {argumento} en la configuración del trabajador.")
                        : SecretoOculto,
                    _ => throw new ErrorPermanente($"El marcador {coincidencia.Value} no existe."),
                };
            });
        }
        catch (RegexMatchTimeoutException)
        {
            throw new ErrorPermanente("El texto tiene demasiados marcadores.");
        }
    }

    /// <summary>Los marcadores que no existen en <paramref name="texto"/> (por ejemplo, <c>{{usuario}}</c>).</summary>
    public static IReadOnlyList<string> Desconocidos(string texto) =>
    [
        .. Marcador().Matches(texto)
            .Where(m => !EsConocido(m.Groups["nombre"].Value, m.Groups["argumento"].Value))
            .Select(m => m.Value)
            .Distinct(),
    ];

    /// <summary>Los nombres de los secretos que menciona <paramref name="texto"/>.</summary>
    public static IReadOnlyList<string> Secretos(string texto) =>
    [
        .. Marcador().Matches(texto)
            .Where(m => m.Groups["nombre"].Value == "secreto" && m.Groups["argumento"].Length > 0)
            .Select(m => m.Groups["argumento"].Value)
            .Distinct(),
    ];

    private static bool EsConocido(string nombre, string argumento) =>
        nombre == "secreto" ? argumento.Length > 0 : argumento.Length == 0 && Conocidos.Contains(nombre);

    [GeneratedRegex(@"\{\{\s*(?<nombre>[A-Za-z_]+)(?::(?<argumento>[A-Za-z0-9_]+))?\s*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Marcador();
}
