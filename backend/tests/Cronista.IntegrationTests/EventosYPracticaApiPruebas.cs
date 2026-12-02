using System.Net;
using Cronista.Core.Ejecuciones;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class EventosApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    /// <summary>Lee un flujo de eventos del servidor (SSE) de a un evento.</summary>
    private sealed class LectorDeEventos(StreamReader lector, CancellationToken cancelacion)
    {
        public async Task<(string Tipo, string Datos)> SiguienteAsync()
        {
            string? tipo = null;
            string? datos = null;
            while (true)
            {
                var linea = await lector.ReadLineAsync(cancelacion) ?? throw new EndOfStreamException("El flujo de eventos se cerró.");
                if (linea.StartsWith("event:", StringComparison.Ordinal))
                {
                    tipo = linea["event:".Length..].Trim();
                }
                else if (linea.StartsWith("data:", StringComparison.Ordinal))
                {
                    datos = linea["data:".Length..].Trim();
                }
                else if (linea.Length == 0 && tipo is not null)
                {
                    return (tipo, datos ?? "");
                }
            }
        }

        /// <summary>Lee eventos hasta uno del tipo que se pide (saltándose los de latido y los demás).</summary>
        public async Task<(string Tipo, string Datos)> HastaAsync(string tipoBuscado)
        {
            while (true)
            {
                var evento = await SiguienteAsync();
                if (evento.Tipo == tipoBuscado)
                {
                    return evento;
                }
            }
        }
    }

    private async Task<(HttpResponseMessage Respuesta, LectorDeEventos Lector)> AbrirAsync(CancellationToken cancelacion, ApiDePrueba? api = null)
    {
        api ??= _api;
        var respuesta = await api.Cliente.GetAsync("/api/eventos", HttpCompletionOption.ResponseHeadersRead, cancelacion);
        var flujo = await respuesta.Content.ReadAsStreamAsync(cancelacion);
        return (respuesta, new LectorDeEventos(new StreamReader(flujo), cancelacion));
    }

    [Fact]
    public async Task El_flujo_de_eventos_se_abre_con_las_cabeceras_de_un_SSE_y_dice_que_esta_listo()
    {
        await _api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var (respuesta, lector) = await AbrirAsync(limite.Token);
        using (respuesta)
        {
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            Assert.Equal("text/event-stream", respuesta.Content.Headers.ContentType!.MediaType);
            Assert.Contains("no-store", respuesta.Headers.CacheControl!.ToString());
            Assert.Equal("no", respuesta.Headers.GetValues("X-Accel-Buffering").Single());
            Assert.Equal("listo", (await lector.SiguienteAsync()).Tipo);
        }
    }

    [Fact]
    public async Task Crear_una_tarea_avisa_con_un_evento_de_tareas_que_lleva_su_id()
    {
        await _api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (respuesta, lector) = await AbrirAsync(limite.Token);
        using (respuesta)
        {
            await lector.HastaAsync("listo");

            var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Dispara un aviso"));
            var evento = await lector.HastaAsync("tareas");

            Assert.Contains((string)tarea["id"]!, evento.Datos);
        }
    }

    [Fact]
    public async Task Ejecutar_ahora_y_cada_cambio_de_una_ejecucion_avisan_con_eventos_de_ejecuciones()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Con ejecuciones", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }"""));
        await _api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (respuesta, lector) = await AbrirAsync(limite.Token);
        using (respuesta)
        {
            await lector.HastaAsync("listo");

            using (var ejecutar = await _api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar"))
            {
                Assert.Equal(HttpStatusCode.Accepted, ejecutar.StatusCode);
            }

            var alCrear = await lector.HastaAsync("ejecuciones");
            Assert.Contains((string)tarea["id"]!, alCrear.Datos);

            // El trabajador la reclama y la termina: cada cambio avisa.
            var trabajador = new TrabajadorDePrueba(_api.Escenario);
            await trabajador.Ejecutor.CicloAsync(default);
            await trabajador.Ejecutor.EsperarALasQueCorrenAsync();
            Assert.Equal("ejecuciones", (await lector.HastaAsync("ejecuciones")).Tipo);
        }
    }

    [Fact]
    public async Task Los_latidos_de_los_trabajadores_avisan_con_un_evento_de_trabajadores()
    {
        await _api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (respuesta, lector) = await AbrirAsync(limite.Token);
        using (respuesta)
        {
            await lector.HastaAsync("listo");

            await _api.Escenario.Trabajadores.LatirAsync(
                new InstanciaDeTrabajador("trabajador-a", "h", "1", 4, 0, _api.Escenario.Ahora), _api.Escenario.Ahora, CancellationToken.None);

            Assert.Equal("trabajadores", (await lector.HastaAsync("trabajadores")).Tipo);
        }
    }

    [Fact]
    public async Task Con_el_maximo_de_conexiones_abiertas_la_siguiente_recibe_un_503_con_Retry_After()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:ConexionesDeEventos"] = "1" });
        await api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (primera, lector) = await AbrirAsync(limite.Token, api);
        using (primera)
        {
            await lector.HastaAsync("listo");

            using var segunda = await api.Cliente.GetAsync("/api/eventos", HttpCompletionOption.ResponseHeadersRead, limite.Token);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, segunda.StatusCode);
            Assert.Equal("5", segunda.Headers.GetValues("Retry-After").Single());
            Assert.Contains("demasiadas conexiones", (string?)(await ApiDePrueba.JsonAsync(segunda))["detail"]);
        }
    }

    [Fact]
    public async Task Al_cerrar_la_conexion_se_libera_su_lugar()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:ConexionesDeEventos"] = "1" });
        await api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (primera, lector) = await AbrirAsync(limite.Token, api);
        await lector.HastaAsync("listo");
        Assert.Equal(1, api.Concentrador.Suscriptores);

        primera.Dispose();
        using var espera = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (api.Concentrador.Suscriptores > 0)
        {
            await Task.Delay(20, espera.Token);
        }

        var (segunda, _) = await AbrirAsync(limite.Token, api);
        using (segunda)
        {
            Assert.Equal(HttpStatusCode.OK, segunda.StatusCode);
        }
    }

    [Fact]
    public async Task Si_se_cae_la_conexion_con_la_base_de_datos_se_reconecta_y_avisa_con_un_evento_reconectado()
    {
        await _api.EsperarEscuchaAsync();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (respuesta, lector) = await AbrirAsync(limite.Token);
        using (respuesta)
        {
            await lector.HastaAsync("listo");

            // Se le corta la conexión a la API que escucha los avisos (como un reinicio de PostgreSQL).
            await _api.Escenario.EjecutarSqlAsync(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE query ILIKE 'LISTEN%' AND pid <> pg_backend_pid()");

            Assert.Equal("reconectado", (await lector.HastaAsync("reconectado")).Tipo);

            // Y los avisos vuelven a llegar.
            await _api.CrearTareaAsync(Cuerpos.Tarea("Después de reconectar"));
            Assert.Equal("tareas", (await lector.HastaAsync("tareas")).Tipo);
        }
    }
}

