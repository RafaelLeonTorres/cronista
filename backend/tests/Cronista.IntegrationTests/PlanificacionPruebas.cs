using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Tareas;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class PlanificacionPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    private static ProgramacionCron CadaCincoMinutos => new("*/5 * * * *", "UTC");

    [Fact]
    public async Task Una_tarea_vencida_recibe_su_ejecucion_con_la_copia_de_lo_que_hay_que_correr()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(1));

        var planificadas = await _escenario.PlanificarAsync();

        Assert.Equal(1, planificadas);
        var ejecucion = Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
        Assert.Equal(EstadoDeEjecucion.Pendiente, ejecucion.Estado);
        Assert.Equal(OrigenDeEjecucion.Programada, ejecucion.Origen);
        Assert.Equal(Escenario.Inicio, ejecucion.ProgramadaPara);
        Assert.Equal(_escenario.Ahora, ejecucion.DisponibleDesde);
        Assert.Equal("espera", ejecucion.Tipo);
        Assert.Equal(1, ejecucion.Parametros.GetProperty("segundos").GetInt32());
        Assert.Equal(tarea.Reintentos, ejecucion.Reintentos);
        Assert.Equal(3, ejecucion.IntentosMaximos);
        Assert.Equal(60, ejecucion.TiempoLimiteSegundos);
        Assert.Equal(0, ejecucion.IntentosHechos);
        Assert.Null(ejecucion.TerminadaEn);

        var despues = await _escenario.LeerTareaAsync(tarea.Id);
        Assert.Equal(Escenario.Inicio.AddMinutes(5), despues.ProximaEjecucion);
    }

    [Fact]
    public async Task Las_tareas_pausadas_sin_hora_o_con_la_hora_en_el_futuro_no_se_tocan()
    {
        var pausada = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora, activa: false);
        var sinHora = await _escenario.TareaAsync(programacion: new ProgramacionManual(), proxima: null);
        var horaFutura = _escenario.Ahora.AddMinutes(3);
        var futura = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: horaFutura);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(1));

        var planificadas = await _escenario.PlanificarAsync();

        Assert.Equal(0, planificadas);
        Assert.Empty(await _escenario.EjecucionesDeAsync(pausada.Id));
        Assert.Empty(await _escenario.EjecucionesDeAsync(sinHora.Id));
        Assert.Empty(await _escenario.EjecucionesDeAsync(futura.Id));
        Assert.Equal(horaFutura, (await _escenario.LeerTareaAsync(futura.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Planificar_dos_veces_seguidas_no_repite_la_ocurrencia()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        await _escenario.PlanificarAsync();

        // Aunque la tarea volviera a quedar con la misma hora (un error, una restauración), la ocurrencia no se duplica.
        await _escenario.EjecutarSqlAsync($"UPDATE tareas SET proxima_ejecucion = '{Escenario.Inicio:O}' WHERE id = '{tarea.Id}'");
        await _escenario.PlanificarAsync();

        Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
        Assert.Equal(Escenario.Inicio.AddMinutes(5), (await _escenario.LeerTareaAsync(tarea.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Varios_planificadores_a_la_vez_planean_una_sola_ejecucion_por_ocurrencia()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);

        // El primero que toma la tarea la retiene un rato: los demás deben saltarla sin esperar y sin planearla otra vez.
        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            _escenario.Planificacion.PlanificarAsync(
                _escenario.Ahora,
                50,
                vencida =>
                {
                    Thread.Sleep(200);
                    return PlanificadorDeOcurrencias.Planificar(vencida, _escenario.Ahora, TimeSpan.FromSeconds(60), 10);
                },
                CancellationToken.None))));

        Assert.Equal(1, resultados.Sum());
        Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
    }

    [Fact]
    public async Task Cada_tarea_se_planea_una_vez_aunque_varios_planificadores_trabajen_en_lotes_chicos()
    {
        var tareas = new List<Guid>();
        for (var i = 0; i < 30; i++)
        {
            tareas.Add((await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora)).Id);
        }

        var planificadoPorCadaUno = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var total = 0;
            int hechas;
            do
            {
                hechas = await _escenario.PlanificarAsync(lote: 5);
                total += hechas;
            }
            while (hechas > 0);
            return total;
        })));

        Assert.Equal(30, planificadoPorCadaUno.Sum());
        Assert.Equal(30, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones"));
        Assert.Equal(30, await _escenario.ConsultarAsync<long>("SELECT count(DISTINCT tarea_id) FROM ejecuciones"));
        Assert.Equal(30, await _escenario.ConsultarAsync<long>(
            $"SELECT count(*) FROM tareas WHERE proxima_ejecucion = '{Escenario.Inicio.AddMinutes(5):O}'"));
        Assert.All(tareas, id => Assert.NotEqual(Guid.Empty, id));
    }

    [Fact]
    public async Task Con_traslape_omitir_y_una_ejecucion_activa_queda_una_omitida_con_su_motivo()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EnCurso, programadaPara: Escenario.Inicio.AddMinutes(-5), origen: OrigenDeEjecucion.Programada);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(1));

        await _escenario.PlanificarAsync();

        var ejecuciones = await _escenario.EjecucionesDeAsync(tarea.Id);
        var omitida = Assert.Single(ejecuciones, e => e.Estado == EstadoDeEjecucion.Omitida);
        Assert.Equal("La ejecución anterior sigue activa.", omitida.Nota);
        Assert.Equal(Escenario.Inicio, omitida.ProgramadaPara);
        Assert.NotNull(omitida.TerminadaEn);
        Assert.Equal(Escenario.Inicio.AddMinutes(5), (await _escenario.LeerTareaAsync(tarea.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Las_omitidas_y_las_terminadas_no_cuentan_como_activas()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Omitida, terminadaEn: _escenario.Ahora, programadaPara: Escenario.Inicio.AddMinutes(-15), origen: OrigenDeEjecucion.Programada);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora, programadaPara: Escenario.Inicio.AddMinutes(-10), origen: OrigenDeEjecucion.Programada);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: _escenario.Ahora, programadaPara: Escenario.Inicio.AddMinutes(-5), origen: OrigenDeEjecucion.Programada);

        await _escenario.PlanificarAsync();

        Assert.Contains(await _escenario.EjecucionesDeAsync(tarea.Id), e => e.Estado == EstadoDeEjecucion.Pendiente && e.ProgramadaPara == Escenario.Inicio);
    }

    [Fact]
    public async Task Despues_de_un_apagon_ejecutar_una_crea_una_sola_ejecucion_con_su_nota()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        _escenario.Reloj.Advance(TimeSpan.FromMinutes(22) + TimeSpan.FromSeconds(10));

        await _escenario.PlanificarAsync();

        var ejecucion = Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
        Assert.Equal(EstadoDeEjecucion.Pendiente, ejecucion.Estado);
        Assert.Equal(Escenario.Inicio, ejecucion.ProgramadaPara);
        Assert.Equal("Se ejecuta con retraso: el servicio estuvo detenido. Se saltaron 4 ocurrencias más.", ejecucion.Nota);
        Assert.Null(ejecucion.Mensaje);
        Assert.Equal(Escenario.Inicio.AddMinutes(25), (await _escenario.LeerTareaAsync(tarea.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Despues_de_un_apagon_omitir_deja_constancia_y_no_ejecuta_nada()
    {
        var tarea = await _escenario.TareaAsync(
            programacion: CadaCincoMinutos, proxima: _escenario.Ahora, perdidas: PoliticaDeOcurrenciasPerdidas.Omitir);
        _escenario.Reloj.Advance(TimeSpan.FromMinutes(22) + TimeSpan.FromSeconds(10));

        await _escenario.PlanificarAsync();

        var ejecucion = Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
        Assert.Equal(EstadoDeEjecucion.Omitida, ejecucion.Estado);
        Assert.Equal("El servicio estuvo detenido: se omitieron 5 ocurrencias.", ejecucion.Nota);
        Assert.Empty(await _escenario.ReclamarAsync("trabajador-a", 10));
    }

    [Fact]
    public async Task Una_tarea_de_una_sola_vez_se_planea_y_se_queda_sin_proxima()
    {
        var tarea = await _escenario.TareaAsync(programacion: new ProgramacionUnaVez(_escenario.Ahora), proxima: _escenario.Ahora);
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(2));

        await _escenario.PlanificarAsync();

        Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));
        Assert.Null((await _escenario.LeerTareaAsync(tarea.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Una_tarea_que_no_se_puede_planificar_no_frena_a_las_demas()
    {
        var mala = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);
        var buena = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);

        var planificadas = await _escenario.Planificacion.PlanificarAsync(
            _escenario.Ahora,
            50,
            vencida => vencida.Id == mala.Id
                ? throw new InvalidOperationException("La zona horaria no existe.")
                : PlanificadorDeOcurrencias.Planificar(vencida, _escenario.Ahora, TimeSpan.FromSeconds(60), 10),
            CancellationToken.None);

        Assert.Equal(2, planificadas);
        Assert.Empty(await _escenario.EjecucionesDeAsync(mala.Id));
        Assert.Single(await _escenario.EjecucionesDeAsync(buena.Id));
        Assert.Equal(_escenario.Ahora.AddMinutes(5), (await _escenario.LeerTareaAsync(mala.Id)).ProximaEjecucion);
    }

    [Fact]
    public async Task Planificar_avisa_con_NOTIFY_de_que_hay_ejecuciones_nuevas()
    {
        var tarea = await _escenario.TareaAsync(programacion: CadaCincoMinutos, proxima: _escenario.Ahora);

        var avisos = await _escenario.AvisosDeAsync(() => _escenario.PlanificarAsync());

        Assert.Contains($$"""{"t":"ejecuciones","j":"{{tarea.Id}}"}""", avisos);
    }
}
