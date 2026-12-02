using System.Net;
using System.Net.Http.Headers;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Core.Red;
using Cronista.UnitTests.Apoyo;

namespace Cronista.UnitTests.Manejadores;

public class ManejadorHttpValidacionPruebas
{
    private static readonly ManejadorHttp Manejador = new(new HttpClient());

    private static IReadOnlyList<ErrorDeCampo> Validar(string json) => Manejador.Validar(ElementosJson.Desde(json));

    [Fact]
    public void El_ejemplo_del_tipo_es_valido()
    {
        Assert.Empty(Manejador.Validar(Manejador.Descripcion.ParametrosDeEjemplo));
    }

    [Fact]
    public void Con_solo_la_URL_basta()
    {
        Assert.Empty(Validar("""{ "url": "https://example.com/salud" }"""));
    }

    [Fact]
    public void Aceptan_marcadores_en_la_URL()
    {
        Assert.Empty(Validar("""{ "url": "http://api:8080/api/practica/inestable?clave={{ejecucion}}&n={{intento}}" }"""));
    }

    [Theory]
    [InlineData("""{ }""", "url")]
    [InlineData("""{ "url": "" }""", "url")]
    [InlineData("""{ "url": "ftp://example.com/archivo" }""", "url")]
    [InlineData("""{ "url": "example.com/salud" }""", "url")]
    [InlineData("""{ "url": "file:///etc/passwd" }""", "url")]
    [InlineData("""{ "url": "https://usuario:clave@example.com/" }""", "url")]
    [InlineData("""{ "url": "https://example.com/{{usuario}}" }""", "url")]
    [InlineData("""{ "url": "https://example.com/{{secreto:TOKEN}}" }""", "url")]
    public void Una_URL_que_no_sirve_se_explica(string json, string campo)
    {
        var errores = Validar(json);

        Assert.Contains(errores, error => error.Campo == campo);
    }

