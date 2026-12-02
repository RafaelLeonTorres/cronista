using System.Net;
using Cronista.Core.Ejecuciones;
using Cronista.Datos.Modelo;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class EjecucionesApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;
    private Escenario Escenario => _api.Escenario;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private static string[] Estados(System.Text.Json.Nodes.JsonNode pagina) =>
        [.. pagina["elementos"]!.AsArray().Select(e => (string)e!["estado"]!)];

    // ---- Listar ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task El_historial_va_de_la_mas_reciente_a_la_mas_vieja_y_trae_el_nombre_de_la_tarea()
    {
        var tarea = await Escenario.TareaAsync(nombre: "Reporte");
        var primera = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: Escenario.Ahora);
        Escenario.Reloj.Advance(TimeSpan.FromMinutes(1));
        var segunda = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: Escenario.Ahora);
        Escenario.Reloj.Advance(TimeSpan.FromMinutes(1));
        var tercera = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Cancelada, terminadaEn: Escenario.Ahora);

        var pagina = await _api.GetJsonAsync($"/api/ejecuciones?tareaId={tarea.Id}");

        Assert.Equal(3, (int?)pagina["total"]);
        Assert.Equal(
            [tercera.Id.ToString(), segunda.Id.ToString(), primera.Id.ToString()],
            pagina["elementos"]!.AsArray().Select(e => (string)e!["id"]!).ToArray());
        Assert.All(pagina["elementos"]!.AsArray(), e => Assert.Equal("Reporte", (string?)e!["tareaNombre"]));
    }

    [Fact]
    public async Task Se_filtra_por_estado_tarea_y_fechas_y_se_pagina()
    {
        var una = await Escenario.TareaAsync(nombre: "Una");
        var otra = await Escenario.TareaAsync(nombre: "Otra");
        await Escenario.EjecucionAsync(una, EstadoDeEjecucion.Fallida, terminadaEn: Escenario.Ahora);
        Escenario.Reloj.Advance(TimeSpan.FromHours(1));
        await Escenario.EjecucionAsync(una, EstadoDeEjecucion.Cancelada, terminadaEn: Escenario.Ahora);
        await Escenario.EjecucionAsync(una, EstadoDeEjecucion.Exitosa, terminadaEn: Escenario.Ahora);
        Escenario.Reloj.Advance(TimeSpan.FromHours(1));
        await Escenario.EjecucionAsync(otra, EstadoDeEjecucion.Fallida, terminadaEn: Escenario.Ahora);
        await Escenario.EjecucionAsync(otra, EstadoDeEjecucion.Pendiente);

        Assert.Equal(3, (int?)(await _api.GetJsonAsync("/api/ejecuciones?estado=fallida,cancelada"))["total"]);
        Assert.Equal(2, (int?)(await _api.GetJsonAsync("/api/ejecuciones?estado=fallida"))["total"]);
        Assert.Equal(3, (int?)(await _api.GetJsonAsync($"/api/ejecuciones?tareaId={una.Id}"))["total"]);

        var desde = Uri.EscapeDataString(Escenario.Inicio.AddMinutes(30).ToString("O"));
        var hasta = Uri.EscapeDataString(Escenario.Inicio.AddMinutes(90).ToString("O"));
        Assert.Equal(2, (int?)(await _api.GetJsonAsync($"/api/ejecuciones?desde={desde}&hasta={hasta}"))["total"]);

        var primeraPagina = await _api.GetJsonAsync("/api/ejecuciones?tamano=2&pagina=1");
        var terceraPagina = await _api.GetJsonAsync("/api/ejecuciones?tamano=2&pagina=3");
        Assert.Equal(5, (int?)primeraPagina["total"]);
        Assert.Equal(2, primeraPagina["elementos"]!.AsArray().Count);
        Assert.Single(terceraPagina["elementos"]!.AsArray());
        Assert.Equal(3, (int?)terceraPagina["numeroDePagina"]);
    }

    [Fact]
    public async Task Un_estado_que_no_existe_es_un_400_que_lista_los_que_si()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/ejecuciones?estado=volando");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Contains("en_curso", (string?)problema["errors"]!["estado"]![0]);
    }

    [Fact]
    public async Task El_tamano_de_pagina_tiene_tope()
    {
        var pagina = await _api.GetJsonAsync("/api/ejecuciones?tamano=100000");

        Assert.Equal(100, (int?)pagina["tamano"]);
    }

    // ---- Detalle ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task El_detalle_trae_los_intentos_con_su_salida_y_lo_que_se_puede_hacer()
    {
        var tarea = await Escenario.TareaAsync(nombre: "Con intentos");
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: Escenario.Ahora, fallos: 2, intentosHechos: 2);
        await Escenario.EjecutarSqlAsync(
            $"""
            INSERT INTO intentos (ejecucion_id, numero, iniciado_en, terminado_en, estado, trabajador_id, error, salida, duracion_ms) VALUES
              ('{ejecucion.Id}', 1, '{Escenario.Ahora.AddSeconds(-20):O}', '{Escenario.Ahora.AddSeconds(-19):O}', 'fallido', 'trabajador-a', 'El destino respondió 503', 'GET https://example.com/\nError: El destino respondió 503', 1000),
              ('{ejecucion.Id}', 2, '{Escenario.Ahora.AddSeconds(-10):O}', '{Escenario.Ahora.AddSeconds(-5):O}', 'tiempo_agotado', 'trabajador-b', 'Se agotó el tiempo límite de 5 s.', 'espera', 5000)
            """);

        var detalle = await _api.GetJsonAsync($"/api/ejecuciones/{ejecucion.Id}");

        Assert.Equal("fallida", (string?)detalle["ejecucion"]!["estado"]);
        Assert.Equal("Con intentos", (string?)detalle["ejecucion"]!["tareaNombre"]);
        var intentos = detalle["intentos"]!.AsArray();
        Assert.Equal(2, intentos.Count);
        Assert.Equal([1, 2], intentos.Select(i => (int)i!["numero"]!).ToArray());
        Assert.Equal("fallido", (string?)intentos[0]!["estado"]);
        Assert.Equal("tiempo_agotado", (string?)intentos[1]!["estado"]);
        Assert.Equal("El destino respondió 503", (string?)intentos[0]!["error"]);
        Assert.Contains("Error: El destino respondió 503", (string?)intentos[0]!["salida"]);
        Assert.Equal(5000, (int?)intentos[1]!["duracionMs"]);
        Assert.Equal("trabajador-b", (string?)intentos[1]!["trabajadorId"]);
        Assert.Equal(3, (int?)detalle["reintentos"]!["maximoDeIntentos"]);

        Assert.True((bool?)detalle["puedeReintentar"]);
        Assert.False((bool?)detalle["puedeAdelantar"]);
        Assert.False((bool?)detalle["puedeCancelar"]);
        Assert.Null(detalle["siguienteIntentoEn"]);
    }

    [Fact]
    public async Task Una_ejecucion_esperando_su_reintento_dice_cuando_es_el_siguiente_intento()
    {
        var tarea = await Escenario.TareaAsync();
        var hora = Escenario.Ahora.AddSeconds(20);
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, disponibleDesde: hora, fallos: 1, intentosHechos: 1);

        var detalle = await _api.GetJsonAsync($"/api/ejecuciones/{ejecucion.Id}");

        Assert.Equal(hora, (DateTimeOffset?)detalle["siguienteIntentoEn"]);
        Assert.True((bool?)detalle["puedeAdelantar"]);
        Assert.True((bool?)detalle["puedeCancelar"]);
        Assert.False((bool?)detalle["puedeReintentar"]);
    }

    [Fact]
    public async Task Una_ejecucion_que_no_existe_es_un_404()
    {
        using var respuesta = await _api.Cliente.GetAsync($"/api/ejecuciones/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    // ---- Reintentar, adelantar y cancelar ------------------------------------------------------------------------------

    [Fact]
    public async Task Reintentar_una_fallida_da_presupuesto_nuevo_y_toma_la_configuracion_actual_de_la_tarea()
    {
        var tarea = await Escenario.TareaAsync(tipo: "falla", parametros: """{ "fallosAntesDeExito": 5, "duracionMs": 0 }""");
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: Escenario.Ahora, fallos: 3, intentosHechos: 3, intentosMaximos: 3);
        await Escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET mensaje = 'El destino respondió 404' WHERE id = '{ejecucion.Id}'");

        // Mientras tanto alguien corrigió la tarea: otros parámetros y cinco intentos.
        await Escenario.EjecutarSqlAsync(
            $$"""
            UPDATE tareas SET parametros = '{"fallosAntesDeExito": 0, "duracionMs": 0}',
                              reintentos = '{"maximoDeIntentos": 5, "estrategia": "fija", "esperaInicialSegundos": 5, "factor": 2, "esperaMaximaSegundos": 60, "jitter": "ninguno"}'
            WHERE id = '{{tarea.Id}}'
            """);

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/reintentar");

        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        var despues = await Escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.Pendiente, despues.Estado);
        Assert.Equal(0, despues.Fallos);
        Assert.Equal(3, despues.IntentosHechos);
        Assert.Equal(5, despues.IntentosMaximos);
        Assert.Equal(0, despues.Parametros.GetProperty("fallosAntesDeExito").GetInt32());
        Assert.Null(despues.Mensaje);
        Assert.Null(despues.TerminadaEn);
        Assert.Equal(Escenario.Ahora, despues.DisponibleDesde);
    }

    [Fact]
    public async Task Reintentar_una_cancelada_tambien_vale()
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Cancelada, terminadaEn: Escenario.Ahora);

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/reintentar");

        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        Assert.Equal(EstadoDeEjecucion.Pendiente, (await Escenario.LeerAsync(ejecucion.Id)).Estado);
    }

    [Theory]
    [InlineData(EstadoDeEjecucion.Exitosa, "exitosa")]
    [InlineData(EstadoDeEjecucion.Pendiente, "pendiente")]
    [InlineData(EstadoDeEjecucion.EnCurso, "en curso")]
    [InlineData(EstadoDeEjecucion.Omitida, "omitida")]
    public async Task Reintentar_lo_que_no_esta_fallido_ni_cancelado_es_un_422_que_dice_el_estado(EstadoDeEjecucion estado, string texto)
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, estado, terminadaEn: estado is EstadoDeEjecucion.Exitosa or EstadoDeEjecucion.Omitida ? Escenario.Ahora : null);

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/reintentar");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Contains($"esta está {texto}", (string?)problema["detail"]);
        Assert.Equal(estado, (await Escenario.LeerAsync(ejecucion.Id)).Estado);
    }

    [Fact]
    public async Task Adelantar_hace_que_el_reintento_se_pueda_reclamar_ya()
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(
            tarea, EstadoDeEjecucion.EsperandoReintento, disponibleDesde: Escenario.Ahora.AddMinutes(5), fallos: 1, intentosHechos: 1);
        Assert.Empty(await Escenario.ReclamarAsync("trabajador-a"));

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/adelantar");

        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        Assert.Equal(Escenario.Ahora, (await Escenario.LeerAsync(ejecucion.Id)).DisponibleDesde);
        Assert.Equal(2, Assert.Single(await Escenario.ReclamarAsync("trabajador-a")).Intento);
    }

    [Fact]
    public async Task Adelantar_lo_que_no_espera_un_reintento_es_un_422()
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Pendiente);

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/adelantar");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, respuesta.StatusCode);
    }

    [Theory]
    [InlineData(EstadoDeEjecucion.Pendiente)]
    [InlineData(EstadoDeEjecucion.EsperandoReintento)]
    public async Task Cancelar_lo_que_esta_en_cola_lo_cancela_de_inmediato(EstadoDeEjecucion estado)
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, estado, disponibleDesde: Escenario.Ahora.AddMinutes(1));

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/cancelar");

        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        var despues = await Escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.Cancelada, despues.Estado);
        Assert.Equal(Escenario.Ahora, despues.TerminadaEn);
        Assert.Equal("Se canceló desde el panel.", despues.Mensaje);
        Assert.Empty(await Escenario.ReclamarAsync("trabajador-a"));
    }

    [Fact]
    public async Task Cancelar_lo_que_esta_corriendo_se_lo_pide_al_trabajador_y_responde_202()
    {
        var tarea = await Escenario.TareaAsync();
        await Escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await Escenario.ReclamarAsync("trabajador-a"));

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{reclamada.EjecucionId}/cancelar");

        Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        var despues = await Escenario.LeerAsync(reclamada.EjecucionId);
        Assert.Equal(EstadoDeEjecucion.EnCurso, despues.Estado);
        Assert.True(despues.CancelacionSolicitada);

        // El trabajador lo ve en su siguiente latido.
        var latido = await Escenario.Cola.RenovarAsync(reclamada.EjecucionId, 1, "trabajador-a", TimeSpan.FromSeconds(30), Escenario.Ahora, CancellationToken.None);
        Assert.True(latido.CancelacionSolicitada);

        // Y el detalle ya no ofrece cancelar otra vez.
        var detalle = await _api.GetJsonAsync($"/api/ejecuciones/{reclamada.EjecucionId}");
        Assert.False((bool?)detalle["puedeCancelar"]);
    }

    [Fact]
    public async Task Cancelar_lo_que_ya_termino_es_un_422()
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: Escenario.Ahora);

        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/cancelar");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, respuesta.StatusCode);
    }

    [Theory]
    [InlineData("reintentar")]
    [InlineData("adelantar")]
    [InlineData("cancelar")]
    public async Task Las_acciones_sobre_una_ejecucion_que_no_existe_son_404(string accion)
    {
        using var respuesta = await _api.PostAsync($"/api/ejecuciones/{Guid.NewGuid()}/{accion}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Las_acciones_avisan_con_NOTIFY()
    {
        var tarea = await Escenario.TareaAsync();
        var ejecucion = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Pendiente);

        var avisos = await Escenario.AvisosDeAsync(async () =>
        {
            using var respuesta = await _api.PostAsync($"/api/ejecuciones/{ejecucion.Id}/cancelar");
            Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        });

        Assert.Contains($$"""{"t":"ejecuciones","j":"{{tarea.Id}}"}""", avisos);
    }

    // ---- Con el trabajador de verdad -------------------------------------------------------------------------------------

    [Fact]
    public async Task Crear_una_tarea_por_la_API_ejecutarla_y_ver_su_reintento_y_su_exito()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("De punta a punta", parametros: """{ "fallosAntesDeExito": 1, "duracionMs": 0 }"""));
        using var creada = await _api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar");
        Assert.Equal(HttpStatusCode.Accepted, creada.StatusCode);
        var ejecucionId = Guid.Parse((string)(await ApiDePrueba.JsonAsync(creada))["id"]!);

        // El trabajador (el de verdad, con el mismo reloj de mentira) toma la ejecución: el primer intento falla.
        var trabajador = new TrabajadorDePrueba(Escenario);
        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var esperando = await _api.GetJsonAsync($"/api/ejecuciones/{ejecucionId}");
        Assert.Equal("esperando_reintento", (string?)esperando["ejecucion"]!["estado"]);
        Assert.Equal(Escenario.Ahora.AddSeconds(5), (DateTimeOffset?)esperando["siguienteIntentoEn"]);
        Assert.Equal("fallido", (string?)esperando["intentos"]![0]!["estado"]);
        Assert.Contains("Falla controlada", (string?)esperando["intentos"]![0]!["error"]);

        // Pasan los cinco segundos: el segundo intento sale bien.
        Escenario.Reloj.Advance(TimeSpan.FromSeconds(5));
        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var terminada = await _api.GetJsonAsync($"/api/ejecuciones/{ejecucionId}");
        Assert.Equal("exitosa", (string?)terminada["ejecucion"]!["estado"]);
        Assert.Equal(2, terminada["intentos"]!.AsArray().Count);
        Assert.Equal("exitoso", (string?)terminada["intentos"]![1]!["estado"]);
        Assert.Contains("Salió bien en el intento 2.", (string?)terminada["intentos"]![1]!["salida"]);
        Assert.Equal(1, (int?)terminada["ejecucion"]!["fallos"]);

        // La lista de tareas ya muestra cómo le fue.
        var lista = await _api.GetJsonAsync("/api/tareas?q=punta");
        var elemento = lista["elementos"]![0]!;
        Assert.Equal("exitosa", (string?)elemento["ultima"]!["estado"]);
        Assert.Equal(1, (int?)elemento["exitosas7Dias"]);
    }

    [Fact]
    public async Task Una_ejecucion_que_falla_para_siempre_se_puede_reintentar_desde_la_API_despues_de_corregir_la_tarea()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea(
            "Mal configurada", parametros: """{ "fallosAntesDeExito": 1, "tipo": "permanente", "duracionMs": 0 }"""));
        using var creada = await _api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar");
        var ejecucionId = Guid.Parse((string)(await ApiDePrueba.JsonAsync(creada))["id"]!);
        var trabajador = new TrabajadorDePrueba(Escenario);
        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();
        Assert.Equal(EstadoDeEjecucion.Fallida, (await Escenario.LeerAsync(ejecucionId)).Estado);

        // Alguien corrige la tarea (ya no falla) y reintenta la ejecución.
        using (var edicion = await _api.PutAsync(
            $"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Mal configurada", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""", extra: """ "version": 1 """)))
        {
            Assert.Equal(HttpStatusCode.OK, edicion.StatusCode);
        }

        using var reintento = await _api.PostAsync($"/api/ejecuciones/{ejecucionId}/reintentar");
        Assert.Equal(HttpStatusCode.NoContent, reintento.StatusCode);
        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var terminada = await Escenario.LeerAsync(ejecucionId);
        Assert.Equal(EstadoDeEjecucion.Exitosa, terminada.Estado);
        Assert.Equal([EstadoDeIntento.Fallido, EstadoDeIntento.Exitoso], terminada.Intentos.OrderBy(i => i.Numero).Select(i => i.Estado));
    }
}
