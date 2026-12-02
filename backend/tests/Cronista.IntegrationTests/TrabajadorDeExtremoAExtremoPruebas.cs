using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.IntegrationTests.Apoyo;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.IntegrationTests;

/// <summary>El trabajador completo (planificador, ejecutor y recuperador) contra una base de datos real y un reloj de mentira.</summary>
[Collection(ColeccionDePostgres.Nombre)]
public class TrabajadorDeExtremoAExtremoPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    private static PoliticaDeReintentos CadaCincoSegundos(int maximo) => new(maximo, EstrategiaDeEspera.Fija, 5, 2, 300, TipoDeJitter.Ninguno);

    [Fact]
    public async Task Una_tarea_que_falla_dos_veces_se_reintenta_con_su_espera_y_sale_bien_al_tercer_intento()
    {
        var tarea = await _escenario.TareaAsync(
            tipo: "falla",
            parametros: """{ "fallosAntesDeExito": 2, "duracionMs": 0 }""",
            programacion: new ProgramacionCron("*/5 * * * *", "UTC"),
            proxima: _escenario.Ahora,
            reintentos: CadaCincoSegundos(4));
        var trabajador = new TrabajadorDePrueba(_escenario);

        await trabajador.Planificador.CicloAsync(default);
        var ejecucion = Assert.Single(await _escenario.EjecucionesDeAsync(tarea.Id));

        // Intento 1: falla y queda esperando cinco segundos.
        Assert.Equal(1, await trabajador.Ejecutor.CicloAsync(default));
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();
        var despuesDelPrimero = await _escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, despuesDelPrimero.Estado);
        Assert.Equal(1, despuesDelPrimero.Fallos);
        Assert.Equal(_escenario.Ahora.AddSeconds(5), despuesDelPrimero.DisponibleDesde);

        // Antes de la hora no hay nada que reclamar.
        Assert.Equal(0, await trabajador.Ejecutor.CicloAsync(default));

        // Intento 2: también falla.
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, await trabajador.Ejecutor.CicloAsync(default));
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();
        Assert.Equal(2, (await _escenario.LeerAsync(ejecucion.Id)).Fallos);

        // Intento 3: sale bien.
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, await trabajador.Ejecutor.CicloAsync(default));
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var final = await _escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.Exitosa, final.Estado);
        Assert.Equal(2, final.Fallos);
        Assert.Equal(3, final.IntentosHechos);
        Assert.Equal(
            [EstadoDeIntento.Fallido, EstadoDeIntento.Fallido, EstadoDeIntento.Exitoso],
            final.Intentos.OrderBy(i => i.Numero).Select(i => i.Estado));
        Assert.Contains("Falla controlada: el intento 1 es de los 2 que fallan.", final.Intentos[0].Salida);
        Assert.Contains("Se reintenta en 5 s (fallo 1 de 4 intentos).", final.Intentos[0].Salida);
        Assert.Contains("Salió bien en el intento 3.", final.Intentos.Single(i => i.Numero == 3).Salida);
    }

    [Fact]
    public async Task Una_tarea_programada_corre_en_cada_ocurrencia_de_punta_a_punta()
    {
        var tarea = await _escenario.TareaAsync(
            tipo: "falla",
            parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""",
            programacion: new ProgramacionCron("* * * * *", "UTC"),
            proxima: _escenario.Ahora.AddMinutes(1));
        var trabajador = new TrabajadorDePrueba(_escenario);

        for (var minuto = 1; minuto <= 3; minuto++)
        {
            _escenario.Reloj.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(1, await trabajador.Planificador.CicloAsync(default));
            Assert.Equal(1, await trabajador.Ejecutor.CicloAsync(default));
            await trabajador.Ejecutor.EsperarALasQueCorrenAsync();
        }

        var ejecuciones = await _escenario.EjecucionesDeAsync(tarea.Id);
        Assert.Equal(3, ejecuciones.Count);
        Assert.All(ejecuciones, e => Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado));
        Assert.Equal(
            [Escenario.Inicio.AddMinutes(1), Escenario.Inicio.AddMinutes(2), Escenario.Inicio.AddMinutes(3)],
            ejecuciones.Select(e => e.ProgramadaPara));
    }

    [Fact]
    public async Task Si_un_trabajador_muere_a_media_ejecucion_otro_la_recupera_y_la_termina()
    {
        // La tarea tarda 5 s; falla el primer intento. El trabajador A la toma, pero su reloj se queda quieto: nunca late ni termina,
        // como un proceso al que le quitaron la corriente.
        var tarea = await _escenario.TareaAsync(
            tipo: "falla",
            parametros: """{ "fallosAntesDeExito": 1, "duracionMs": 5000 }""",
            reintentos: CadaCincoSegundos(3));
        var ejecucion = await _escenario.EjecucionAsync(tarea);
        var relojDeA = new FakeTimeProvider(Escenario.Inicio);
        var a = new TrabajadorDePrueba(_escenario, relojDeA);
        var b = new TrabajadorDePrueba(_escenario);

        Assert.Equal(1, await a.Ejecutor.CicloAsync(default));
        var enCurso = await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.EnCurso);
        Assert.Equal(a.Estado.Id, enCurso.TrabajadorId);

        // Pasan 31 segundos: el arrendamiento de 30 s venció. B lo recupera.
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(1, await b.Recuperador.CicloAsync(default));
        var recuperada = await _escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, recuperada.Estado);
        Assert.Equal(1, recuperada.Fallos);
        Assert.Equal(EstadoDeIntento.Interrumpido, Assert.Single(recuperada.Intentos).Estado);

        // B toma el reintento (el intento 2, que ya no falla) y lo termina cuando pasan sus 5 s de trabajo.
        _escenario.Reloj.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(1, await b.Ejecutor.CicloAsync(default));
        var final = await _escenario.EsperarEstadoAvanzandoElRelojAsync(ejecucion.Id, EstadoDeEjecucion.Exitosa, TimeSpan.FromSeconds(1));
        await b.Ejecutor.EsperarALasQueCorrenAsync();

        Assert.Equal(EstadoDeEjecucion.Exitosa, final.Estado);
        Assert.Equal(b.Estado.Id, final.Intentos.Single(i => i.Numero == 2).TrabajadorId);

        // A "despierta" y quiere escribir: el cercado se lo impide y no cambia nada.
        await a.Ejecutor.StopAsync(default);
        var despues = await _escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.Exitosa, despues.Estado);
        Assert.Equal(EstadoDeIntento.Interrumpido, despues.Intentos.Single(i => i.Numero == 1).Estado);
        Assert.Equal(EstadoDeIntento.Exitoso, despues.Intentos.Single(i => i.Numero == 2).Estado);
    }

    [Fact]
    public async Task Un_apagado_ordenado_devuelve_la_ejecucion_y_otro_trabajador_la_toma_de_inmediato()
    {
        var tarea = await _escenario.TareaAsync(tipo: "espera", parametros: """{ "segundos": 600 }""");
        var ejecucion = await _escenario.EjecucionAsync(tarea);
        var a = new TrabajadorDePrueba(_escenario);
        var b = new TrabajadorDePrueba(_escenario);

        Assert.Equal(1, await a.Ejecutor.CicloAsync(default));
        await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.EnCurso);

        await a.Ejecutor.StopAsync(default);

        var devuelta = await _escenario.LeerAsync(ejecucion.Id);
        Assert.Equal(EstadoDeEjecucion.Pendiente, devuelta.Estado);
        Assert.Equal(0, devuelta.Fallos);
        Assert.Equal(EstadoDeIntento.Interrumpido, Assert.Single(devuelta.Intentos).Estado);

        Assert.Equal(1, await b.Ejecutor.CicloAsync(default));
        var enB = await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.EnCurso);
        Assert.Equal(2, enB.IntentosHechos);
        Assert.Equal(b.Estado.Id, enB.TrabajadorId);
        await b.Ejecutor.StopAsync(default);
    }

    [Fact]
    public async Task Pedir_cancelar_en_la_base_detiene_el_intento_en_el_siguiente_latido()
    {
        var tarea = await _escenario.TareaAsync(tipo: "espera", parametros: """{ "segundos": 600 }""");
        var ejecucion = await _escenario.EjecucionAsync(tarea);
        var trabajador = new TrabajadorDePrueba(_escenario);
        await trabajador.Ejecutor.CicloAsync(default);
        await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.EnCurso);

        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET cancelacion_solicitada = true WHERE id = '{ejecucion.Id}'");

        // El siguiente latido (a los 10 s) se entera.
        var cancelada = await _escenario.EsperarEstadoAvanzandoElRelojAsync(ejecucion.Id, EstadoDeEjecucion.Cancelada, TimeSpan.FromSeconds(1));
        Assert.Equal(0, cancelada.Fallos);
        Assert.Equal(EstadoDeIntento.Cancelado, Assert.Single(cancelada.Intentos).Estado);
    }

    [Fact]
    public async Task El_tiempo_limite_corta_al_manejador_y_la_ejecucion_se_reintenta()
    {
        var tarea = await _escenario.TareaAsync(tipo: "espera", parametros: """{ "segundos": 600 }""", reintentos: CadaCincoSegundos(2));
        var ejecucion = await _escenario.EjecucionAsync(tarea);
        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET tiempo_limite_segundos = 5 WHERE id = '{ejecucion.Id}'");
        var trabajador = new TrabajadorDePrueba(_escenario);
        await trabajador.Ejecutor.CicloAsync(default);
        await _escenario.EsperarEstadoAsync(ejecucion.Id, EstadoDeEjecucion.EnCurso);

        // A los 5 s se cumple el tiempo límite.
        var esperando = await _escenario.EsperarEstadoAvanzandoElRelojAsync(ejecucion.Id, EstadoDeEjecucion.EsperandoReintento, TimeSpan.FromSeconds(1));
        Assert.Equal(1, esperando.Fallos);
        Assert.Equal("Se agotó el tiempo límite de 5 s.", esperando.Mensaje);
        Assert.Equal(EstadoDeIntento.TiempoAgotado, Assert.Single(esperando.Intentos).Estado);
    }

    [Fact]
    public async Task Dos_trabajadores_comparten_las_ejecuciones_sin_repetir_ninguna()
    {
        var tarea = await _escenario.TareaAsync(tipo: "falla", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""");
        for (var i = 0; i < 40; i++)
        {
            await _escenario.EjecucionAsync(tarea);
        }

        var a = new TrabajadorDePrueba(_escenario);
        var b = new TrabajadorDePrueba(_escenario);
        int tomadas;
        do
        {
            // Los dos reclaman a la vez, como si llegaran al mismo segundo.
            var lote = await Task.WhenAll(a.Ejecutor.CicloAsync(default), b.Ejecutor.CicloAsync(default));
            tomadas = lote.Sum();
            await Task.WhenAll(a.Ejecutor.EsperarALasQueCorrenAsync(), b.Ejecutor.EsperarALasQueCorrenAsync());
        }
        while (tomadas > 0);

        Assert.Equal(40, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones WHERE estado = 'exitosa'"));
        Assert.Equal(40, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM intentos"));
        Assert.Equal(1, await _escenario.ConsultarAsync<int>("SELECT max(intentos_hechos) FROM ejecuciones"));
        Assert.Equal(2, await _escenario.ConsultarAsync<long>("SELECT count(DISTINCT trabajador_id) FROM intentos"));
    }

    [Fact]
    public async Task La_purga_del_historial_corre_como_una_tarea_mas()
    {
        var purga = await _escenario.TareaAsync(
            tipo: "purga", parametros: """{ "conservarDias": 30 }""", programacion: new ProgramacionManual(), nombre: "Limpieza del historial");
        var otra = await _escenario.TareaAsync();
        var vieja = await _escenario.EjecucionAsync(otra, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora.AddDays(-45));
        var reciente = await _escenario.EjecucionAsync(otra, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora.AddDays(-2));
        var ahora = await _escenario.EjecucionAsync(purga, EstadoDeEjecucion.Pendiente);
        var trabajador = new TrabajadorDePrueba(_escenario);

        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var terminada = await _escenario.LeerAsync(ahora.Id);
        Assert.Equal(EstadoDeEjecucion.Exitosa, terminada.Estado);
        Assert.Contains("Listo: 1 ejecuciones", Assert.Single(terminada.Intentos).Salida);
        Assert.Equal(0, await _escenario.ConsultarAsync<long>($"SELECT count(*) FROM ejecuciones WHERE id = '{vieja.Id}'"));
        Assert.Equal(1, await _escenario.ConsultarAsync<long>($"SELECT count(*) FROM ejecuciones WHERE id = '{reciente.Id}'"));
    }

    [Fact]
    public async Task Despues_de_un_apagon_del_servicio_cada_politica_hace_lo_suyo()
    {
        var ejecutarUna = await _escenario.TareaAsync(
            tipo: "falla", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""",
            programacion: new ProgramacionCron("*/5 * * * *", "UTC"), proxima: _escenario.Ahora);
        var omitir = await _escenario.TareaAsync(
            tipo: "falla", parametros: """{ "fallosAntesDeExito": 0, "duracionMs": 0 }""",
            programacion: new ProgramacionCron("*/5 * * * *", "UTC"), proxima: _escenario.Ahora,
            perdidas: Core.Tareas.PoliticaDeOcurrenciasPerdidas.Omitir);
        var trabajador = new TrabajadorDePrueba(_escenario);

        // Todo estuvo apagado 22 minutos.
        _escenario.Reloj.Advance(TimeSpan.FromMinutes(22));
        await trabajador.Planificador.CicloAsync(default);
        await trabajador.Ejecutor.CicloAsync(default);
        await trabajador.Ejecutor.EsperarALasQueCorrenAsync();

        var deLaPrimera = Assert.Single(await _escenario.EjecucionesDeAsync(ejecutarUna.Id));
        Assert.Equal(EstadoDeEjecucion.Exitosa, deLaPrimera.Estado);
        Assert.StartsWith("Se ejecuta con retraso", deLaPrimera.Nota);
        Assert.Null(deLaPrimera.Mensaje);

        var deLaSegunda = Assert.Single(await _escenario.EjecucionesDeAsync(omitir.Id));
        Assert.Equal(EstadoDeEjecucion.Omitida, deLaSegunda.Estado);
        Assert.Equal("El servicio estuvo detenido: se omitieron 5 ocurrencias.", deLaSegunda.Nota);
    }
}
