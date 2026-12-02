using System.Collections.Concurrent;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Reintentos;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class ColaPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    private static PoliticaDeReintentos Politica => new(3, EstrategiaDeEspera.Fija, 5, 2, 300, TipoDeJitter.Ninguno);

    private DecisionDeFallo DecidirFallo(EjecucionHuerfana huerfana) =>
        DecisionDeFallo.Decidir(huerfana.Reintentos, huerfana.IntentosMaximos, huerfana.Fallos + 1, true, null, _escenario.Ahora, 0);

    // ---- Reclamar -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Reclamar_pone_la_ejecucion_en_curso_con_un_arrendamiento_y_registra_el_intento()
    {
        var tarea = await _escenario.TareaAsync(nombre: "Latido", parametros: """{ "segundos": 4 }""");
        var pendiente = await _escenario.EjecucionAsync(tarea);

        var reclamadas = await _escenario.ReclamarAsync("trabajador-a", cantidad: 5, arriendoSegundos: 30);

        var reclamada = Assert.Single(reclamadas);
        Assert.Equal(pendiente.Id, reclamada.EjecucionId);
        Assert.Equal(tarea.Id, reclamada.TareaId);
        Assert.Equal("Latido", reclamada.NombreDeTarea);
        Assert.Equal("espera", reclamada.Tipo);
        Assert.Equal(4, reclamada.Parametros.GetProperty("segundos").GetInt32());
        Assert.Equal(1, reclamada.Intento);
        Assert.Equal(0, reclamada.Fallos);
        Assert.Equal(3, reclamada.IntentosMaximos);
        Assert.Equal(tarea.Reintentos, reclamada.Reintentos);
        Assert.Equal(60, reclamada.TiempoLimiteSegundos);

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.EnCurso, guardada.Estado);
        Assert.Equal("trabajador-a", guardada.TrabajadorId);
        Assert.Equal(_escenario.Ahora.AddSeconds(30), guardada.ArrendadaHasta);
        Assert.Equal(1, guardada.IntentosHechos);
        Assert.Equal(_escenario.Ahora, guardada.IniciadaEn);

        var intento = Assert.Single(guardada.Intentos);
        Assert.Equal(1, intento.Numero);
        Assert.Equal(EstadoDeIntento.EnCurso, intento.Estado);
        Assert.Equal("trabajador-a", intento.TrabajadorId);
        Assert.Equal(_escenario.Ahora, intento.IniciadoEn);
        Assert.Null(intento.TerminadoEn);
    }

    [Fact]
    public async Task Reclamar_sin_nada_disponible_devuelve_una_lista_vacia()
    {
        Assert.Empty(await _escenario.ReclamarAsync("trabajador-a"));
        Assert.Empty(await _escenario.ReclamarAsync("trabajador-a", cantidad: 0));
    }

    [Fact]
    public async Task Reclamar_no_toma_lo_que_todavia_no_esta_disponible_ni_lo_que_ya_esta_en_curso_o_terminado()
    {
        var tarea = await _escenario.TareaAsync();
        var futura = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, disponibleDesde: _escenario.Ahora.AddSeconds(10));
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EnCurso, intentosHechos: 1);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora);

        Assert.Empty(await _escenario.ReclamarAsync("trabajador-a", 10));

        _escenario.Reloj.Advance(TimeSpan.FromSeconds(10));
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a", 10));
        Assert.Equal(futura.Id, reclamada.EjecucionId);
    }

    [Fact]
    public async Task Un_reintento_reclamado_sigue_contando_los_intentos_y_los_fallos()
    {
        var tarea = await _escenario.TareaAsync();
        var enEspera = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, fallos: 1, intentosHechos: 1);

        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        Assert.Equal(enEspera.Id, reclamada.EjecucionId);
        Assert.Equal(2, reclamada.Intento);
        Assert.Equal(1, reclamada.Fallos);
    }

    [Fact]
    public async Task Reclamar_respeta_la_cantidad_y_el_orden_de_disponibilidad()
    {
        var tarea = await _escenario.TareaAsync();
        var tercera = await _escenario.EjecucionAsync(tarea, disponibleDesde: _escenario.Ahora.AddSeconds(-1));
        var primera = await _escenario.EjecucionAsync(tarea, disponibleDesde: _escenario.Ahora.AddSeconds(-30));
        var segunda = await _escenario.EjecucionAsync(tarea, disponibleDesde: _escenario.Ahora.AddSeconds(-10));

        var dos = await _escenario.ReclamarAsync("trabajador-a", cantidad: 2);

        // Se llevan las dos que llevan más tiempo disponibles; la que se liberó hace un segundo espera.
        Assert.Equal(new HashSet<Guid> { primera.Id, segunda.Id }, dos.Select(r => r.EjecucionId).ToHashSet());
        Assert.Equal(EstadoDeEjecucion.Pendiente, (await _escenario.LeerAsync(tercera.Id)).Estado);
    }

    [Fact]
    public async Task Varios_trabajadores_reclaman_en_paralelo_y_cada_ejecucion_se_entrega_una_sola_vez()
    {
        var tarea = await _escenario.TareaAsync();
        for (var i = 0; i < 120; i++)
        {
            await _escenario.EjecucionAsync(tarea);
        }

        var entregadas = new ConcurrentBag<(string Trabajador, Guid Ejecucion)>();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(n => Task.Run(async () =>
        {
            var trabajador = $"trabajador-{n}";
            while (true)
            {
                var lote = await _escenario.ReclamarAsync(trabajador, cantidad: 7);
                if (lote.Count == 0)
                {
                    return;
                }

                foreach (var reclamada in lote)
                {
                    entregadas.Add((trabajador, reclamada.EjecucionId));
                }
            }
        })));

        Assert.Equal(120, entregadas.Count);
        Assert.Equal(120, entregadas.Select(e => e.Ejecucion).Distinct().Count());
        Assert.Equal(120, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones WHERE estado = 'en_curso' AND intentos_hechos = 1"));
        Assert.Equal(120, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM intentos WHERE numero = 1 AND estado = 'en_curso'"));

        // Cada ejecución quedó con el trabajador que la recibió.
        foreach (var (trabajador, ejecucion) in entregadas.Take(20))
        {
            Assert.Equal(trabajador, (await _escenario.LeerAsync(ejecucion)).TrabajadorId);
        }
    }

    [Fact]
    public async Task Reclamar_avisa_con_NOTIFY()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);

        var avisos = await _escenario.AvisosDeAsync(() => _escenario.ReclamarAsync("trabajador-a"));

        Assert.Contains($$"""{"t":"ejecuciones","j":"{{tarea.Id}}"}""", avisos);
    }

    // ---- Renovar el arrendamiento -----------------------------------------------------------------------------

    [Fact]
    public async Task Renovar_extiende_el_arrendamiento_del_dueno()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(20));

        var latido = await _escenario.Cola.RenovarAsync(
            reclamada.EjecucionId, reclamada.Intento, "trabajador-a", TimeSpan.FromSeconds(30), _escenario.Ahora, CancellationToken.None);

        Assert.True(latido.Vigente);
        Assert.False(latido.CancelacionSolicitada);
        Assert.Equal(_escenario.Ahora.AddSeconds(30), (await _escenario.LeerAsync(reclamada.EjecucionId)).ArrendadaHasta);
    }

    [Fact]
    public async Task Renovar_avisa_que_alguien_pidio_cancelar()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET cancelacion_solicitada = true WHERE id = '{reclamada.EjecucionId}'");

        var latido = await _escenario.Cola.RenovarAsync(
            reclamada.EjecucionId, reclamada.Intento, "trabajador-a", TimeSpan.FromSeconds(30), _escenario.Ahora, CancellationToken.None);

        Assert.True(latido.Vigente);
        Assert.True(latido.CancelacionSolicitada);
    }

    [Theory]
    [InlineData("trabajador-b", 1)]
    [InlineData("trabajador-a", 2)]
    public async Task Renovar_no_vale_para_quien_no_es_el_dueno_ni_para_otro_intento(string trabajador, int intento)
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        var vencia = (await _escenario.LeerAsync(reclamada.EjecucionId)).ArrendadaHasta;
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(10));

        var latido = await _escenario.Cola.RenovarAsync(
            reclamada.EjecucionId, intento, trabajador, TimeSpan.FromSeconds(30), _escenario.Ahora, CancellationToken.None);

        Assert.False(latido.Vigente);
        Assert.Equal(vencia, (await _escenario.LeerAsync(reclamada.EjecucionId)).ArrendadaHasta);
    }

    // ---- Terminar ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Terminar_con_exito_cierra_la_ejecucion_y_el_intento()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(3));

        var logrado = await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso);

        Assert.True(logrado);
        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Exitosa, guardada.Estado);
        Assert.Equal(_escenario.Ahora, guardada.TerminadaEn);
        Assert.Null(guardada.TrabajadorId);
        Assert.Null(guardada.ArrendadaHasta);
        Assert.Null(guardada.Mensaje);
        Assert.Equal(0, guardada.Fallos);

        var intento = Assert.Single(guardada.Intentos);
        Assert.Equal(EstadoDeIntento.Exitoso, intento.Estado);
        Assert.Equal(_escenario.Ahora, intento.TerminadoEn);
        Assert.Equal(250, intento.DuracionMs);
        Assert.Equal("salida de prueba", intento.Salida);
    }

    [Fact]
    public async Task Un_fallo_con_reintento_deja_la_ejecucion_esperando_su_hora()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        var decision = new DecisionDeFallo.Reintentar(_escenario.Ahora.AddSeconds(5), TimeSpan.FromSeconds(5));

        var logrado = await _escenario.TerminarAsync(
            reclamada, "trabajador-a", ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido, decision, error: "El destino respondió 503");

        Assert.True(logrado);
        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, guardada.Estado);
        Assert.Equal(1, guardada.Fallos);
        Assert.Equal(_escenario.Ahora.AddSeconds(5), guardada.DisponibleDesde);
        Assert.Equal("El destino respondió 503", guardada.Mensaje);
        Assert.Null(guardada.TerminadaEn);
        Assert.Null(guardada.TrabajadorId);
        Assert.Equal(EstadoDeIntento.Fallido, Assert.Single(guardada.Intentos).Estado);
        Assert.Equal("El destino respondió 503", guardada.Intentos[0].Error);

        // Todavía no se puede reclamar; a la hora del reintento, sí, y es el intento 2.
        Assert.Empty(await _escenario.ReclamarAsync("trabajador-b"));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(2, Assert.Single(await _escenario.ReclamarAsync("trabajador-b")).Intento);
    }

    [Fact]
    public async Task Un_fallo_sin_mas_intentos_deja_la_ejecucion_fallida()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        var decision = new DecisionDeFallo.Rendirse(MotivoDeRendicion.ErrorPermanente);

        await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido, decision, error: "El destino respondió 404");

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Fallida, guardada.Estado);
        Assert.Equal(1, guardada.Fallos);
        Assert.Equal(_escenario.Ahora, guardada.TerminadaEn);
        Assert.Equal("El destino respondió 404", guardada.Mensaje);
        Assert.Empty(await _escenario.ReclamarAsync("trabajador-b"));
    }

    [Fact]
    public async Task Un_tiempo_agotado_se_anota_como_tal_en_el_intento()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        var decision = new DecisionDeFallo.Reintentar(_escenario.Ahora.AddSeconds(5), TimeSpan.FromSeconds(5));

        await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Fallo, EstadoDeIntento.TiempoAgotado, decision, "Se agotó el tiempo límite de 60 s");

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeIntento.TiempoAgotado, Assert.Single(guardada.Intentos).Estado);
        Assert.Equal(1, guardada.Fallos);
    }

    [Fact]
    public async Task Una_cancelacion_deja_la_ejecucion_cancelada_sin_gastar_un_fallo()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Cancelado, EstadoDeIntento.Cancelado);

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Cancelada, guardada.Estado);
        Assert.Equal(0, guardada.Fallos);
        Assert.Equal(_escenario.Ahora, guardada.TerminadaEn);
        Assert.Equal(EstadoDeIntento.Cancelado, Assert.Single(guardada.Intentos).Estado);
    }

    [Fact]
    public async Task Devolver_la_ejecucion_al_apagarse_la_deja_pendiente_sin_gastar_un_fallo()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Devuelto, EstadoDeIntento.Interrumpido);

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Pendiente, guardada.Estado);
        Assert.Equal(0, guardada.Fallos);
        Assert.Equal(1, guardada.IntentosHechos);
        Assert.Null(guardada.TrabajadorId);
        Assert.Equal(EstadoDeIntento.Interrumpido, Assert.Single(guardada.Intentos).Estado);

        // Otro trabajador la toma de inmediato, como el intento 2.
        Assert.Equal(2, Assert.Single(await _escenario.ReclamarAsync("trabajador-b")).Intento);
    }

    [Fact]
    public async Task Un_fallo_sin_decision_es_un_error_de_uso()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido));
    }

    [Fact]
    public async Task Un_error_larguisimo_se_recorta_para_caber_en_la_columna()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        await _escenario.TerminarAsync(
            reclamada, "trabajador-a", ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido,
            new DecisionDeFallo.Rendirse(MotivoDeRendicion.ErrorPermanente), error: new string('x', 5_000));

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(2_000, guardada.Mensaje!.Length);
        Assert.EndsWith("…", guardada.Mensaje);
    }

    // ---- El cercado y la recuperación -------------------------------------------------------------------------

    [Fact]
    public async Task Un_trabajador_zombi_no_puede_escribir_el_resultado_de_una_ejecucion_que_otro_ya_recupero()
    {
        var tarea = await _escenario.TareaAsync(reintentos: Politica);
        var pendiente = await _escenario.EjecucionAsync(tarea);

        // El trabajador A toma la ejecución y se "congela" (una pausa larga, una red caída).
        var deA = Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(31));

        // Un recuperador ve el arrendamiento vencido y manda la ejecución a esperar su reintento.
        var recuperadas = await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None);
        Assert.Equal(1, recuperadas);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(6));

        // El trabajador B toma el reintento: es el intento 2.
        var deB = Assert.Single(await _escenario.ReclamarAsync("trabajador-b"));
        Assert.Equal(2, deB.Intento);

        // A despierta e intenta cerrar su intento 1 como un éxito: no puede, y no cambia nada.
        var zombi = await _escenario.TerminarAsync(deA, "trabajador-a", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso);
        Assert.False(zombi);

        // Tampoco puede cerrar el intento 2, que es de B.
        var intentoAjeno = await _escenario.Cola.TerminarAsync(
            new TerminoDeIntento(pendiente.Id, 2, "trabajador-a", _escenario.Ahora, ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso, "", TimeSpan.Zero, null, null),
            CancellationToken.None);
        Assert.False(intentoAjeno);

        var enCurso = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.EnCurso, enCurso.Estado);
        Assert.Equal("trabajador-b", enCurso.TrabajadorId);
        Assert.Equal(2, enCurso.IntentosHechos);
        Assert.Equal(EstadoDeIntento.Interrumpido, enCurso.Intentos.Single(i => i.Numero == 1).Estado);
        Assert.Equal("", enCurso.Intentos.Single(i => i.Numero == 1).Salida);

        // B sí puede cerrar su intento.
        Assert.True(await _escenario.TerminarAsync(deB, "trabajador-b", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso));
        Assert.Equal(EstadoDeEjecucion.Exitosa, (await _escenario.LeerAsync(pendiente.Id)).Estado);
    }

    [Fact]
    public async Task Cerrar_dos_veces_el_mismo_intento_solo_funciona_la_primera()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));

        Assert.True(await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso));
        Assert.False(await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso));
    }

    [Fact]
    public async Task Terminar_una_ejecucion_que_se_borro_se_descarta_sin_error()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a"));
        await _escenario.EjecutarSqlAsync($"DELETE FROM tareas WHERE id = '{tarea.Id}'");

        Assert.False(await _escenario.TerminarAsync(reclamada, "trabajador-a", ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso));
    }

    [Fact]
    public async Task Recuperar_manda_a_reintentar_lo_que_tiene_el_arrendamiento_vencido_y_cuenta_un_fallo()
    {
        var tarea = await _escenario.TareaAsync(reintentos: Politica);
        var pendiente = await _escenario.EjecucionAsync(tarea);
        Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(31));

        var recuperadas = await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None);

        Assert.Equal(1, recuperadas);
        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, guardada.Estado);
        Assert.Equal(1, guardada.Fallos);
        Assert.Equal(_escenario.Ahora.AddSeconds(5), guardada.DisponibleDesde);
        Assert.Null(guardada.TrabajadorId);
        Assert.Null(guardada.ArrendadaHasta);
        Assert.Contains("trabajador-a dejó de responder", guardada.Mensaje);

        var intento = Assert.Single(guardada.Intentos);
        Assert.Equal(EstadoDeIntento.Interrumpido, intento.Estado);
        Assert.Equal(_escenario.Ahora, intento.TerminadoEn);
        Assert.Contains("trabajador-a dejó de responder", intento.Error);
    }

    [Fact]
    public async Task Recuperar_una_ejecucion_en_su_ultimo_intento_la_deja_fallida()
    {
        var tarea = await _escenario.TareaAsync(reintentos: Politica);
        var pendiente = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, fallos: 2, intentosHechos: 2, intentosMaximos: 3);
        Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(31));

        await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None);

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Fallida, guardada.Estado);
        Assert.Equal(3, guardada.Fallos);
        Assert.Equal(_escenario.Ahora, guardada.TerminadaEn);
    }

    [Fact]
    public async Task Recuperar_una_ejecucion_cuya_cancelacion_se_pidio_la_deja_cancelada()
    {
        var tarea = await _escenario.TareaAsync(reintentos: Politica);
        var pendiente = await _escenario.EjecucionAsync(tarea);
        Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET cancelacion_solicitada = true WHERE id = '{pendiente.Id}'");
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(31));

        await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None);

        var guardada = await _escenario.LeerAsync(pendiente.Id);
        Assert.Equal(EstadoDeEjecucion.Cancelada, guardada.Estado);
        Assert.Equal(0, guardada.Fallos);
    }

    [Fact]
    public async Task Recuperar_no_toca_los_arrendamientos_vigentes()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(29));

        var recuperadas = await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None);

        Assert.Equal(0, recuperadas);
        Assert.Equal(EstadoDeEjecucion.EnCurso, (await _escenario.LeerAsync(pendiente.Id)).Estado);
    }

    [Fact]
    public async Task Un_latido_a_tiempo_evita_que_la_ejecucion_se_recupere()
    {
        var tarea = await _escenario.TareaAsync();
        var pendiente = await _escenario.EjecucionAsync(tarea);
        var reclamada = Assert.Single(await _escenario.ReclamarAsync("trabajador-a", arriendoSegundos: 30));

        for (var i = 0; i < 4; i++)
        {
            _escenario.Reloj.Advance(TimeSpan.FromSeconds(20));
            await _escenario.Cola.RenovarAsync(reclamada.EjecucionId, 1, "trabajador-a", TimeSpan.FromSeconds(30), _escenario.Ahora, CancellationToken.None);
            Assert.Equal(0, await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 10, CancellationToken.None));
        }

        Assert.Equal(EstadoDeEjecucion.EnCurso, (await _escenario.LeerAsync(pendiente.Id)).Estado);
    }

    [Fact]
    public async Task Varios_recuperadores_a_la_vez_recuperan_cada_ejecucion_una_sola_vez()
    {
        var tarea = await _escenario.TareaAsync(reintentos: Politica);
        for (var i = 0; i < 24; i++)
        {
            await _escenario.EjecucionAsync(tarea);
        }

        Assert.Equal(24, (await _escenario.ReclamarAsync("trabajador-a", cantidad: 100, arriendoSegundos: 1)).Count);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(2));

        var recuperadasPorCadaUno = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var total = 0;
            int hechas;
            do
            {
                hechas = await _escenario.Cola.RecuperarVencidasAsync(_escenario.Ahora, DecidirFallo, 5, CancellationToken.None);
                total += hechas;
            }
            while (hechas > 0);
            return total;
        })));

        Assert.Equal(24, recuperadasPorCadaUno.Sum());
        Assert.Equal(24, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones WHERE estado = 'esperando_reintento' AND fallos = 1"));
        Assert.Equal(24, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM intentos WHERE estado = 'interrumpido'"));
    }

    // ---- Trabajadores -----------------------------------------------------------------------------------------

    [Fact]
    public async Task El_latido_del_trabajador_crea_su_fila_y_despues_la_actualiza()
    {
        var inicio = _escenario.Ahora;
        var instancia = new InstanciaDeTrabajador("trabajador-a", "contenedor-1", "1.0.0", 4, 0, inicio);

        await _escenario.Trabajadores.LatirAsync(instancia, _escenario.Ahora, CancellationToken.None);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(5));
        await _escenario.Trabajadores.LatirAsync(instancia with { EnCurso = 3 }, _escenario.Ahora, CancellationToken.None);

        Assert.Equal(1, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM trabajadores"));
        Assert.Equal(3, await _escenario.ConsultarAsync<int>("SELECT en_curso FROM trabajadores WHERE id = 'trabajador-a'"));
        Assert.Equal("contenedor-1", await _escenario.ConsultarAsync<string>("SELECT host FROM trabajadores WHERE id = 'trabajador-a'"));
        Assert.Equal(inicio.AddSeconds(5), await _escenario.ConsultarAsync<DateTimeOffset>("SELECT ultimo_latido FROM trabajadores WHERE id = 'trabajador-a'"));
        Assert.Equal(inicio, await _escenario.ConsultarAsync<DateTimeOffset>("SELECT iniciado_en FROM trabajadores WHERE id = 'trabajador-a'"));
    }

    [Fact]
    public async Task Detener_marca_al_trabajador_y_un_latido_posterior_lo_revive()
    {
        var instancia = new InstanciaDeTrabajador("trabajador-a", "contenedor-1", "1.0.0", 4, 2, _escenario.Ahora);
        await _escenario.Trabajadores.LatirAsync(instancia, _escenario.Ahora, CancellationToken.None);

        await _escenario.Trabajadores.DetenerAsync("trabajador-a", _escenario.Ahora, CancellationToken.None);
        Assert.Equal(_escenario.Ahora, await _escenario.ConsultarAsync<DateTimeOffset>("SELECT detenido_en FROM trabajadores WHERE id = 'trabajador-a'"));
        Assert.Equal(0, await _escenario.ConsultarAsync<int>("SELECT en_curso FROM trabajadores WHERE id = 'trabajador-a'"));

        await _escenario.Trabajadores.LatirAsync(instancia, _escenario.Ahora, CancellationToken.None);
        Assert.True(await _escenario.ConsultarAsync<bool>("SELECT detenido_en IS NULL FROM trabajadores WHERE id = 'trabajador-a'"));
    }
}
