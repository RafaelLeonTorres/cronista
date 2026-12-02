using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Cronista.Core.Comun;
using Cronista.Core.Red;
using Cronista.Core.Tareas;

namespace Cronista.Core.Manejadores;

/// <summary>
/// La tarea <c>http</c>: hace una solicitud y juzga la respuesta. Un estado dentro de <c>estadosExitosos</c> (por omisión
/// 200 a 299) es éxito; 408, 425, 429 y 5xx son fallos transitorios (con <c>Retry-After</c> si lo mandan); los demás son
/// permanentes, igual que una dirección que la <see cref="GuardiaDeRed"/> rechaza. El <see cref="HttpClient"/> lo pone quien
/// registra el manejador, con la guardia como <c>ConnectCallback</c> y sin seguir redirecciones.
/// </summary>
public sealed partial class ManejadorHttp(HttpClient cliente) : IManejadorDeTarea
{
    public const string TipoHttp = "http";

    private const int LimiteDeRespuestaBytes = 64 * 1024;
    private const int FragmentoDeErrorCaracteres = 200;
    private const int UrlMaximaCaracteres = 2_048;
    private const int CuerpoMaximoCaracteres = 8 * 1024;
    private const int EncabezadosMaximos = 10;
    private const int ValorDeEncabezadoMaximoCaracteres = 1_024;

    private static readonly string[] Metodos = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD"];

