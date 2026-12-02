using System.Text.RegularExpressions;
using Cronista.Core.Comun;
using Microsoft.AspNetCore.WebUtilities;

namespace Cronista.Api.Errores;

/// <summary>
/// Los errores de la API van como <c>ProblemDetails</c> (RFC 9457) con el título en español, también los que genera el propio
/// framework (JSON mal formado, ruta que no existe, método no permitido...). Los de JSON, que el framework escribe en inglés y con
/// nombres de tipos, se reescriben aquí.
/// </summary>
internal static partial class ProblemasEnEspanol
{
    // Título que el framework pone a los 400 de validación; los que escribe esta API ya vienen en español.
    private const string TituloDeValidacionDelFramework = "One or more validation errors occurred.";

    private static readonly Dictionary<int, string> Titulos = new()
    {
        [StatusCodes.Status400BadRequest] = "La solicitud no es válida",
        [StatusCodes.Status404NotFound] = "No se encontró lo que pides",
        [StatusCodes.Status405MethodNotAllowed] = "Método no permitido",
        [StatusCodes.Status409Conflict] = "Hay un conflicto con lo que ya existe",
        [StatusCodes.Status413PayloadTooLarge] = "El contenido es demasiado grande",
        [StatusCodes.Status415UnsupportedMediaType] = "Tipo de contenido no admitido",
        [StatusCodes.Status422UnprocessableEntity] = "No se puede hacer eso",
        [StatusCodes.Status429TooManyRequests] = "Demasiadas solicitudes",
        [StatusCodes.Status500InternalServerError] = "Ocurrió un error al procesar la solicitud",
        [StatusCodes.Status503ServiceUnavailable] = "El servicio no está disponible",
    };

    public static IServiceCollection AddProblemasEnEspanol(this IServiceCollection servicios) =>
        servicios.AddProblemDetails(opciones => opciones.CustomizeProblemDetails = contexto =>
        {
            var problema = contexto.ProblemDetails;
            var estado = problema.Status ?? contexto.HttpContext.Response.StatusCode;
            problema.Status = estado;

            if (problema is HttpValidationProblemDetails { Title: TituloDeValidacionDelFramework } validacion)
            {
                validacion.Title = Titulos[StatusCodes.Status400BadRequest];
                TraducirErrores(validacion.Errors);
            }
            else if (EsTituloDelFramework(problema.Title, estado) && Titulos.TryGetValue(estado, out var titulo))
            {
                problema.Title = titulo;
            }

            if (estado == StatusCodes.Status400BadRequest && string.IsNullOrEmpty(problema.Detail))
            {
                problema.Detail = "Revisa lo que enviaste: el formato no es el esperado.";
            }

            if (estado == StatusCodes.Status415UnsupportedMediaType && string.IsNullOrEmpty(problema.Detail))
            {
                problema.Detail = "Envía el contenido como JSON (Content-Type: application/json).";
            }
        });

    private static bool EsTituloDelFramework(string? titulo, int estado) =>
        titulo is null
        || titulo == ReasonPhrases.GetReasonPhrase(estado)
        || titulo.StartsWith("An error occurred", StringComparison.Ordinal);

    /// <summary>
    /// El framework nombra el campo con su ruta JSON (<c>$.programacion.tipo</c>); aquí se deja como lo nombra el resto de la API, y
    /// el cuerpo en conjunto va con la clave vacía.
    /// </summary>
    private static void TraducirErrores(IDictionary<string, string[]> errores)
    {
        var traducidos = new Dictionary<string, List<string>>();
        foreach (var (clave, mensajes) in errores)
        {
            var campo = clave == "$" ? "" : clave.StartsWith("$.", StringComparison.Ordinal) ? clave[2..] : clave;
            if (!traducidos.TryGetValue(campo, out var lista))
            {
                traducidos[campo] = lista = [];
            }

            lista.AddRange(mensajes.Select(mensaje => TraducirMensaje(campo, mensaje)));
        }

        errores.Clear();
        foreach (var (campo, lista) in traducidos)
        {
            errores[campo] = [.. lista];
        }
    }

    private static string TraducirMensaje(string campo, string mensaje)
    {
        if (mensaje.Contains("could not be converted to", StringComparison.Ordinal))
        {
            return campo.Length == 0
                ? "El cuerpo debe ser un objeto JSON con la definición de la tarea."
                : "El valor no tiene el formato esperado o no es una de las opciones.";
        }

        if (mensaje.Contains("polymorphic", StringComparison.OrdinalIgnoreCase) || mensaje.Contains("discriminator", StringComparison.OrdinalIgnoreCase))
        {
            return "Falta el campo «tipo» (cron, intervalo, una_vez o manual) o no es uno de esos.";
        }

        var posicion = PosicionEnElJson().Match(mensaje);
        if (posicion.Success)
        {
            // El framework cuenta desde cero; quien escribió el JSON, desde uno.
            var linea = int.Parse(posicion.Groups["linea"].Value) + 1;
            var columna = int.Parse(posicion.Groups["columna"].Value) + 1;
            return $"El cuerpo no es un JSON válido (línea {linea}, posición {columna}).";
        }

        return mensaje;
    }

    [GeneratedRegex(@"LineNumber: (?<linea>\d+) \| BytePositionInLine: (?<columna>\d+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex PosicionEnElJson();
}

/// <summary>Atajos para contestar errores con el mismo formato en todos los endpoints.</summary>
internal static class Problemas
{
    /// <summary>400 con los errores agrupados por campo.</summary>
    public static IResult Validacion(IEnumerable<ErrorDeCampo> errores) =>
        Results.ValidationProblem(
            errores.GroupBy(error => error.Campo).ToDictionary(grupo => grupo.Key, grupo => grupo.Select(e => e.Mensaje).ToArray()),
            statusCode: StatusCodes.Status400BadRequest);

    public static IResult Validacion(string campo, string mensaje) => Validacion([new ErrorDeCampo(campo, mensaje)]);

    public static IResult NoEncontrado(string detalle) => Results.Problem(detail: detalle, statusCode: StatusCodes.Status404NotFound);

    /// <summary>409 con el error de un campo, para que el formulario lo muestre junto al campo.</summary>
    public static IResult Conflicto(string campo, string mensaje) =>
        Results.ValidationProblem(
            new Dictionary<string, string[]> { [campo] = [mensaje] }, detail: mensaje, statusCode: StatusCodes.Status409Conflict);

    public static IResult Conflicto(string detalle) => Results.Problem(detail: detalle, statusCode: StatusCodes.Status409Conflict);

    /// <summary>422: la solicitud está bien escrita, pero no se puede hacer en el estado en que están las cosas.</summary>
    public static IResult NoSePuede(string detalle) => Results.Problem(detail: detalle, statusCode: StatusCodes.Status422UnprocessableEntity);
}