    [Fact]
    public void El_metodo_debe_ser_uno_de_los_conocidos()
    {
        var error = Assert.Single(Validar("""{ "metodo": "TRACE", "url": "https://example.com/" }"""));

        Assert.Equal("metodo", error.Campo);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public void Get_y_head_no_llevan_cuerpo(string metodo)
    {
        var error = Assert.Single(Validar($$"""{ "metodo": "{{metodo}}", "url": "https://example.com/", "cuerpo": "{}" }"""));

        Assert.Equal("cuerpo", error.Campo);
    }

    [Fact]
    public void Post_si_lleva_cuerpo_y_se_limita_su_tamano()
    {
        Assert.Empty(Validar("""{ "metodo": "POST", "url": "https://example.com/", "cuerpo": "{\"a\":1}" }"""));

        var grande = new string('x', 8 * 1024 + 1);
        var error = Assert.Single(Validar($$"""{ "metodo": "POST", "url": "https://example.com/", "cuerpo": "{{grande}}" }"""));
        Assert.Equal("cuerpo", error.Campo);
    }

    [Theory]
    [InlineData("Authorization", "Bearer abc123")]
    [InlineData("authorization", "Bearer abc123")]
    [InlineData("X-Api-Key", "abc123")]
    [InlineData("Cookie", "sesion=abc")]
    [InlineData("X-Auth-Token", "abc")]
    [InlineData("Proxy-Authorization", "Basic abc")]
    public void Un_encabezado_sensible_con_un_valor_literal_se_rechaza(string nombre, string valor)
    {
        var errores = Validar($$"""{ "url": "https://example.com/", "encabezados": { "{{nombre}}": "{{valor}}" } }""");

        var error = Assert.Single(errores);
        Assert.Equal($"encabezados.{nombre}", error.Campo);
        Assert.Contains("secreto", error.Mensaje);
    }

    [Theory]
    [InlineData("Authorization", "Bearer {{secreto:TOKEN_DESTINO}}")]
    [InlineData("X-Api-Key", "{{secreto:LLAVE}}")]
    public void Un_encabezado_sensible_con_un_secreto_se_acepta(string nombre, string valor)
    {
        Assert.Empty(Validar($$"""{ "url": "https://example.com/", "encabezados": { "{{nombre}}": "{{valor}}" } }"""));
    }

    [Fact]
    public void Un_encabezado_normal_acepta_texto_literal()
    {
        Assert.Empty(Validar("""{ "url": "https://example.com/", "encabezados": { "Accept": "application/json", "X-Origen": "cronista" } }"""));
    }

    [Theory]
    [InlineData("Host")]
    [InlineData("Content-Length")]
    [InlineData("Transfer-Encoding")]
    [InlineData("Idempotency-Key")]
    [InlineData("User-Agent")]
    public void Los_encabezados_que_pone_Cronista_no_se_pueden_cambiar(string nombre)
    {
        var error = Assert.Single(Validar($$"""{ "url": "https://example.com/", "encabezados": { "{{nombre}}": "x" } }"""));

        Assert.Equal($"encabezados.{nombre}", error.Campo);
    }

    [Fact]
    public void Un_nombre_de_encabezado_con_caracteres_raros_se_rechaza()
    {
        var error = Assert.Single(Validar("""{ "url": "https://example.com/", "encabezados": { "X Malo:\r\nInyeccion": "x" } }"""));

        Assert.Equal("encabezados", error.Campo);
    }

    [Fact]
    public void Un_valor_de_encabezado_con_salto_de_linea_se_rechaza()
    {
        var error = Assert.Single(Validar("""{ "url": "https://example.com/", "encabezados": { "X-Valor": "a\r\nSet-Cookie: b" } }"""));

        Assert.Equal("encabezados.X-Valor", error.Campo);
    }

    [Fact]
    public void Se_aceptan_hasta_diez_encabezados()
    {
        var once = string.Join(",", Enumerable.Range(1, 11).Select(i => $"\"X-N{i}\": \"v\""));

        var error = Assert.Single(Validar($$"""{ "url": "https://example.com/", "encabezados": { {{once}} } }"""));

        Assert.Equal("encabezados", error.Campo);
    }

    [Theory]
    [InlineData("200-299,304")]
    [InlineData("200")]
    [InlineData("200-299, 404")]
    public void Los_estados_exitosos_bien_escritos_se_aceptan(string estados)
    {
        Assert.Empty(Validar($$"""{ "url": "https://example.com/", "estadosExitosos": "{{estados}}" }"""));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("99")]
    [InlineData("600")]
    [InlineData("300-200")]
    [InlineData("200-")]
    public void Los_estados_exitosos_mal_escritos_se_rechazan(string estados)
    {
        var error = Assert.Single(Validar($$"""{ "url": "https://example.com/", "estadosExitosos": "{{estados}}" }"""));

        Assert.Equal("estadosExitosos", error.Campo);
    }

    [Theory]
    [InlineData("[1,2,3]")]
    [InlineData("\"texto\"")]
    [InlineData("""{ "url": 5 }""")]
    public void Unos_parametros_que_no_son_un_objeto_con_los_tipos_correctos_se_explican(string json)
    {
        var error = Assert.Single(Validar(json));

        Assert.Equal("", error.Campo);
    }
}

public class ManejadorHttpEjecucionPruebas
{
    private static (ManejadorHttp Manejador, DestinoFalso Destino) Con(DestinoFalso destino) =>
        (new ManejadorHttp(new HttpClient(destino)), destino);

    private static Task Ejecutar(ManejadorHttp manejador, ContextoDeEjecucion contexto, CancellationToken cancelacion = default) =>
        manejador.EjecutarAsync(contexto, cancelacion);

