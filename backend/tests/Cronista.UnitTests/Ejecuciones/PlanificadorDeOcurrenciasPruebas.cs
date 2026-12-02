using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Tareas;

namespace Cronista.UnitTests.Ejecuciones;

public class PlanificadorDeOcurrenciasPruebas
{
    private static readonly TimeSpan Tolerancia = TimeSpan.FromSeconds(60);

    private static DateTimeOffset Utc(int hora, int minuto, int segundo = 0) =>
        new(2026, 12, 2, hora, minuto, segundo, TimeSpan.Zero);

    private static readonly Programacion CadaCincoMinutos = new ProgramacionCron("*/5 * * * *", "UTC");

    private static TareaPorPlanificar Tarea(
        DateTimeOffset proxima,
        Programacion? programacion = null,
        PoliticaDeTraslape traslape = PoliticaDeTraslape.Omitir,
        PoliticaDeOcurrenciasPerdidas perdidas = PoliticaDeOcurrenciasPerdidas.EjecutarUna,
        int activas = 0) =>
        new(Guid.NewGuid(), programacion ?? CadaCincoMinutos, proxima, traslape, perdidas, activas);

    private static PlanDeOcurrencias Planificar(TareaPorPlanificar tarea, DateTimeOffset ahora, int maximoDeActivas = 10) =>
        PlanificadorDeOcurrencias.Planificar(tarea, ahora, Tolerancia, maximoDeActivas);

    [Fact]
    public void Una_ocurrencia_a_tiempo_se_planifica_y_la_tarea_sigue_con_la_siguiente()
    {
        var plan = Planificar(Tarea(Utc(12, 0)), ahora: Utc(12, 0, 1));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.Equal(new OcurrenciaPlanificada(Utc(12, 0), Omitida: false, Mensaje: null), ocurrencia);
        Assert.Equal(Utc(12, 5), plan.ProximaEjecucion);
    }

    [Fact]
    public void Una_tarea_que_todavia_no_vence_no_cambia()
    {
        var plan = Planificar(Tarea(Utc(12, 5)), ahora: Utc(12, 0));

        Assert.Empty(plan.Ocurrencias);
        Assert.Equal(Utc(12, 5), plan.ProximaEjecucion);
    }

    [Fact]
    public void Con_un_retraso_dentro_de_la_tolerancia_no_cuenta_como_perdida()
    {
        var plan = Planificar(Tarea(Utc(12, 0)), ahora: Utc(12, 0, 59));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.False(ocurrencia.Omitida);
        Assert.Null(ocurrencia.Mensaje);
    }

    [Fact]
    public void Si_el_servicio_estuvo_apagado_ejecutar_una_crea_una_sola_con_la_hora_de_la_mas_antigua()
    {
        // Apagado de 12:00 a 12:22: vencieron las 12:00, 12:05, 12:10, 12:15 y 12:20.
        var plan = Planificar(Tarea(Utc(12, 0)), ahora: Utc(12, 22, 10));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.Equal(Utc(12, 0), ocurrencia.ProgramadaPara);
        Assert.False(ocurrencia.Omitida);
        Assert.Equal("Se ejecuta con retraso: el servicio estuvo detenido. Se saltaron 4 ocurrencias más.", ocurrencia.Mensaje);
        Assert.Equal(Utc(12, 25), plan.ProximaEjecucion);
    }

    [Fact]
    public void Con_una_sola_perdida_el_mensaje_no_menciona_otras()
    {
        var plan = Planificar(Tarea(Utc(12, 0)), ahora: Utc(12, 3));

        Assert.Equal("Se ejecuta con retraso: el servicio estuvo detenido.", Assert.Single(plan.Ocurrencias).Mensaje);
    }

    [Fact]
    public void Si_el_servicio_estuvo_apagado_omitir_deja_constancia_de_cuantas_se_perdieron()
    {
        var plan = Planificar(Tarea(Utc(12, 0), perdidas: PoliticaDeOcurrenciasPerdidas.Omitir), ahora: Utc(12, 22, 10));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.Equal(Utc(12, 0), ocurrencia.ProgramadaPara);
        Assert.True(ocurrencia.Omitida);
        Assert.Equal("El servicio estuvo detenido: se omitieron 5 ocurrencias.", ocurrencia.Mensaje);
        Assert.Equal(Utc(12, 25), plan.ProximaEjecucion);
    }

    [Fact]
    public void Una_ocurrencia_perdida_en_singular()
    {
        var plan = Planificar(Tarea(Utc(12, 0), perdidas: PoliticaDeOcurrenciasPerdidas.Omitir), ahora: Utc(12, 3));

        Assert.Equal("El servicio estuvo detenido: se omitió 1 ocurrencia.", Assert.Single(plan.Ocurrencias).Mensaje);
    }

