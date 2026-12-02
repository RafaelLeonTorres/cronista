using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Cronista.Api.Seguridad;

/// <summary>La sección <c>Limites</c> de la configuración.</summary>
public sealed class LimitesOptions
{
    public const string Seccion = "Limites";

    /// <summary>Cuántas tareas puede haber en total.</summary>
    public int Tareas { get; set; } = 200;

    /// <summary>Cuántas ejecuciones activas (en cola, corriendo o esperando un reintento) puede tener una tarea.</summary>
    public int ActivasPorTarea { get; set; } = 10;

    /// <summary>Cuántos navegadores pueden tener abierta la conexión de eventos a la vez.</summary>
    public int ConexionesDeEventos { get; set; } = 50;

    /// <summary>Lo que puede pesar el JSON de una solicitud.</summary>
    public int CuerpoMaximoBytes { get; set; } = 64 * 1024;

    public SolicitudesPorMinuto Solicitudes { get; set; } = new();
}

/// <summary>Solicitudes por IP y por minuto.</summary>
public sealed class SolicitudesPorMinuto
{
    public int Leer { get; set; } = 300;

    public int Escribir { get; set; } = 60;

    public int Global { get; set; } = 600;
}

/// <summary>
/// Límite de solicitudes por IP y por minuto, con ventana deslizante: una cubeta para lo que lee, otra para lo que escribe y un
/// total. Al pasarse responde 429 con <c>Retry-After</c>. La API solo se publica en 127.0.0.1 y detrás de nginx, que pasa la IP
/// real en <c>X-Forwarded-For</c> (<c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c> en docker-compose.yml). La salud, los eventos en vivo
/// (que tienen su propio tope de conexiones) y el servicio de práctica (al que llaman las tareas, desde el trabajador) no cuentan.
/// </summary>
internal static class LimiteDeSolicitudes
{
    private const int SegmentosPorVentana = 6;
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddLimiteDeSolicitudes(this IServiceCollection servicios)
    {
        servicios.AddOptions<LimitesOptions>().BindConfiguration(LimitesOptions.Seccion);

        servicios.AddRateLimiter(opciones =>
        {
            opciones.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            opciones.OnRejected = RechazarAsync;
            opciones.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(contexto =>
                    EstaExenta(contexto)
                        ? RateLimitPartition.GetNoLimiter("exenta")
                        : EsLectura(contexto)
                            ? PorIp(contexto, "leer", l => l.Leer)
                            : PorIp(contexto, "escribir", l => l.Escribir)),
                PartitionedRateLimiter.Create<HttpContext, string>(contexto =>
                    EstaExenta(contexto) ? RateLimitPartition.GetNoLimiter("exenta") : PorIp(contexto, "global", l => l.Global)));
        });

        return servicios;
    }

    private static bool EstaExenta(HttpContext contexto) =>
        contexto.Request.Path.StartsWithSegments("/api/health")
        || contexto.Request.Path.StartsWithSegments("/api/eventos")
        || contexto.Request.Path.StartsWithSegments("/api/practica");

    private static bool EsLectura(HttpContext contexto) =>
        HttpMethods.IsGet(contexto.Request.Method) || HttpMethods.IsHead(contexto.Request.Method);

    /// <summary>
    /// La IP del cliente como clave de su cuota. Una IPv4 mapeada a IPv6 vale como la IPv4, y una IPv6 se agrupa por su prefijo
    /// /64: cambiar de dirección dentro de él no reinicia la cuota.
    /// </summary>
    public static string ClaveDeCliente(IPAddress? ip)
    {
        if (ip is null)
        {
            return "desconocida";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip.ToString();
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    private static RateLimitPartition<string> PorIp(HttpContext contexto, string cubeta, Func<SolicitudesPorMinuto, int> permitidas)
    {
        var limite = Math.Max(1, permitidas(contexto.RequestServices.GetRequiredService<IOptions<LimitesOptions>>().Value.Solicitudes));
        return RateLimitPartition.GetSlidingWindowLimiter(
            $"{cubeta}:{ClaveDeCliente(contexto.Connection.RemoteIpAddress)}",
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = limite,
                Window = Ventana,
                SegmentsPerWindow = SegmentosPorVentana,
                QueueLimit = 0,
            });
    }

    private static async ValueTask RechazarAsync(OnRejectedContext contexto, CancellationToken cancelacion)
    {
        var http = contexto.HttpContext;
        var segundos = contexto.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera)
            ? Math.Max(1, (int)Math.Ceiling(espera.TotalSeconds))
            : (int)Ventana.TotalSeconds;

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = segundos.ToString(CultureInfo.InvariantCulture);

        // Sin la IP ni nada de la solicitud: solo qué ruta se pasó del límite.
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Cronista.Api.Limites")
            .LogWarning("Límite de solicitudes superado en {Ruta}; reintentar en {Segundos} s", http.Request.Path.Value, segundos);

        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Detail = $"Hiciste demasiadas solicitudes en poco tiempo. Espera {segundos} {(segundos == 1 ? "segundo" : "segundos")} e inténtalo de nuevo.",
            },
        });
    }
}