    private static readonly HashSet<string> EncabezadosProhibidos = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "Upgrade", "Expect", "TE", "Trailer",
        "Idempotency-Key", "User-Agent",
    };

    private static readonly DescripcionDeTipo DescripcionDelTipo = new(
        TipoHttp,
        "Solicitud HTTP",
        "Hace una solicitud HTTP(S) y juzga la respuesta: un 2xx es éxito; 408, 425, 429 y los 5xx se reintentan; los demás 4xx, no.",
        [
            new("metodo", "Método", TipoDeCampo.Seleccion, Opciones: Metodos, Ayuda: "Por omisión, GET."),
            new("url", "URL", TipoDeCampo.Texto, Obligatorio: true,
                Ayuda: "Acepta {{ejecucion}}, {{tarea}}, {{intento}} y {{programada}}. Sin usuario ni contraseña en la dirección."),
            new("encabezados", "Encabezados", TipoDeCampo.Encabezados,
                Ayuda: "Hasta 10. Los sensibles (Authorization, Cookie, X-Api-Key...) solo aceptan {{secreto:NOMBRE}}."),
            new("cuerpo", "Cuerpo", TipoDeCampo.TextoLargo, Maximo: CuerpoMaximoCaracteres,
                Ayuda: "Para POST, PUT, PATCH y DELETE. Si empieza con { o [ se manda como JSON."),
            new("estadosExitosos", "Estados exitosos", TipoDeCampo.Texto,
                Ayuda: "Por omisión, 200-299. Ejemplo: 200-299,304."),
        ],
        ElementosJson.Desde("""{ "metodo": "GET", "url": "https://example.com/salud", "estadosExitosos": "200-299" }"""));

    public string Tipo => TipoHttp;

    public DescripcionDeTipo Descripcion => DescripcionDelTipo;

    private sealed record Parametros(
        string? Metodo, string? Url, Dictionary<string, string>? Encabezados, string? Cuerpo, string? EstadosExitosos);

    public IReadOnlyList<ErrorDeCampo> Validar(System.Text.Json.JsonElement parametros)
    {
        var leidos = LectorDeParametros.Leer<Parametros>(parametros, out var error);
        return leidos is null ? [error!] : ValidarParametros(leidos);
    }

    public async Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
    {
        var parametros = LectorDeParametros.Leer<Parametros>(contexto.Parametros, out var errorDeLectura)
            ?? throw new ErrorPermanente(errorDeLectura!.Mensaje);
        var errores = ValidarParametros(parametros);
        if (errores.Count > 0)
        {
            throw new ErrorPermanente($"Los parámetros ya no son válidos: {errores[0].Campo} {errores[0].Mensaje}".Trim());
        }

        var metodo = new HttpMethod((parametros.Metodo ?? "GET").ToUpperInvariant());
        var url = Marcadores.Resolver(parametros.Url!, contexto, incluirSecretos: false);
        var estadosExitosos = LeerEstados(parametros.EstadosExitosos)!;

        using var peticion = ArmarPeticion(metodo, url, parametros, contexto);
        contexto.Registrar($"{metodo} {Sanear(DireccionParaMostrar(url))}");

        var inicio = Stopwatch.GetTimestamp();
        HttpResponseMessage respuesta;
        try
        {
            respuesta = await cliente.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, cancelacion);
        }
        catch (HttpRequestException excepcion) when (BuscarDireccionNoPermitida(excepcion) is { } rechazada)
        {
            throw new ErrorPermanente(rechazada.Message, excepcion);
        }
        catch (HttpRequestException excepcion)
        {
            throw new ErrorTransitorio($"No se pudo completar la solicitud: {excepcion.Message}", excepcion);
        }

        using (respuesta)
        {
            var (fragmento, bytes) = await LeerFragmentoAsync(respuesta, cancelacion);
            var milisegundos = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            var estado = (int)respuesta.StatusCode;
            contexto.Registrar(string.Create(CultureInfo.InvariantCulture,
                $"Respuesta {estado} {respuesta.ReasonPhrase} en {milisegundos:0} ms ({bytes} bytes)"));

            if (estadosExitosos.Any(rango => estado >= rango.Desde && estado <= rango.Hasta))
            {
                return;
            }

            var detalle = fragmento.Length > 0 ? $" Respuesta: «{fragmento}»" : "";
            var mensaje = $"El destino respondió {estado} {respuesta.ReasonPhrase}.{detalle}";
            if (estado is 408 or 425 or 429 or >= 500)
            {
                throw new ErrorTransitorio(mensaje) { EsperarAlMenos = EsperaPedida(respuesta, contexto.Reloj.GetUtcNow()) };
            }

            throw new ErrorPermanente(estado is >= 300 and < 400
                ? $"{mensaje} No se siguen redirecciones: pon la dirección final."
                : mensaje);
        }
    }

    private static IReadOnlyList<ErrorDeCampo> ValidarParametros(Parametros p)
    {
        var errores = new List<ErrorDeCampo>();

        var metodo = (p.Metodo ?? "GET").ToUpperInvariant();
        if (!Metodos.Contains(metodo))
        {
            errores.Add(new("metodo", $"El método debe ser uno de: {string.Join(", ", Metodos)}."));
        }

        ValidarUrl(p.Url, errores);

        if (p.Cuerpo is not null)
        {
            if (p.Cuerpo.Length > CuerpoMaximoCaracteres)
            {
                errores.Add(new("cuerpo", $"El cuerpo pesa más de {CuerpoMaximoCaracteres / 1024} KB."));
            }

            if (metodo is "GET" or "HEAD" && p.Cuerpo.Length > 0)
            {
                errores.Add(new("cuerpo", "GET y HEAD no llevan cuerpo."));
            }

            foreach (var desconocido in Marcadores.Desconocidos(p.Cuerpo))
            {
                errores.Add(new("cuerpo", $"El marcador {desconocido} no existe."));
            }
        }

        ValidarEncabezados(p.Encabezados, errores);

        if (LeerEstados(p.EstadosExitosos) is null)
        {
            errores.Add(new("estadosExitosos", "Escribe estados o rangos separados por comas, como 200-299,304 (de 100 a 599)."));
        }

        return errores;
    }

    private static void ValidarUrl(string? url, List<ErrorDeCampo> errores)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            errores.Add(new("url", "Falta la dirección."));
            return;
        }

        if (url.Length > UrlMaximaCaracteres)
        {
            errores.Add(new("url", $"La dirección pesa más de {UrlMaximaCaracteres} caracteres."));
            return;
        }

        if (Marcadores.Secretos(url).Count > 0)
        {
            errores.Add(new("url", "Los secretos no se aceptan en la dirección porque quedarían a la vista: usa un encabezado."));
        }

        foreach (var desconocido in Marcadores.Desconocidos(url))
        {
            errores.Add(new("url", $"El marcador {desconocido} no existe."));
        }

        // Con los marcadores reemplazados por un valor cualquiera, para ver si lo que queda es una dirección.
        var muestra = MarcadorCualquiera().Replace(url, "x");
        if (!Uri.TryCreate(muestra, UriKind.Absolute, out var direccion)
            || direccion.Scheme is not ("http" or "https")
            || string.IsNullOrEmpty(direccion.Host))
        {
            errores.Add(new("url", "Escribe una dirección completa que empiece con http:// o https://."));
        }
        else if (!string.IsNullOrEmpty(direccion.UserInfo))
        {
            errores.Add(new("url", "No pongas usuario ni contraseña en la dirección: usa un encabezado con un secreto."));
        }
    }

    private static void ValidarEncabezados(Dictionary<string, string>? encabezados, List<ErrorDeCampo> errores)
    {
        if (encabezados is null)
        {
            return;
        }

        if (encabezados.Count > EncabezadosMaximos)
        {
            errores.Add(new("encabezados", $"Se aceptan hasta {EncabezadosMaximos} encabezados."));
            return;
        }

        foreach (var (nombre, valor) in encabezados)
        {
            var campo = $"encabezados.{nombre}";
            if (!NombreDeEncabezado().IsMatch(nombre))
            {
                errores.Add(new("encabezados", $"«{nombre}» no es un nombre de encabezado válido."));
                continue;
            }

            if (EncabezadosProhibidos.Contains(nombre))
            {
                errores.Add(new(campo, "Ese encabezado lo pone Cronista y no se puede cambiar."));
                continue;
            }

            if (valor is null || valor.Length > ValorDeEncabezadoMaximoCaracteres || valor.Any(char.IsControl))
            {
                errores.Add(new(campo, $"El valor debe ser una sola línea de hasta {ValorDeEncabezadoMaximoCaracteres} caracteres."));
                continue;
            }

            foreach (var desconocido in Marcadores.Desconocidos(valor))
            {
                errores.Add(new(campo, $"El marcador {desconocido} no existe."));
            }

            // Un secreto escrito en la definición se vería en la API y en el historial: se exige una referencia.
            if (EsSensible(nombre) && Marcadores.Secretos(valor).Count == 0)
            {
                errores.Add(new(campo, $"{nombre} es un encabezado sensible: su valor debe usar un secreto, como Bearer {{{{secreto:NOMBRE}}}}."));
            }
        }
    }

    private static HttpRequestMessage ArmarPeticion(HttpMethod metodo, string url, Parametros parametros, ContextoDeEjecucion contexto)
    {
        HttpRequestMessage peticion;
        try
        {
            peticion = new HttpRequestMessage(metodo, url);
        }
        catch (FormatException excepcion)
        {
            throw new ErrorPermanente($"La dirección no es válida después de reemplazar los marcadores: {excepcion.Message}", excepcion);
        }

        peticion.Headers.TryAddWithoutValidation("User-Agent", "Cronista/1.0 (+https://github.com/RafaelLeonTorres/cronista)");
        peticion.Headers.TryAddWithoutValidation("Idempotency-Key", contexto.EjecucionId.ToString());

        string? tipoDeContenido = null;
        var encabezadosDelContenido = new List<KeyValuePair<string, string>>();
        foreach (var (nombre, valor) in parametros.Encabezados ?? [])
        {
            var resuelto = Marcadores.Resolver(valor, contexto, incluirSecretos: true);
            if (nombre.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                tipoDeContenido = resuelto;
            }
            else if (nombre.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
            {
                encabezadosDelContenido.Add(new(nombre, resuelto));
            }
            else
            {
                peticion.Headers.TryAddWithoutValidation(nombre, resuelto);
            }
        }

        if (!string.IsNullOrEmpty(parametros.Cuerpo))
        {
            var texto = Marcadores.Resolver(parametros.Cuerpo, contexto, incluirSecretos: true);
            var tipo = tipoDeContenido ?? (texto.TrimStart() is ['{' or '[', ..] ? "application/json" : "text/plain; charset=utf-8");
            peticion.Content = new StringContent(texto, Encoding.UTF8);
            peticion.Content.Headers.Remove("Content-Type");
            peticion.Content.Headers.TryAddWithoutValidation("Content-Type", tipo);
            foreach (var (nombre, valor) in encabezadosDelContenido)
            {
                peticion.Content.Headers.TryAddWithoutValidation(nombre, valor);
            }
        }

        return peticion;
    }

    /// <summary>Lee la respuesta hasta 64 KB: lo justo para contar los bytes y guardar el comienzo si hubo un error.</summary>
    private static async Task<(string Fragmento, int Bytes)> LeerFragmentoAsync(HttpResponseMessage respuesta, CancellationToken cancelacion)
    {
        await using var flujo = await respuesta.Content.ReadAsStreamAsync(cancelacion);
        var memoria = new MemoryStream();
        var buffer = new byte[8 * 1024];
        int leidos;
        while (memoria.Length < LimiteDeRespuestaBytes
               && (leidos = await flujo.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, LimiteDeRespuestaBytes - memoria.Length)), cancelacion)) > 0)
        {
            memoria.Write(buffer, 0, leidos);
        }

        var texto = Encoding.UTF8.GetString(memoria.GetBuffer(), 0, (int)Math.Min(memoria.Length, 2_000));
        return (Sanear(texto.Trim()).Truncate(FragmentoDeErrorCaracteres), (int)memoria.Length);
    }

    private static TimeSpan? EsperaPedida(HttpResponseMessage respuesta, DateTimeOffset ahora)
    {
        var pedida = respuesta.Headers.RetryAfter;
        if (pedida?.Delta is { } delta)
        {
            return delta > TimeSpan.Zero ? delta : null;
        }

        return pedida?.Date is { } fecha && fecha > ahora ? fecha - ahora : null;
    }

    private static DireccionNoPermitidaException? BuscarDireccionNoPermitida(Exception excepcion)
    {
        for (var actual = excepcion; actual is not null; actual = actual.InnerException)
        {
            if (actual is DireccionNoPermitidaException rechazada)
            {
                return rechazada;
            }
        }

        return null;
    }

    /// <summary>La lista de rangos de <c>estadosExitosos</c> (<c>200-299,304</c>), o <c>null</c> si no se entiende.</summary>
    private static List<(int Desde, int Hasta)>? LeerEstados(string? texto)
    {
        var rangos = new List<(int Desde, int Hasta)>();
        foreach (var parte in (string.IsNullOrWhiteSpace(texto) ? "200-299" : texto).Split(',', StringSplitOptions.TrimEntries))
        {
            var coincidencia = RangoDeEstados().Match(parte);
            if (!coincidencia.Success || rangos.Count >= 10)
            {
                return null;
            }

            var desde = int.Parse(coincidencia.Groups["desde"].ValueSpan, CultureInfo.InvariantCulture);
            var hasta = coincidencia.Groups["hasta"].Success
                ? int.Parse(coincidencia.Groups["hasta"].ValueSpan, CultureInfo.InvariantCulture)
                : desde;
            if (desde is < 100 or > 599 || hasta is < 100 or > 599 || hasta < desde)
            {
                return null;
            }

            rangos.Add((desde, hasta));
        }

        return rangos;
    }

    private static bool EsSensible(string nombre) => EncabezadoSensible().IsMatch(nombre);

    /// <summary>La dirección sin la consulta ni el fragmento, que pueden llevar datos que no deben quedar en el historial.</summary>
    private static string DireccionParaMostrar(string url)
    {
        var corte = url.IndexOfAny(['?', '#']);
        return corte < 0 ? url : url[..corte] + (url[corte] == '?' ? "?…" : "");
    }

    private static string Sanear(string texto) =>
        string.Concat(texto.Select(c => char.IsControl(c) ? ' ' : c));

    [GeneratedRegex(@"^[!#$%&'*+\-.^_`|~0-9A-Za-z]{1,100}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NombreDeEncabezado();

    [GeneratedRegex(@"authorization|cookie|token|secret|password|passwd|api[-_]?key|auth", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex EncabezadoSensible();

    [GeneratedRegex(@"^(?<desde>\d{3})(?:-(?<hasta>\d{3}))?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex RangoDeEstados();

    [GeneratedRegex(@"\{\{[^}]*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex MarcadorCualquiera();
}

internal static class TextoExtensiones
{
    public static string Truncate(this string texto, int maximo) =>
        texto.Length <= maximo ? texto : texto[..maximo] + "…";
}