    [Fact]
    public void Despues_de_las_perdidas_la_que_esta_dentro_de_la_tolerancia_se_ejecuta_normal()
    {
        // 12:00, 12:05 y 12:10 se perdieron; 12:15 llegó hace 30 segundos.
        var tarea = Tarea(Utc(12, 0), traslape: PoliticaDeTraslape.Permitir);
        var plan = Planificar(tarea, ahora: Utc(12, 15, 30));

        Assert.Equal(2, plan.Ocurrencias.Count);
        Assert.Equal(Utc(12, 0), plan.Ocurrencias[0].ProgramadaPara);
        Assert.Equal(Utc(12, 15), plan.Ocurrencias[1].ProgramadaPara);
        Assert.All(plan.Ocurrencias, o => Assert.False(o.Omitida));
        Assert.Equal(Utc(12, 20), plan.ProximaEjecucion);
    }

    [Fact]
    public void Con_traslape_omitir_la_segunda_del_mismo_ciclo_queda_omitida()
    {
        var plan = Planificar(Tarea(Utc(12, 0)), ahora: Utc(12, 15, 30));

        Assert.False(plan.Ocurrencias[0].Omitida);
        Assert.True(plan.Ocurrencias[1].Omitida);
        Assert.Equal("La ejecución anterior sigue activa.", plan.Ocurrencias[1].Mensaje);
    }

    [Fact]
    public void Con_traslape_omitir_y_una_ejecucion_activa_la_nueva_se_omite()
    {
        var plan = Planificar(Tarea(Utc(12, 0), activas: 1), ahora: Utc(12, 0, 1));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.True(ocurrencia.Omitida);
        Assert.Equal("La ejecución anterior sigue activa.", ocurrencia.Mensaje);
        Assert.Equal(Utc(12, 5), plan.ProximaEjecucion);
    }

    [Fact]
    public void Con_traslape_permitir_se_ejecuta_aunque_haya_otra_activa()
    {
        var plan = Planificar(Tarea(Utc(12, 0), traslape: PoliticaDeTraslape.Permitir, activas: 3), ahora: Utc(12, 0, 1));

        Assert.False(Assert.Single(plan.Ocurrencias).Omitida);
    }

    [Fact]
    public void Con_traslape_permitir_hay_un_maximo_de_activas()
    {
        var plan = Planificar(
            Tarea(Utc(12, 0), traslape: PoliticaDeTraslape.Permitir, activas: 10), ahora: Utc(12, 0, 1), maximoDeActivas: 10);

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.True(ocurrencia.Omitida);
        Assert.Equal("Ya hay 10 ejecuciones activas de esta tarea, que es el máximo.", ocurrencia.Mensaje);
    }

    [Fact]
    public void Una_vez_se_planifica_y_ya_no_tiene_proxima()
    {
        var plan = Planificar(Tarea(Utc(12, 0), new ProgramacionUnaVez(Utc(12, 0))), ahora: Utc(12, 0, 2));

        Assert.False(Assert.Single(plan.Ocurrencias).Omitida);
        Assert.Null(plan.ProximaEjecucion);
    }

    [Fact]
    public void Una_vez_que_se_perdio_se_ejecuta_con_retraso_si_la_politica_lo_dice()
    {
        var plan = Planificar(Tarea(Utc(12, 0), new ProgramacionUnaVez(Utc(12, 0))), ahora: Utc(13, 0));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.False(ocurrencia.Omitida);
        Assert.StartsWith("Se ejecuta con retraso", ocurrencia.Mensaje);
        Assert.Null(plan.ProximaEjecucion);
    }

    [Fact]
    public void Despues_de_un_apagon_muy_largo_no_se_cuentan_todas_las_ocurrencias()
    {
        // Cada 10 segundos durante tres horas son 1,080 ocurrencias vencidas: más de las que se cuentan.
        var cadaDiezSegundos = new ProgramacionIntervalo(10, Utc(0, 0));
        var tarea = Tarea(Utc(12, 0), cadaDiezSegundos, perdidas: PoliticaDeOcurrenciasPerdidas.Omitir);

        var plan = Planificar(tarea, ahora: Utc(15, 0, 5));

        var ocurrencia = Assert.Single(plan.Ocurrencias);
        Assert.True(ocurrencia.Omitida);
        Assert.Equal("El servicio estuvo detenido: se omitieron más de 1,000 ocurrencias.", ocurrencia.Mensaje);
        Assert.Equal(Utc(15, 0, 10), plan.ProximaEjecucion);
    }
}