    [Fact]
    public async Task Un_200_es_exito_y_queda_en_la_salida()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK, "todo bien"));
        var contexto = Contextos.Crear("""{ "url": "https://example.com/salud" }""");

        await Ejecutar(manejador, contexto);

        var peticion = Assert.Single(destino.Peticiones);
        Assert.Equal(HttpMethod.Get, peticion.Metodo);
        Assert.Equal("https://example.com/salud", peticion.Uri.ToString());
        Assert.Contains("GET https://example.com/salud", contexto.Salida);
        Assert.Contains("Respuesta 200 OK", contexto.Salida);
        Assert.Contains("(9 bytes)", contexto.Salida);
    }

    [Fact]
    public async Task Manda_la_clave_de_idempotencia_con_el_id_de_la_ejecucion_y_se_identifica()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var ejecucion = Guid.NewGuid();

        await Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""", ejecucionId: ejecucion));

        var encabezados = Assert.Single(destino.Peticiones).Encabezados;
        Assert.Equal(ejecucion.ToString(), encabezados["Idempotency-Key"]);
        Assert.StartsWith("Cronista/1.0", encabezados["User-Agent"]);
    }

    [Fact]
    public async Task La_clave_de_idempotencia_es_la_misma_en_todos_los_intentos()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var ejecucion = Guid.NewGuid();

        await Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""", intento: 1, ejecucionId: ejecucion));
        await Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""", intento: 2, ejecucionId: ejecucion));

        Assert.Equal(2, destino.Peticiones.Count);
        Assert.Single(destino.Peticiones.Select(p => p.Encabezados["Idempotency-Key"]).Distinct());
    }

    [Fact]
    public async Task Reemplaza_los_marcadores_de_la_URL_y_el_cuerpo()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var ejecucion = Guid.NewGuid();
        var contexto = Contextos.Crear(
            """{ "metodo": "POST", "url": "https://example.com/c/{{ejecucion}}?n={{intento}}", "cuerpo": "{\"programada\":\"{{programada}}\"}" }""",
            intento: 2,
            ejecucionId: ejecucion);

        await Ejecutar(manejador, contexto);

        var peticion = Assert.Single(destino.Peticiones);
        Assert.Equal($"https://example.com/c/{ejecucion}?n=2", peticion.Uri.ToString());
        Assert.Equal("""{"programada":"2026-12-02T12:00:00Z"}""", peticion.Cuerpo);
        Assert.Equal("application/json", peticion.TipoDeContenido);
    }

    [Fact]
    public async Task Un_cuerpo_que_no_es_json_se_manda_como_texto()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));

        await Ejecutar(manejador, Contextos.Crear("""{ "metodo": "POST", "url": "https://example.com/", "cuerpo": "hola" }"""));

        Assert.Equal("text/plain; charset=utf-8", Assert.Single(destino.Peticiones).TipoDeContenido);
    }

    [Fact]
    public async Task El_secreto_viaja_en_el_encabezado_pero_no_aparece_en_la_salida()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var secretos = new SecretosFijos(new() { ["TOKEN_DESTINO"] = "super-secreto-123" });
        var contexto = Contextos.Crear(
            """{ "url": "https://example.com/", "encabezados": { "Authorization": "Bearer {{secreto:TOKEN_DESTINO}}" } }""",
            secretos: secretos);

        await Ejecutar(manejador, contexto);

        Assert.Equal("Bearer super-secreto-123", Assert.Single(destino.Peticiones).Encabezados["Authorization"]);
        Assert.DoesNotContain("super-secreto-123", contexto.Salida);
    }

    [Fact]
    public async Task Un_secreto_que_el_trabajador_no_tiene_es_un_error_permanente_que_dice_cual_falta()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var contexto = Contextos.Crear(
            """{ "url": "https://example.com/", "encabezados": { "Authorization": "Bearer {{secreto:NO_EXISTE}}" } }""");

        var error = await Assert.ThrowsAsync<ErrorPermanente>(() => Ejecutar(manejador, contexto));

        Assert.Contains("NO_EXISTE", error.Message);
        Assert.Empty(destino.Peticiones);
    }

    [Fact]
    public async Task La_consulta_de_la_URL_no_queda_en_la_salida()
    {
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.OK));
        var contexto = Contextos.Crear("""{ "url": "https://example.com/datos?token=abc&usuario=ana" }""");

        await Ejecutar(manejador, contexto);

        Assert.Contains("GET https://example.com/datos?…", contexto.Salida);
        Assert.DoesNotContain("token=abc", contexto.Salida);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Un_error_del_cliente_es_permanente(HttpStatusCode estado)
    {
        var (manejador, _) = Con(DestinoFalso.Responde(estado));

        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.False(error.EsReintentable);
        Assert.Contains($"{(int)estado}", error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData((HttpStatusCode)425)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Los_408_425_429_y_5xx_son_transitorios(HttpStatusCode estado)
    {
        var (manejador, _) = Con(DestinoFalso.Responde(estado));

        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.True(error.EsReintentable);
        Assert.Null(error.EsperarAlMenos);
    }

    [Fact]
    public async Task Retry_After_en_segundos_se_pasa_al_error()
    {
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.TooManyRequests, ajustar: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30))));

        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.Equal(TimeSpan.FromSeconds(30), error.EsperarAlMenos);
    }

    [Fact]
    public async Task Retry_After_con_fecha_se_cuenta_desde_ahora()
    {
        var reloj = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Contextos.Programada);
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.ServiceUnavailable,
            ajustar: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(Contextos.Programada.AddSeconds(120))));

        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""", reloj: reloj)));

        Assert.Equal(TimeSpan.FromSeconds(120), error.EsperarAlMenos);
    }

    [Fact]
    public async Task Un_Retry_After_que_ya_paso_no_pide_esperar()
    {
        var reloj = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Contextos.Programada);
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.ServiceUnavailable,
            ajustar: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(Contextos.Programada.AddSeconds(-5))));

        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""", reloj: reloj)));

        Assert.Null(error.EsperarAlMenos);
    }

    [Fact]
    public async Task Una_redireccion_es_un_error_permanente_que_pide_la_direccion_final()
    {
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.Found, ajustar: r => r.Headers.Location = new Uri("https://otro.example.com/")));

        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.Contains("redirecciones", error.Message);
    }

    [Fact]
    public async Task Los_estados_exitosos_se_pueden_cambiar()
    {
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.NotFound));

        await Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/", "estadosExitosos": "200-299,404" }"""));
    }

    [Fact]
    public async Task Un_200_ya_no_es_exito_si_no_esta_en_los_estados_exitosos()
    {
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.OK));

        await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/", "estadosExitosos": "204" }""")));
    }

    [Fact]
    public async Task El_comienzo_de_la_respuesta_ayuda_a_entender_el_error_sin_incluirla_completa()
    {
        var cuerpo = "No hay existencias de la partida 15\n" + new string('x', 1_000);
        var (manejador, _) = Con(DestinoFalso.Responde(HttpStatusCode.UnprocessableEntity, cuerpo));

        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.Contains("No hay existencias de la partida 15", error.Message);
        Assert.True(error.Message.Length < 400);
        Assert.DoesNotContain('\n', error.Message);
    }

    [Fact]
    public async Task Un_fallo_de_red_es_transitorio()
    {
        var (manejador, _) = Con(DestinoFalso.Falla(new HttpRequestException("Connection refused")));

        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }""")));

        Assert.Contains("Connection refused", error.Message);
    }

    [Fact]
    public async Task Una_direccion_que_la_guardia_rechaza_es_un_error_permanente()
    {
        var rechazo = new HttpRequestException("fallo", new DireccionNoPermitidaException("El host x apunta a 127.0.0.1"));
        var (manejador, _) = Con(DestinoFalso.Falla(rechazo));

        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "http://x/" }""")));

        Assert.Contains("127.0.0.1", error.Message);
    }

    [Fact]
    public async Task La_cancelacion_no_se_convierte_en_error_de_la_tarea()
    {
        var (manejador, _) = Con(new DestinoFalso(async (_, cancelacion) =>
        {
            await Task.Delay(Timeout.Infinite, cancelacion);
            return new HttpResponseMessage();
        }));
        using var fuente = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "https://example.com/" }"""), fuente.Token));
    }

    [Fact]
    public async Task Unos_parametros_que_ya_no_son_validos_son_un_error_permanente()
    {
        var (manejador, destino) = Con(DestinoFalso.Responde(HttpStatusCode.OK));

        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar(manejador, Contextos.Crear("""{ "url": "ftp://example.com/" }""")));

        Assert.Contains("url", error.Message);
        Assert.Empty(destino.Peticiones);
    }
}