/// <summary>
/// Un renglón por solicitud con lo mínimo para operar la API: método, ruta (sin la consulta), estado y duración. Nunca el cuerpo,
/// las cabeceras, la consulta ni la IP. La salud, los eventos en vivo y el servicio de práctica no se registran: Docker consulta
/// la primera cada rato, la segunda dura lo que dure la conexión y las tareas llaman a la tercera todo el tiempo.
/// </summary>
internal sealed class RegistroDeSolicitudes(RequestDelegate siguiente, ILogger<RegistroDeSolicitudes> registro)
{
    public async Task InvokeAsync(HttpContext contexto)
    {
        var ruta = contexto.Request.Path;
        if (ruta.StartsWithSegments("/api/health") || ruta.StartsWithSegments("/api/eventos") || ruta.StartsWithSegments("/api/practica"))
        {
            await siguiente(contexto);
            return;
        }

        var inicio = Stopwatch.GetTimestamp();
        try
        {
            await siguiente(contexto);
        }
        finally
        {
            registro.LogInformation(
                "{Metodo} {Ruta} -> {Estado} en {Milisegundos:0} ms",
                contexto.Request.Method,
                contexto.Request.Path.Value,
                contexto.Response.StatusCode,
                Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
        }
    }
}

/// <summary>
/// Tope del JSON de las solicitudes que lo llevan: 413 si pesa más de <c>Limites:CuerpoMaximoBytes</c>. Con <c>Content-Length</c> se
/// decide sin leer nada; un cuerpo sin longitud se lee hasta el tope y se rechaza si lo pasa.
/// </summary>
internal sealed class LimiteDeCuerpo(RequestDelegate siguiente)
{
    public static bool Aplica(HttpContext contexto) =>
        (HttpMethods.IsPost(contexto.Request.Method) || HttpMethods.IsPut(contexto.Request.Method))
        && contexto.Request.Path.StartsWithSegments("/api");

    public async Task InvokeAsync(HttpContext contexto, IOptions<LimitesOptions> opciones)
    {
        var limite = opciones.Value.CuerpoMaximoBytes;
        var peticion = contexto.Request;

        if (peticion.ContentLength > limite)
        {
            await DemasiadoGrande(contexto, limite);
            return;
        }

        if (peticion.ContentLength is null && peticion.Body.CanRead && peticion.HasJsonContentType())
        {
            var cuerpo = await LeerConTopeAsync(peticion.Body, limite, contexto.RequestAborted);
            if (cuerpo is null)
            {
                await DemasiadoGrande(contexto, limite);
                return;
            }

            peticion.Body = cuerpo;
        }

        await siguiente(contexto);
    }

    private static async Task<MemoryStream?> LeerConTopeAsync(Stream origen, int limite, CancellationToken cancelacion)
    {
        var memoria = new MemoryStream();
        var buffer = new byte[4 * 1024];
        int leidos;
        while ((leidos = await origen.ReadAsync(buffer, cancelacion)) > 0)
        {
            if (memoria.Length + leidos > limite)
            {
                await memoria.DisposeAsync();
                return null;
            }

            memoria.Write(buffer, 0, leidos);
        }

        memoria.Position = 0;
        return memoria;
    }

    private static Task DemasiadoGrande(HttpContext contexto, int limite) =>
        Results.Problem(
                title: "El contenido es demasiado grande",
                detail: $"Lo que enviaste pesa más de {limite / 1024} KB: una tarea normal ocupa menos de 2 KB.",
                statusCode: StatusCodes.Status413PayloadTooLarge)
            .ExecuteAsync(contexto);
}
