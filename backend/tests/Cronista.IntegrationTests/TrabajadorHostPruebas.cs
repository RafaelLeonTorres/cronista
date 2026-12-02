using System.Net;
using Cronista.Core.Ejecuciones;
using Cronista.IntegrationTests.Apoyo;
using Cronista.Trabajador.Servicios;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cronista.IntegrationTests;

/// <summary>El trabajador arrancado como en producción (los servicios de fondo, la configuración y el DI de verdad) contra una base de datos real.</summary>
[Collection(ColeccionDePostgres.Nombre)]
public class TrabajadorHostPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    // Ejecutor está en el ensamblado del trabajador: WebApplicationFactory solo necesita un tipo de ahí para encontrar la aplicación.
    private WebApplicationFactory<Ejecutor> Fabrica(Action<IWebHostBuilder>? ajustar = null) =>
        new WebApplicationFactory<Ejecutor>().WithWebHostBuilder(constructor =>
        {
            constructor.UseSetting("ConnectionStrings:Cronista", _escenario.CadenaDeConexion);
            constructor.UseSetting("Trabajador:SondeoMilisegundos", "100");
            constructor.UseSetting("Trabajador:LatidoDelTrabajadorSegundos", "1");
            constructor.UseSetting("Trabajador:EsperarEsquemaSegundos", "20");
            constructor.UseSetting("Logging:LogLevel:Default", "Warning");
            ajustar?.Invoke(constructor);
        });

    [Fact]
    public async Task El_trabajador_arranca_corre_lo_que_hay_en_cola_responde_en_salud_y_al_apagarse_se_anota_detenido()
    {
        var tarea = await _escenario.TareaAsync(
            tipo: "falla", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""", programacion: new Core.Programaciones.ProgramacionManual());
        var ejecucion = await _escenario.EjecucionAsync(tarea, programadaPara: DateTimeOffset.UtcNow);
        // El host usa el reloj de verdad: la ejecución debe estar disponible desde ya.
        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET disponible_desde = now() - interval '1 minute' WHERE id = '{ejecucion.Id}'");

        await using (var fabrica = Fabrica())
        {
            using var cliente = fabrica.CreateClient();

            await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.Exitosa);

            var salud = await cliente.GetAsync("/salud");
            Assert.Equal(HttpStatusCode.OK, salud.StatusCode);
            var cuerpo = await salud.Content.ReadAsStringAsync();
            Assert.Contains("\"estado\":\"ok\"", cuerpo);
            Assert.DoesNotContain("Server", salud.Headers.Select(h => h.Key));

            // Late en la base de datos mientras está vivo.
            using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await _escenario.ConsultarAsync<long>("SELECT count(*) FROM trabajadores WHERE detenido_en IS NULL") == 0)
            {
                await Task.Delay(50, limite.Token);
            }
        }

        // Al apagarse el host, el trabajador se marca detenido.
        Assert.Equal(1, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM trabajadores WHERE detenido_en IS NOT NULL"));
        Assert.Equal(0, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM trabajadores WHERE detenido_en IS NULL"));
    }

    [Fact]
    public async Task El_catalogo_del_trabajador_tiene_los_cuatro_tipos()
    {
        await using var fabrica = Fabrica();
        using var cliente = fabrica.CreateClient();

        var catalogo = fabrica.Services.GetService(typeof(Core.Manejadores.CatalogoDeManejadores)) as Core.Manejadores.CatalogoDeManejadores;

        Assert.NotNull(catalogo);
        Assert.Equal(["espera", "falla", "http", "purga"], catalogo.Claves);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Una_configuracion_absurda_impide_arrancar()
    {
        await using var fabrica = Fabrica(constructor => constructor.UseSetting("Trabajador:Concurrencia", "0"));

        var error = Assert.ThrowsAny<Exception>(() => fabrica.CreateClient());

        Assert.Contains("Concurrencia", error.ToString());
    }
}
