using System.Net;
using System.Net.Http.Json;
using System.Text;
using Cronista.Core.Ejecuciones;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class TareasApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private static string[] Campos(System.Text.Json.Nodes.JsonNode problema) =>
        [.. problema["errors"]!.AsObject().Select(par => par.Key).Order()];

    // ---- Crear ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Crear_una_tarea_la_devuelve_con_su_proxima_ejecucion_y_su_programacion_en_palabras()
    {
        using var respuesta = await _api.PostAsync("/api/tareas", Cuerpos.Tarea("Latido", extra: """ "descripcion": "Para ver que responde" """));

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var tarea = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal($"/api/tareas/{tarea["id"]}", respuesta.Headers.Location!.OriginalString);
        Assert.Equal("Latido", (string?)tarea["nombre"]);
        Assert.Equal("Para ver que responde", (string?)tarea["descripcion"]);
        Assert.Equal("falla", (string?)tarea["tipo"]);
        Assert.Equal(1, (int?)tarea["version"]);
        Assert.True((bool?)tarea["activa"]);
        Assert.False((bool?)tarea["esDelSistema"]);
        Assert.Equal("Cada 5 minutos (UTC)", (string?)tarea["programacionEnPalabras"]);
        Assert.Equal("cron", (string?)tarea["programacion"]!["tipo"]);
        Assert.Equal("omitir", (string?)tarea["traslape"]);
        Assert.Equal("ejecutar_una", (string?)tarea["ocurrenciasPerdidas"]);
        Assert.Equal(60, (int?)tarea["tiempoLimiteSegundos"]);
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T12:05:00Z"), (DateTimeOffset?)tarea["proximaEjecucion"]);

        var leida = await _api.GetJsonAsync($"/api/tareas/{tarea["id"]}");
        Assert.Equal("Latido", (string?)leida["nombre"]);
        Assert.Equal(1, (int?)leida["parametros"]!["fallosAntesDeExito"]);
    }

    [Fact]
    public async Task Sin_reintentos_ni_traslape_usa_los_valores_de_siempre()
    {
        var tarea = await _api.CrearTareaAsync(
            """{ "nombre": "Mínima", "tipo": "espera", "parametros": { "segundos": 3 }, "programacion": { "tipo": "manual" } }""");

        Assert.Equal(3, (int?)tarea["reintentos"]!["maximoDeIntentos"]);
        Assert.Equal("exponencial", (string?)tarea["reintentos"]!["estrategia"]);
        Assert.Equal("completo", (string?)tarea["reintentos"]!["jitter"]);
        Assert.Null((DateTimeOffset?)tarea["proximaEjecucion"]);
        Assert.Equal("Solo a pedido", (string?)tarea["programacionEnPalabras"]);
    }

    [Fact]
    public async Task Crear_una_tarea_pausada_no_tiene_proxima_ejecucion()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Pausada", extra: """ "activa": false """));

        Assert.False((bool?)tarea["activa"]);
        Assert.Null((DateTimeOffset?)tarea["proximaEjecucion"]);
    }

    [Fact]
    public async Task Los_errores_se_explican_por_campo_en_un_400()
    {
        const string cuerpo = """
            { "nombre": "ab", "tipo": "correo", "parametros": {},
              "programacion": { "tipo": "cron", "expresion": "esto no es cron" },
              "reintentos": { "maximoDeIntentos": 99 }, "tiempoLimiteSegundos": 0 }
            """;

        using var respuesta = await _api.PostAsync("/api/tareas", cuerpo);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType!.MediaType);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal("La solicitud no es válida", (string?)problema["title"]);
        Assert.Equal(["nombre", "programacion.expresion", "reintentos.maximoDeIntentos", "tiempoLimiteSegundos", "tipo"], Campos(problema));
        Assert.Contains("espera, falla, http, purga", (string?)problema["errors"]!["tipo"]![0]);
    }

    [Fact]
    public async Task Los_errores_de_los_parametros_de_un_tipo_llevan_su_ruta()
    {
        const string cuerpo = """
            { "nombre": "Llamada", "tipo": "http",
              "parametros": { "url": "ftp://example.com/", "encabezados": { "Authorization": "Bearer abc123" } },
              "programacion": { "tipo": "manual" } }
            """;

        using var respuesta = await _api.PostAsync("/api/tareas", cuerpo);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(["parametros.encabezados.Authorization", "parametros.url"], Campos(problema));
        Assert.Contains("secreto", (string?)problema["errors"]!["parametros.encabezados.Authorization"]![0]);
    }

    [Fact]
    public async Task Un_encabezado_sensible_con_un_secreto_por_referencia_se_acepta()
    {
        const string cuerpo = """
            { "nombre": "Llamada con secreto", "tipo": "http",
              "parametros": { "url": "https://example.com/", "encabezados": { "Authorization": "Bearer {{secreto:TOKEN_DESTINO}}" } },
              "programacion": { "tipo": "manual" } }
            """;

        var tarea = await _api.CrearTareaAsync(cuerpo);

        // Lo que se guarda y se devuelve es la referencia: el valor nunca pasa por la API.
        Assert.Equal("Bearer {{secreto:TOKEN_DESTINO}}", (string?)tarea["parametros"]!["encabezados"]!["Authorization"]);
    }

    [Fact]
    public async Task Sin_programacion_o_con_un_tipo_de_programacion_desconocido_es_un_400()
    {
        using var sin = await _api.PostAsync("/api/tareas", """{ "nombre": "Sin hora", "tipo": "falla", "parametros": { "fallosAntesDeExito": 0 } }""");
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        Assert.Equal(["programacion"], Campos(await ApiDePrueba.JsonAsync(sin)));

        using var rara = await _api.PostAsync(
            "/api/tareas", """{ "nombre": "Rara", "tipo": "falla", "parametros": { "fallosAntesDeExito": 0 }, "programacion": { "tipo": "cada_luna_llena" } }""");
        Assert.Equal(HttpStatusCode.BadRequest, rara.StatusCode);
    }

    [Fact]
    public async Task Una_tarea_de_una_sola_vez_en_el_pasado_se_rechaza()
    {
        using var respuesta = await _api.PostAsync(
            "/api/tareas", Cuerpos.Tarea("Ayer", programacion: """{ "tipo": "una_vez", "en": "2026-12-01T08:00:00Z" }"""));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(["programacion.en"], Campos(await ApiDePrueba.JsonAsync(respuesta)));
    }

    [Fact]
    public async Task Una_tarea_de_una_sola_vez_en_el_futuro_corre_en_su_hora()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Mañana", programacion: """{ "tipo": "una_vez", "en": "2026-12-03T08:00:00Z" }"""));

        Assert.Equal(DateTimeOffset.Parse("2026-12-03T08:00:00Z"), (DateTimeOffset?)tarea["proximaEjecucion"]);
        Assert.Equal("Una sola vez", (string?)tarea["programacionEnPalabras"]);
    }

    [Fact]
    public async Task Un_nombre_repetido_aunque_cambien_las_mayusculas_es_un_409_con_el_campo_nombre()
    {
        await _api.CrearTareaAsync(Cuerpos.Tarea("Latido del servicio"));

        using var respuesta = await _api.PostAsync("/api/tareas", Cuerpos.Tarea("LATIDO DEL SERVICIO"));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(["nombre"], Campos(problema));
        Assert.Equal("Ya existe una tarea con ese nombre.", (string?)problema["errors"]!["nombre"]![0]);
    }

    [Fact]
    public async Task Un_cuerpo_que_no_es_json_es_un_400_en_espanol()
    {
        using var respuesta = await _api.PostAsync("/api/tareas", "{ esto no es json");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal("La solicitud no es válida", (string?)problema["title"]);
    }

    [Fact]
    public async Task Un_cuerpo_que_no_es_un_objeto_json_es_un_400_con_un_mensaje_claro()
    {
        using var respuesta = await _api.PostAsync("/api/tareas", "[1, 2, 3]");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task Sin_content_type_json_es_un_415()
    {
        using var respuesta = await _api.Cliente.PostAsync("/api/tareas", new StringContent("hola", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, respuesta.StatusCode);
    }

    [Fact]
    public async Task Hay_un_maximo_de_tareas()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:Tareas"] = "3" });
        // Ya existe la purga del sistema: caben dos más.
        await api.CrearTareaAsync(Cuerpos.Tarea("Una"));
        await api.CrearTareaAsync(Cuerpos.Tarea("Dos"));

        using var respuesta = await api.PostAsync("/api/tareas", Cuerpos.Tarea("Tres"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, respuesta.StatusCode);
        Assert.Contains("máximo", (string?)(await ApiDePrueba.JsonAsync(respuesta))["detail"]);
    }

    // ---- Leer ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Una_tarea_que_no_existe_es_un_404()
    {
        using var respuesta = await _api.Cliente.GetAsync($"/api/tareas/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        var problema = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal("No se encontró lo que pides", (string?)problema["title"]);
        Assert.Contains("No existe esa tarea", (string?)problema["detail"]);
    }

    [Fact]
    public async Task Un_id_que_no_es_un_guid_no_encuentra_nada()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/tareas/no-es-un-guid");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Los_tipos_traen_sus_campos_para_armar_el_formulario()
    {
        var tipos = await _api.GetJsonAsync("/api/tipos");

        Assert.Equal(["espera", "falla", "http", "purga"], tipos.AsArray().Select(t => (string)t!["tipo"]!).ToArray());
        var http = tipos.AsArray().Single(t => (string?)t!["tipo"] == "http")!;
        Assert.Equal("Solicitud HTTP", (string?)http["nombre"]);
        var url = http["campos"]!.AsArray().Single(c => (string?)c!["nombre"] == "url")!;
        Assert.True((bool?)url["obligatorio"]);
        Assert.Equal("texto", (string?)url["tipo"]);
        Assert.Equal("texto_largo", (string?)http["campos"]!.AsArray().Single(c => (string?)c!["nombre"] == "cuerpo")!["tipo"]);
        Assert.Equal("encabezados", (string?)http["campos"]!.AsArray().Single(c => (string?)c!["nombre"] == "encabezados")!["tipo"]);
        Assert.NotNull(http["parametrosDeEjemplo"]!["url"]);
    }

    [Fact]
    public async Task La_lista_filtra_busca_y_pagina()
    {
        await _api.CrearTareaAsync(Cuerpos.Tarea("Reporte de ventas"));
        await _api.CrearTareaAsync(Cuerpos.Tarea("Reporte de inventario", tipo: "espera", parametros: """{ "segundos": 2 }"""));
        var pausada = await _api.CrearTareaAsync(Cuerpos.Tarea("Respaldo nocturno"));
        using (await _api.PostAsync($"/api/tareas/{pausada["id"]}/pausar"))
        {
        }

        // Todas, con la purga del sistema (la base se siembra con ella), por orden alfabético sin distinguir mayúsculas.
        var todas = await _api.GetJsonAsync("/api/tareas");
        Assert.Equal(4, (int?)todas["total"]);
        Assert.Equal(
            ["Limpieza del historial", "Reporte de inventario", "Reporte de ventas", "Respaldo nocturno"],
            todas["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).ToArray());

        var reportes = await _api.GetJsonAsync("/api/tareas?q=reporte");
        Assert.Equal(2, (int?)reportes["total"]);

        var esperas = await _api.GetJsonAsync("/api/tareas?tipo=espera");
        Assert.Equal(["Reporte de inventario"], esperas["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).ToArray());

        var pausadas = await _api.GetJsonAsync("/api/tareas?estado=pausada");
        Assert.Equal(["Respaldo nocturno"], pausadas["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).ToArray());

        var primeraPagina = await _api.GetJsonAsync("/api/tareas?tamano=3&pagina=1");
        var segundaPagina = await _api.GetJsonAsync("/api/tareas?tamano=3&pagina=2");
        Assert.Equal(4, (int?)primeraPagina["total"]);
        Assert.Equal(3, primeraPagina["elementos"]!.AsArray().Count);
        Assert.Equal(["Respaldo nocturno"], segundaPagina["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).ToArray());
    }

    [Fact]
    public async Task La_busqueda_toma_los_comodines_de_like_como_texto()
    {
        await _api.CrearTareaAsync(Cuerpos.Tarea("Cobro 100% seguro"));
        await _api.CrearTareaAsync(Cuerpos.Tarea("Cobro de prueba"));

        var resultado = await _api.GetJsonAsync("/api/tareas?q=100%25");

        Assert.Equal(["Cobro 100% seguro"], resultado["elementos"]!.AsArray().Select(t => (string)t!["nombre"]!).ToArray());
    }

    [Fact]
    public async Task Un_estado_de_filtro_que_no_existe_es_un_400()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/tareas?estado=dormida");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task La_lista_trae_la_ultima_ejecucion_y_el_exito_de_siete_dias()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Con historial"));
        var id = Guid.Parse((string)tarea["id"]!);
        var entidad = await _api.Escenario.LeerTareaAsync(id);
        await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.Exitosa, terminadaEn: _api.Escenario.Ahora.AddHours(-3));
        await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.Exitosa, terminadaEn: _api.Escenario.Ahora.AddHours(-2));
        await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.Fallida, terminadaEn: _api.Escenario.Ahora.AddHours(-1));
        await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.Omitida, terminadaEn: _api.Escenario.Ahora.AddMinutes(-30));
        _api.Escenario.Reloj.Advance(TimeSpan.FromMinutes(1));
        await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.EnCurso, intentosHechos: 1);

        var lista = await _api.GetJsonAsync("/api/tareas?q=historial");
        var elemento = lista["elementos"]!.AsArray().Single(t => (string?)t!["nombre"] == "Con historial")!;

        Assert.Equal("en_curso", (string?)elemento["ultima"]!["estado"]);
        Assert.Equal(2, (int?)elemento["exitosas7Dias"]);
        Assert.Equal(3, (int?)elemento["terminadas7Dias"]);
        Assert.Equal("Cada 5 minutos (UTC)", (string?)elemento["programacionEnPalabras"]);
    }

    // ---- Reemplazar -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Reemplazar_con_la_version_correcta_sube_la_version_y_conserva_la_proxima_si_la_programacion_no_cambia()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Editable"));
        var proxima = (DateTimeOffset?)tarea["proximaEjecucion"];
        _api.Escenario.Reloj.Advance(TimeSpan.FromMinutes(2));

        using var respuesta = await _api.PutAsync(
            $"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Editable", reintentos: """{ "maximoDeIntentos": 5 }""", extra: """ "version": 1, "descripcion": "Ahora con descripción" """));

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var editada = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(2, (int?)editada["version"]);
        Assert.Equal("Ahora con descripción", (string?)editada["descripcion"]);
        Assert.Equal(5, (int?)editada["reintentos"]!["maximoDeIntentos"]);
        Assert.Equal(proxima, (DateTimeOffset?)editada["proximaEjecucion"]);
    }

    [Fact]
    public async Task Cambiar_la_programacion_recalcula_la_proxima_ejecucion_desde_ahora()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Con otro ritmo"));
        _api.Escenario.Reloj.Advance(TimeSpan.FromMinutes(2));

        using var respuesta = await _api.PutAsync(
            $"/api/tareas/{tarea["id"]}",
            Cuerpos.Tarea("Con otro ritmo", programacion: """{ "tipo": "intervalo", "segundos": 600 }""", extra: """ "version": 1 """));

        var editada = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("Cada 10 minutos", (string?)editada["programacionEnPalabras"]);
        // Las 12:02 de ahora: el siguiente múltiplo de 10 minutos desde 1970 es a las 12:10.
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T12:10:00Z"), (DateTimeOffset?)editada["proximaEjecucion"]);
    }

    [Fact]
    public async Task Reemplazar_con_una_version_vieja_es_un_409_y_no_cambia_nada()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Concurrida"));
        using (var primera = await _api.PutAsync($"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Concurrida", extra: """ "version": 1, "descripcion": "La primera" """)))
        {
            Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        }

        using var segunda = await _api.PutAsync($"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Concurrida", extra: """ "version": 1, "descripcion": "La segunda" """));

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Contains("cambió mientras la editabas", (string?)(await ApiDePrueba.JsonAsync(segunda))["detail"]);
        var final = await _api.GetJsonAsync($"/api/tareas/{tarea["id"]}");
        Assert.Equal("La primera", (string?)final["descripcion"]);
        Assert.Equal(2, (int?)final["version"]);
    }

    [Fact]
    public async Task Reemplazar_sin_version_es_un_400()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Sin version"));

        using var respuesta = await _api.PutAsync($"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Sin version"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(["version"], Campos(await ApiDePrueba.JsonAsync(respuesta)));
    }

    [Fact]
    public async Task Reemplazar_una_tarea_que_no_existe_es_un_404()
    {
        using var respuesta = await _api.PutAsync($"/api/tareas/{Guid.NewGuid()}", Cuerpos.Tarea("Fantasma", extra: """ "version": 1 """));

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Renombrar_una_tarea_con_el_nombre_de_otra_es_un_409()
    {
        await _api.CrearTareaAsync(Cuerpos.Tarea("Primera"));
        var segunda = await _api.CrearTareaAsync(Cuerpos.Tarea("Segunda"));

        using var respuesta = await _api.PutAsync($"/api/tareas/{segunda["id"]}", Cuerpos.Tarea("primera", extra: """ "version": 1 """));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal(["nombre"], Campos(await ApiDePrueba.JsonAsync(respuesta)));
    }

    [Fact]
    public async Task Una_edicion_con_errores_se_rechaza_igual_que_al_crear()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Para editar mal"));

        using var respuesta = await _api.PutAsync(
            $"/api/tareas/{tarea["id"]}", Cuerpos.Tarea("Para editar mal", programacion: """{ "tipo": "intervalo", "segundos": 1 }""", extra: """ "version": 1 """));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(["programacion.segundos"], Campos(await ApiDePrueba.JsonAsync(respuesta)));
    }

    [Fact]
    public async Task Una_tarea_del_sistema_no_cambia_de_nombre_ni_de_tipo_pero_si_de_horario()
    {
        var lista = await _api.GetJsonAsync("/api/tareas?tipo=purga");
        var purga = lista["elementos"]![0]!;
        var id = (string)purga["id"]!;
        Assert.True((bool?)purga["esDelSistema"]);

        using var renombrada = await _api.PutAsync($"/api/tareas/{id}", Cuerpos.Tarea("Otro nombre", tipo: "purga", parametros: """{ "conservarDias": 30 }""", extra: """ "version": 1 """));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, renombrada.StatusCode);

        using var conOtroHorario = await _api.PutAsync(
            $"/api/tareas/{id}",
            Cuerpos.Tarea("Limpieza del historial", tipo: "purga", parametros: """{ "conservarDias": 15 }""", programacion: """{ "tipo": "cron", "expresion": "0 4 * * *", "zonaHoraria": "UTC" }""", extra: """ "version": 1 """));
        Assert.Equal(HttpStatusCode.OK, conOtroHorario.StatusCode);
        Assert.Equal(15, (int?)(await ApiDePrueba.JsonAsync(conOtroHorario))["parametros"]!["conservarDias"]);
    }

    // ---- Pausar, reanudar, borrar y ejecutar ahora -------------------------------------------------------------------

    [Fact]
    public async Task Pausar_y_reanudar_cambian_la_planificacion()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Que se pausa"));
        var ruta = $"/api/tareas/{tarea["id"]}";

        using var pausada = await _api.PostAsync($"{ruta}/pausar");
        var trasPausar = await ApiDePrueba.JsonAsync(pausada);
        Assert.Equal(HttpStatusCode.OK, pausada.StatusCode);
        Assert.False((bool?)trasPausar["activa"]);
        Assert.Null((DateTimeOffset?)trasPausar["proximaEjecucion"]);

        // Reanudar calcula la próxima hora desde ahora, no desde antes de la pausa.
        _api.Escenario.Reloj.Advance(TimeSpan.FromMinutes(7));
        using var reanudada = await _api.PostAsync($"{ruta}/reanudar");
        var trasReanudar = await ApiDePrueba.JsonAsync(reanudada);
        Assert.True((bool?)trasReanudar["activa"]);
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T12:10:00Z"), (DateTimeOffset?)trasReanudar["proximaEjecucion"]);

        // Pausar dos veces es lo mismo que pausar una.
        using var otraVez = await _api.PostAsync($"{ruta}/reanudar");
        Assert.Equal(HttpStatusCode.OK, otraVez.StatusCode);
    }

    [Fact]
    public async Task Borrar_una_tarea_borra_su_historial()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("Para borrar"));
        var entidad = await _api.Escenario.LeerTareaAsync(Guid.Parse((string)tarea["id"]!));
        var ejecucion = await _api.Escenario.EjecucionAsync(entidad, EstadoDeEjecucion.Exitosa, terminadaEn: _api.Escenario.Ahora);

        using var respuesta = await _api.Cliente.DeleteAsync($"/api/tareas/{tarea["id"]}");

        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        using var tarea404 = await _api.Cliente.GetAsync($"/api/tareas/{tarea["id"]}");
        Assert.Equal(HttpStatusCode.NotFound, tarea404.StatusCode);
        using var ejecucion404 = await _api.Cliente.GetAsync($"/api/ejecuciones/{ejecucion.Id}");
        Assert.Equal(HttpStatusCode.NotFound, ejecucion404.StatusCode);
    }

    [Fact]
    public async Task Las_tareas_del_sistema_no_se_borran()
    {
        var purga = (await _api.GetJsonAsync("/api/tareas?tipo=purga"))["elementos"]![0]!;

        using var respuesta = await _api.Cliente.DeleteAsync($"/api/tareas/{purga["id"]}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, respuesta.StatusCode);
        Assert.Contains("sistema", (string?)(await ApiDePrueba.JsonAsync(respuesta))["detail"]);
    }

    [Theory]
    [InlineData("DELETE", "")]
    [InlineData("POST", "/pausar")]
    [InlineData("POST", "/reanudar")]
    [InlineData("POST", "/ejecutar")]
    public async Task Las_acciones_sobre_una_tarea_que_no_existe_son_404(string metodo, string accion)
    {
        using var peticion = new HttpRequestMessage(new HttpMethod(metodo), $"/api/tareas/{Guid.NewGuid()}{accion}");
        using var respuesta = await _api.Cliente.SendAsync(peticion);

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Ejecutar_ahora_crea_una_ejecucion_manual_pendiente_con_la_copia_de_la_tarea()
    {
        var tarea = await _api.CrearTareaAsync(Cuerpos.Tarea("A pedido", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }"""));

        using var respuesta = await _api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar");

        Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        var creada = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal("pendiente", (string?)creada["estado"]);
        Assert.Equal("manual", (string?)creada["origen"]);
        Assert.Equal($"/api/ejecuciones/{creada["id"]}", respuesta.Headers.Location!.OriginalString);

        var ejecucion = await _api.Escenario.LeerAsync(Guid.Parse((string)creada["id"]!));
        Assert.Equal(EstadoDeEjecucion.Pendiente, ejecucion.Estado);
        Assert.Equal(OrigenDeEjecucion.Manual, ejecucion.Origen);
        Assert.Equal("falla", ejecucion.Tipo);
        Assert.Equal(3, ejecucion.IntentosMaximos);
        Assert.Equal(_api.Escenario.Ahora, ejecucion.DisponibleDesde);
    }

    [Fact]
    public async Task Ejecutar_ahora_respeta_el_maximo_de_ejecuciones_activas_por_tarea()
    {
        await using var api = await ApiDePrueba.CrearAsync(servidor, ajustes: new() { ["Limites:ActivasPorTarea"] = "2" });
        var tarea = await api.CrearTareaAsync(Cuerpos.Tarea("Muy pedida"));

        using (await api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar"))
        {
        }

        using (await api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar"))
        {
        }

        using var tercera = await api.PostAsync($"/api/tareas/{tarea["id"]}/ejecutar");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, tercera.StatusCode);
        Assert.Contains("2 ejecuciones activas", (string?)(await ApiDePrueba.JsonAsync(tercera))["detail"]);
    }

    // ---- Vistas previas ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task La_vista_previa_de_una_programacion_da_las_proximas_y_la_descripcion()
    {
        using var respuesta = await _api.PostAsync(
            "/api/programaciones/vista-previa",
            """{ "programacion": { "tipo": "cron", "expresion": "30 8 * * 1-5", "zonaHoraria": "America/Mexico_City" }, "cantidad": 3 }""");

        var previa = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.True((bool?)previa["valida"]);
        Assert.Equal("De lunes a viernes a las 08:30 (America/Mexico_City)", (string?)previa["descripcion"]);
        var proximas = previa["proximas"]!.AsArray().Select(p => DateTimeOffset.Parse((string)p!)).ToArray();
        Assert.Equal(3, proximas.Length);
        // 2 de diciembre de 2026 es miércoles; las 08:30 de México son las 14:30 UTC y ya van después de las 12:00.
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T14:30:00Z"), proximas[0]);
        Assert.Equal(DateTimeOffset.Parse("2026-12-03T14:30:00Z"), proximas[1]);
    }

    [Fact]
    public async Task La_vista_previa_de_una_programacion_invalida_explica_por_que_sin_ser_un_error_http()
    {
        using var respuesta = await _api.PostAsync("/api/programaciones/vista-previa", """{ "programacion": { "tipo": "cron", "expresion": "mal" } }""");

        var previa = await ApiDePrueba.JsonAsync(respuesta);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.False((bool?)previa["valida"]);
        Assert.Equal("programacion.expresion", (string?)previa["errores"]![0]!["campo"]);
        Assert.Empty(previa["proximas"]!.AsArray());
    }

    [Fact]
    public async Task La_vista_previa_sin_programacion_tambien_explica()
    {
        using var respuesta = await _api.PostAsync("/api/programaciones/vista-previa", "{}");

        var previa = await ApiDePrueba.JsonAsync(respuesta);
        Assert.False((bool?)previa["valida"]);
    }

    [Fact]
    public async Task La_vista_previa_de_reintentos_da_la_espera_de_cada_intento()
    {
        using var respuesta = await _api.PostAsync(
            "/api/reintentos/vista-previa",
            """{ "reintentos": { "maximoDeIntentos": 5, "estrategia": "exponencial", "esperaInicialSegundos": 5, "factor": 2, "esperaMaximaSegundos": 30, "jitter": "completo" } }""");

        var previa = await ApiDePrueba.JsonAsync(respuesta);
        Assert.True((bool?)previa["valida"]);
        var esperas = previa["esperas"]!.AsArray();
        Assert.Equal(4, esperas.Count);
        Assert.Equal([5.0, 10.0, 20.0, 30.0], esperas.Select(e => (double)e!["baseSegundos"]!).ToArray());
        Assert.Equal([0.0, 0.0, 0.0, 0.0], esperas.Select(e => (double)e!["minimaSegundos"]!).ToArray());
        Assert.Equal([5.0, 10.0, 20.0, 30.0], esperas.Select(e => (double)e!["maximaSegundos"]!).ToArray());
        Assert.Equal([1, 2, 3, 4], esperas.Select(e => (int)e!["despuesDelFallo"]!).ToArray());
    }

    [Fact]
    public async Task La_vista_previa_de_reintentos_invalidos_explica()
    {
        using var respuesta = await _api.PostAsync("/api/reintentos/vista-previa", """{ "reintentos": { "maximoDeIntentos": 50 } }""");

        var previa = await ApiDePrueba.JsonAsync(respuesta);
        Assert.False((bool?)previa["valida"]);
        Assert.Equal("reintentos.maximoDeIntentos", (string?)previa["errores"]![0]!["campo"]);
    }

    [Fact]
    public async Task Sin_reintentos_la_vista_previa_usa_los_de_siempre_y_con_un_solo_intento_no_hay_esperas()
    {
        var porOmision = await ApiDePrueba.JsonAsync(await _api.PostAsync("/api/reintentos/vista-previa", "{}"));
        Assert.Equal(2, porOmision["esperas"]!.AsArray().Count);

        var sinReintentos = await ApiDePrueba.JsonAsync(await _api.PostAsync("/api/reintentos/vista-previa", """{ "reintentos": { "maximoDeIntentos": 1 } }"""));
        Assert.Empty(sinReintentos["esperas"]!.AsArray());
    }

    [Fact]
    public async Task El_post_de_una_tarea_acepta_json_con_camelcase_sin_importar_las_mayusculas_de_las_propiedades()
    {
        using var respuesta = await _api.Cliente.PostAsJsonAsync(
            "/api/tareas",
            new { NOMBRE = "Mayúsculas", tipo = "falla", parametros = new { fallosAntesDeExito = 0 }, programacion = new { tipo = "manual" } });

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
    }
}
