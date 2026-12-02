using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Cronista.Api;
using Cronista.Api.Eventos;
using Cronista.Core.Comun;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cronista.IntegrationTests.Apoyo;

/// <summary>
/// La API real (sus endpoints, su validación, sus límites) contra una base de datos real. Comparte el reloj de mentira del
/// <see cref="Escenario"/>: lo que la API calcula con la hora (la próxima ejecución, las ventanas del panel) es exacto.
/// </summary>
public sealed class ApiDePrueba : IAsyncDisposable
{
    private readonly bool _poseeElEscenario;

    private ApiDePrueba(Escenario escenario, WebApplicationFactory<AplicacionDeLaApi> fabrica, bool poseeElEscenario)
    {
        Escenario = escenario;
        Fabrica = fabrica;
        _poseeElEscenario = poseeElEscenario;
        Cliente = fabrica.CreateClient();
    }

    public Escenario Escenario { get; }

    public WebApplicationFactory<AplicacionDeLaApi> Fabrica { get; }

    public HttpClient Cliente { get; }

    /// <param name="sembrarEjemplos">Con <c>false</c> (lo que usan casi todas las pruebas) solo se siembra la purga del sistema.</param>
    /// <param name="ajustes">Valores de configuración que se suman o reemplazan (por ejemplo, <c>Limites:Tareas</c>).</param>
    /// <param name="escenario">Una base de datos que ya existe (para arrancar la API otra vez sobre la misma); no se desecha con la API.</param>
    public static async Task<ApiDePrueba> CrearAsync(
        ServidorPostgres servidor, bool sembrarEjemplos = false, Dictionary<string, string>? ajustes = null, Escenario? escenario = null)
    {
        var poseeElEscenario = escenario is null;
        escenario ??= await servidor.CrearEscenarioAsync();
        var fabrica = new WebApplicationFactory<AplicacionDeLaApi>().WithWebHostBuilder(constructor =>
        {
            constructor.UseSetting("ConnectionStrings:Cronista", escenario.CadenaDeConexion);
            constructor.UseSetting("Datos:SembrarEjemplos", sembrarEjemplos ? "true" : "false");
            constructor.UseSetting("Datos:HistorialDeEjemplo", "false");
            constructor.UseSetting("Logging:LogLevel:Default", "Warning");
            constructor.UseSetting("FORWARDEDHEADERS_ENABLED", "true");

            // Límites altos: las pruebas del 429 los bajan en su propia copia.
            foreach (var cubeta in new[] { "Leer", "Escribir", "Global" })
            {
                constructor.UseSetting($"Limites:Solicitudes:{cubeta}", "1000000");
            }

            foreach (var (clave, valor) in ajustes ?? [])
            {
                constructor.UseSetting(clave, valor);
            }

            constructor.ConfigureTestServices(servicios =>
            {
                servicios.RemoveAll<TimeProvider>();
                servicios.AddSingleton<TimeProvider>(escenario.Reloj);
            });
        });

        return new ApiDePrueba(escenario, fabrica, poseeElEscenario);
    }

    public async Task<HttpResponseMessage> PostAsync(string ruta, string? json = null) =>
        await Cliente.PostAsync(ruta, json is null ? null : new StringContent(json, Encoding.UTF8, "application/json"));

    public async Task<HttpResponseMessage> PutAsync(string ruta, string json) =>
        await Cliente.PutAsync(ruta, new StringContent(json, Encoding.UTF8, "application/json"));

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage respuesta) =>
        JsonNode.Parse(await respuesta.Content.ReadAsStringAsync())!;

    public async Task<JsonNode> GetJsonAsync(string ruta)
    {
        using var respuesta = await Cliente.GetAsync(ruta);
        Assert.True(respuesta.IsSuccessStatusCode, $"GET {ruta} respondió {(int)respuesta.StatusCode}: {await respuesta.Content.ReadAsStringAsync()}");
        return await JsonAsync(respuesta);
    }

    /// <summary>Crea una tarea por la API y devuelve su JSON; falla si la API no la acepta.</summary>
    public async Task<JsonNode> CrearTareaAsync(string json)
    {
        using var respuesta = await PostAsync("/api/tareas", json);
        Assert.True(respuesta.StatusCode == System.Net.HttpStatusCode.Created, $"POST /api/tareas respondió {(int)respuesta.StatusCode}: {await respuesta.Content.ReadAsStringAsync()}");
        return await JsonAsync(respuesta);
    }

    public ConcentradorDeEventos Concentrador => Fabrica.Services.GetRequiredService<ConcentradorDeEventos>();

    /// <summary>Espera a que la API esté escuchando los avisos de PostgreSQL: los que ocurren antes no llegan.</summary>
    public async Task EsperarEscuchaAsync()
    {
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!Concentrador.Escuchando)
        {
            await Task.Delay(20, limite.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Cliente.Dispose();
        await Fabrica.DisposeAsync();
        if (_poseeElEscenario)
        {
            await Escenario.DisposeAsync();
        }
    }
}

/// <summary>Los cuerpos JSON de las solicitudes más comunes, para que las pruebas se lean de un vistazo.</summary>
public static class Cuerpos
{
    public const string CadaCincoMinutos = """{ "tipo": "cron", "expresion": "*/5 * * * *", "zonaHoraria": "UTC" }""";

    public const string UnaFalla = """{ "fallosAntesDeExito": 1, "duracionMs": 0 }""";

    public const string ReintentosFijos =
        """{ "maximoDeIntentos": 3, "estrategia": "fija", "esperaInicialSegundos": 5, "esperaMaximaSegundos": 60, "jitter": "ninguno" }""";

    public static string Tarea(
        string nombre = "Una tarea",
        string tipo = "falla",
        string? parametros = null,
        string? programacion = null,
        string? reintentos = null,
        string? extra = null) =>
        $$"""
        {
          "nombre": "{{nombre}}",
          "tipo": "{{tipo}}",
          "parametros": {{parametros ?? UnaFalla}},
          "programacion": {{programacion ?? CadaCincoMinutos}},
          "reintentos": {{reintentos ?? ReintentosFijos}}
          {{(extra is null ? "" : "," + extra)}}
        }
        """;
}
