using System.Net;
using System.Text;
using Cronista.Core.Manejadores;
using Cronista.Core.Tareas;
using Cronista.Datos.Manejadores;
using Cronista.Datos.Siembra;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class SeguridadApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task La_API_no_dice_que_servidor_es()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/health");

        Assert.False(respuesta.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Una_ruta_que_no_existe_es_un_404_en_problem_json_en_espanol()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/nada");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType!.MediaType);
        Assert.Equal("No se encontró lo que pides", (string?)(await ApiDePrueba.JsonAsync(respuesta))["title"]);
    }

    [Fact]
    public async Task Un_metodo_que_la_ruta_no_acepta_es_un_405()
    {
        using var respuesta = await _api.Cliente.DeleteAsync("/api/tipos");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, respuesta.StatusCode);
    }

    [Fact]
    public async Task Un_cuerpo_de_mas_de_64_KB_es_un_413_sin_leerlo_entero()
    {
        var enorme = new string('x', 70 * 1024);

        using var respuesta = await _api.PostAsync("/api/tareas", $$"""{ "nombre": "{{enorme}}" }""");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
        Assert.Equal("El contenido es demasiado grande", (string?)(await ApiDePrueba.JsonAsync(respuesta))["title"]);
    }

    [Fact]
    public async Task Un_cuerpo_sin_longitud_declarada_tambien_se_corta_al_pasar_del_tope()
    {
        var enorme = new string('x', 70 * 1024);
        using var contenido = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes($$"""{ "nombre": "{{enorme}}" }""")));
        contenido.Headers.ContentType = new("application/json");
        contenido.Headers.ContentLength = null;
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/tareas") { Content = contenido };
        peticion.Headers.TransferEncodingChunked = true;

        using var respuesta = await _api.Cliente.SendAsync(peticion);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, respuesta.StatusCode);
    }

    [Fact]
    public async Task Pasado_el_limite_de_lectura_responde_429_con_Retry_After_y_sin_afectar_a_la_salud()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:Solicitudes:Leer"] = "3" });

        for (var i = 0; i < 3; i++)
        {
            using var bien = await api.Cliente.GetAsync("/api/tipos");
            Assert.Equal(HttpStatusCode.OK, bien.StatusCode);
        }

        using var limitada = await api.Cliente.GetAsync("/api/tipos");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitada.StatusCode);
        Assert.True(int.Parse(limitada.Headers.GetValues("Retry-After").Single()) >= 1);
        var problema = await ApiDePrueba.JsonAsync(limitada);
        Assert.Equal("Demasiadas solicitudes", (string?)problema["title"]);
        Assert.Contains("Espera", (string?)problema["detail"]);

        // La salud y los eventos no cuentan; escribir tiene su propia cubeta.
        using var salud = await api.Cliente.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, salud.StatusCode);
        using var escritura = await api.PostAsync("/api/reintentos/vista-previa", "{}");
        Assert.Equal(HttpStatusCode.OK, escritura.StatusCode);
    }

    [Fact]
    public async Task Cada_cliente_tiene_su_propia_cuota_segun_la_IP_que_manda_nginx()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:Solicitudes:Leer"] = "2" });

        async Task<HttpStatusCode> DesdeAsync(string ip)
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/tipos");
            peticion.Headers.Add("X-Forwarded-For", ip);
            peticion.Headers.Add("X-Forwarded-Proto", "http");
            using var respuesta = await api.Cliente.SendAsync(peticion);
            return respuesta.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await DesdeAsync("203.0.113.10"));
        Assert.Equal(HttpStatusCode.OK, await DesdeAsync("203.0.113.10"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await DesdeAsync("203.0.113.10"));
        Assert.Equal(HttpStatusCode.OK, await DesdeAsync("203.0.113.11"));
    }

    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("::ffff:10.1.2.3", "10.1.2.3")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    public void La_clave_del_cliente_agrupa_las_IPv6_por_su_prefijo_y_trata_igual_a_las_IPv4_mapeadas(string ip, string clave)
    {
        Assert.Equal(clave, Cronista.Api.Seguridad.LimiteDeSolicitudes.ClaveDeCliente(IPAddress.Parse(ip)));
    }

    [Fact]
    public async Task La_descripcion_OpenAPI_y_la_pagina_para_probar_la_API_estan_publicadas()
    {
        var openapi = await _api.GetJsonAsync("/api/openapi/v1.json");
        var rutas = openapi["paths"]!.AsObject().Select(par => par.Key).ToArray();

        Assert.Contains("/api/tareas", rutas);
        Assert.Contains("/api/tareas/{id}/ejecutar", rutas);
        Assert.Contains("/api/ejecuciones/{id}/reintentar", rutas);
        Assert.Contains("/api/panel/resumen", rutas);
        Assert.Contains("/api/eventos", rutas);

        using var scalar = await _api.Cliente.GetAsync("/api/scalar");
        Assert.Equal(HttpStatusCode.OK, scalar.StatusCode);
        Assert.Contains("Cronista: API", await scalar.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Un_valor_de_enum_que_no_existe_es_un_400()
    {
        using var respuesta = await _api.PostAsync(
            "/api/tareas", Cuerpos.Tarea("Con traslape raro", extra: """ "traslape": "volando" """));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task Un_numero_donde_va_el_nombre_de_un_enum_tampoco_se_acepta()
    {
        using var respuesta = await _api.PostAsync("/api/tareas", Cuerpos.Tarea("Con traslape numérico", extra: """ "traslape": 1 """));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }
}

[Collection(ColeccionDePostgres.Nombre)]
public class SembradoApiPruebas(ServidorPostgres servidor)
{
    private static string[] Nombres(System.Text.Json.Nodes.JsonNode pagina) =>
        [.. pagina["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).Order()];

    [Fact]
    public async Task Una_base_vacia_se_siembra_con_las_tareas_de_ejemplo_y_la_purga_del_sistema()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true);

        var tareas = await api.GetJsonAsync("/api/tareas?tamano=100");

        Assert.Equal(8, (int?)tareas["total"]);
        Assert.Equal(
            [
                "Cobro rechazado", "Falla y se recupera", "Latido del servicio", "Limpieza del historial", "Reporte nocturno de ventas",
                "Servicio con límite de uso", "Servicio inestable", "Sincronización lenta",
            ],
            Nombres(tareas));
        var elementos = tareas["elementos"]!.AsArray();
        Assert.All(elementos, t =>
        {
            Assert.True((bool?)t!["activa"]);
            Assert.NotNull(t["proximaEjecucion"]);
            Assert.False(string.IsNullOrWhiteSpace((string?)t["programacionEnPalabras"]));
        });
        Assert.Equal(["Limpieza del historial"], elementos.Where(t => (bool)t!["esDelSistema"]!).Select(t => (string)t!["nombre"]!).ToArray());
    }

    [Fact]
    public async Task Todas_las_tareas_de_ejemplo_pasan_la_validacion_de_la_API()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor);
        var catalogo = new CatalogoDeManejadores(
            [new ManejadorHttp(new HttpClient()), new ManejadorEspera(), new ManejadorFalla(), new ManejadorPurga(api.Escenario.Datos)]);
        var validador = new ValidadorDeTarea(catalogo);

        foreach (var (definicion, _) in EjemplosDeTareas.Crear("http://api:8080/api/practica"))
        {
            Assert.Empty(validador.Validar(definicion));
        }
    }

    [Fact]
    public async Task Las_tareas_http_de_ejemplo_llaman_al_servicio_de_practica_de_la_configuracion()
    {
        await using var api = await ApiDePrueba.CrearAsync(
            servidor, sembrarEjemplos: true, ajustes: new() { ["Datos:UrlDeLaPractica"] = "http://servicio-de-practica:9000/api/practica/" });

        var tareas = await api.GetJsonAsync("/api/tareas?tipo=http&tamano=100");
        var urls = tareas["elementos"]!.AsArray()
            .Select(t => (string)api.GetJsonAsync($"/api/tareas/{t!["id"]}").GetAwaiter().GetResult()["parametros"]!["url"]!)
            .ToArray();

        Assert.NotEmpty(urls);
        Assert.All(urls, url => Assert.StartsWith("http://servicio-de-practica:9000/api/practica/", url));
    }

    [Fact]
    public async Task Arrancar_otra_vez_la_API_sobre_la_misma_base_no_duplica_nada_y_no_resucita_lo_que_se_borro()
    {
        var escenario = await servidor.CrearEscenarioAsync();
        await using (var primera = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, escenario: escenario))
        {
            var borrar = (await primera.GetJsonAsync("/api/tareas?q=Latido"))["elementos"]![0]!;
            using var borrada = await primera.Cliente.DeleteAsync($"/api/tareas/{borrar["id"]}");
            Assert.Equal(HttpStatusCode.NoContent, borrada.StatusCode);
        }

        await using var segunda = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, escenario: escenario);
        var tareas = await segunda.GetJsonAsync("/api/tareas?tamano=100");

        Assert.Equal(7, (int?)tareas["total"]);
        Assert.DoesNotContain("Latido del servicio", Nombres(tareas));
        await escenario.DisposeAsync();
    }

    [Fact]
    public async Task Sin_ejemplos_solo_queda_la_purga_del_historial()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: false);

        var tareas = await api.GetJsonAsync("/api/tareas");

        Assert.Equal(["Limpieza del historial"], Nombres(tareas));
    }

    [Fact]
    public async Task Con_el_historial_de_ejemplo_el_panel_no_arranca_vacio_y_reiniciar_la_API_no_lo_duplica()
    {
        var escenario = await servidor.CrearEscenarioAsync();
        var conHistorial = new Dictionary<string, string> { ["Datos:HistorialDeEjemplo"] = "true" };
        int total;
        await using (var primera = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, ajustes: conHistorial, escenario: escenario))
        {
            var ejecuciones = await primera.GetJsonAsync("/api/ejecuciones?tamano=1");
            total = (int)ejecuciones["total"]!;
            Assert.InRange(total, 1_000, 1_200);
            Assert.Equal("ejemplo", (string?)ejecuciones["elementos"]![0]!["origen"]);

            // La semana se nota en el resumen y en la gráfica: casi todo salió bien, y hay fallos de las tareas que fallan a propósito.
            var resumen = await primera.GetJsonAsync("/api/panel/resumen?horas=168");
            Assert.True((int)resumen["exitosas"]! > 800);
            Assert.True((int)resumen["fallidas"]! > 50);
            Assert.True((double)resumen["porcentajeDeExito"]! is > 90 and < 100);
            var serie = await primera.GetJsonAsync("/api/panel/serie?horas=168");
            // Con siete días las franjas son de seis horas: 28 (o 29, si la primera queda cortada), casi todas con ejecuciones.
            var puntos = serie["puntos"]!.AsArray();
            Assert.InRange(puntos.Count, 28, 29);
            Assert.True(puntos.Count(p => (int)p!["exitosas"]! > 0) >= 27);

            // Una ejecución que se reintentó se ve completa: tres intentos, los dos primeros fallidos, con su salida.
            var inestable = (await primera.GetJsonAsync("/api/tareas?q=inestable"))["elementos"]![0]!["id"];
            var ultima = (await primera.GetJsonAsync($"/api/ejecuciones?tareaId={inestable}&tamano=1"))["elementos"]![0]!["id"];
            var detalle = await primera.GetJsonAsync($"/api/ejecuciones/{ultima}");
            Assert.Equal(["fallido", "fallido", "exitoso"], detalle["intentos"]!.AsArray().Select(i => (string)i!["estado"]!).ToArray());
            Assert.Contains("Respuesta 503 Service Unavailable", (string)detalle["intentos"]![0]!["salida"]!);
            Assert.False((bool)detalle["puedeReintentar"]!);

            // El historial de ejemplo no estorba a lo que sigue: cada tarea conserva su próxima hora.
            var tareas = await primera.GetJsonAsync("/api/tareas?tamano=100");
            Assert.All(tareas["elementos"]!.AsArray(), t => Assert.NotNull(t!["proximaEjecucion"]));
        }

        await using var segunda = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, ajustes: conHistorial, escenario: escenario);
        Assert.Equal(total, (int)(await segunda.GetJsonAsync("/api/ejecuciones?tamano=1"))["total"]!);
        await escenario.DisposeAsync();
    }

    [Fact]
    public async Task Sin_el_historial_de_ejemplo_la_base_arranca_sin_ejecuciones()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true);

        Assert.Equal(0, (int)(await api.GetJsonAsync("/api/ejecuciones"))["total"]!);
    }

    [Fact]
    public async Task Dos_APIs_que_arrancan_a_la_vez_sobre_una_base_vacia_la_siembran_una_sola_vez()
    {
        var escenario = await servidor.CrearEscenarioAsync();
        await using var primera = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, escenario: escenario);
        await using var segunda = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, escenario: escenario);
        await using var tercera = await ApiDePrueba.CrearAsync(servidor, sembrarEjemplos: true, escenario: escenario);

        Assert.Equal(8, (int?)(await primera.GetJsonAsync("/api/tareas"))["total"]);
        await escenario.DisposeAsync();
    }
}