[Collection(ColeccionDePostgres.Nombre)]
public class PracticaApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private async Task<HttpStatusCode> LlamarAsync(string ruta, string metodo = "GET")
    {
        using var peticion = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        using var respuesta = await _api.Cliente.SendAsync(peticion);
        return respuesta.StatusCode;
    }

    [Fact]
    public async Task Ok_siempre_responde_200_con_get_y_con_post()
    {
        Assert.Equal(HttpStatusCode.OK, await LlamarAsync("/api/practica/ok"));
        Assert.Equal(HttpStatusCode.OK, await LlamarAsync("/api/practica/ok", "POST"));
    }

    [Fact]
    public async Task Inestable_falla_las_primeras_llamadas_de_cada_clave_y_despues_responde_bien()
    {
        var estados = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            estados.Add(await LlamarAsync("/api/practica/inestable?clave=a&fallos=2"));
        }

        Assert.Equal(
            [HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, HttpStatusCode.OK],
            estados);

        // Otra clave empieza de cero.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await LlamarAsync("/api/practica/inestable?clave=b&fallos=2"));
    }

    [Fact]
    public async Task Inestable_explica_en_que_llamada_va()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/practica/inestable?clave=explica&fallos=3");

        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal("El servicio no está disponible", (string?)problema["title"]);
        Assert.Contains("la llamada 1 de las 3 que fallan", (string?)problema["detail"]);
    }

    [Fact]
    public async Task Limitado_responde_429_con_Retry_After_la_primera_vez_y_despues_200()
    {
        using var primera = await _api.Cliente.GetAsync("/api/practica/limitado?clave=k");
        Assert.Equal(HttpStatusCode.TooManyRequests, primera.StatusCode);
        Assert.Equal("15", primera.Headers.GetValues("Retry-After").Single());

        Assert.Equal(HttpStatusCode.OK, await LlamarAsync("/api/practica/limitado?clave=k"));

        using var otra = await _api.Cliente.GetAsync("/api/practica/limitado?clave=otra&esperar=3");
        Assert.Equal("3", otra.Headers.GetValues("Retry-After").Single());
    }

    [Fact]
    public async Task Permanente_siempre_responde_422_y_error_siempre_500()
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await LlamarAsync("/api/practica/permanente"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await LlamarAsync("/api/practica/permanente"));
        Assert.Equal(HttpStatusCode.InternalServerError, await LlamarAsync("/api/practica/error"));
    }

    [Fact]
    public async Task Lento_tarda_lo_que_se_le_pide()
    {
        var inicio = DateTimeOffset.UtcNow;

        Assert.Equal(HttpStatusCode.OK, await LlamarAsync("/api/practica/lento?ms=300"));

        Assert.True(DateTimeOffset.UtcNow - inicio >= TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Una_clave_demasiado_larga_es_un_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, await LlamarAsync($"/api/practica/inestable?clave={new string('x', 101)}"));
        Assert.Equal(HttpStatusCode.BadRequest, await LlamarAsync($"/api/practica/limitado?clave={new string('x', 101)}"));
    }

    [Fact]
    public async Task El_servicio_de_practica_no_cuenta_para_el_limite_de_solicitudes()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:Solicitudes:Leer"] = "2", ["Limites:Solicitudes:Global"] = "2" });

        for (var i = 0; i < 6; i++)
        {
            using var respuesta = await api.Cliente.GetAsync("/api/practica/ok");
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        }
    }

    [Fact]
    public async Task La_tarea_http_de_ejemplo_encaja_con_el_servicio_de_practica_y_sale_bien_a_la_tercera()
    {
        // Lo que hace la tarea "Servicio inestable" del sembrado: la misma clave (el id de la ejecución) en cada intento.
        var estados = new List<HttpStatusCode>();
        var clave = Guid.NewGuid();
        for (var intento = 1; intento <= 3; intento++)
        {
            estados.Add(await LlamarAsync($"/api/practica/inestable?clave={clave}&fallos=2"));
        }

        Assert.Equal([HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK], estados);
    }
}
