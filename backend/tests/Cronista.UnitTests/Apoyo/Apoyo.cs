using System.Net;
using System.Text;
using Cronista.Core.Manejadores;

namespace Cronista.UnitTests.Apoyo;

/// <summary>Atajos para armar el contexto con el que corre un intento.</summary>
internal static class Contextos
{
    public static readonly DateTimeOffset Programada = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    public static ContextoDeEjecucion Crear(
        string parametrosJson,
        int intento = 1,
        TimeProvider? reloj = null,
        IProveedorDeSecretos? secretos = null,
        Guid? ejecucionId = null) =>
        new()
        {
            EjecucionId = ejecucionId ?? Guid.NewGuid(),
            TareaId = Guid.NewGuid(),
            Intento = intento,
            IntentosMaximos = 3,
            ProgramadaPara = Programada,
            Parametros = ElementosJson.Desde(parametrosJson),
            Reloj = reloj ?? TimeProvider.System,
            Secretos = secretos ?? SinSecretos.Instancia,
        };
}

internal sealed class SecretosFijos(Dictionary<string, string> valores) : IProveedorDeSecretos
{
    public string? Obtener(string nombre) => valores.GetValueOrDefault(nombre);
}

/// <summary>Lo que llegó a la red en una solicitud, copiado para poder revisarlo después de que el cliente la descarta.</summary>
internal sealed record PeticionCapturada(
    HttpMethod Metodo,
    Uri Uri,
    Dictionary<string, string> Encabezados,
    string? Cuerpo,
    string? TipoDeContenido);

/// <summary>Un destino HTTP de mentira: contesta lo que se le programe y guarda lo que le mandan.</summary>
internal sealed class DestinoFalso(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    public List<PeticionCapturada> Peticiones { get; } = [];

    public static DestinoFalso Responde(HttpStatusCode estado, string cuerpo = "", Action<HttpResponseMessage>? ajustar = null) =>
        new((_, _) =>
        {
            var respuesta = new HttpResponseMessage(estado) { Content = new StringContent(cuerpo, Encoding.UTF8, "text/plain") };
            ajustar?.Invoke(respuesta);
            return Task.FromResult(respuesta);
        });

    public static DestinoFalso Falla(Exception excepcion) => new((_, _) => Task.FromException<HttpResponseMessage>(excepcion));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var encabezados = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        Peticiones.Add(new PeticionCapturada(
            request.Method,
            request.RequestUri!,
            encabezados,
            request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
            request.Content?.Headers.ContentType?.ToString()));
        return await responder(request, cancellationToken);
    }
}
