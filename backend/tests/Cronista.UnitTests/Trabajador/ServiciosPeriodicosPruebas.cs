using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Cronista.Trabajador.Configuracion;
using Cronista.Trabajador.Servicios;
using Cronista.UnitTests.Apoyo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.UnitTests.Trabajador;

public class PlanificadorPruebas
{
    private readonly FakeTimeProvider _reloj = new(Contextos.Programada);
    private readonly EstadoDelTrabajador _estado;
    private readonly OpcionesDelTrabajador _opciones = new() { LoteDePlanificacion = 10, ToleranciaSegundos = 60, MaximoDeActivasPorTarea = 3 };

    public PlanificadorPruebas()
    {
        _estado = new EstadoDelTrabajador(_reloj, 4);
    }

    private sealed class PlanificacionFalsa(params int[] respuestas) : IPlanificacion
    {
        private int _llamadas;

        public List<(DateTimeOffset Ahora, int Lote)> Llamadas { get; } = [];

        public Func<TareaPorPlanificar, PlanDeOcurrencias>? Planificar { get; private set; }

        public Task<int> PlanificarAsync(
            DateTimeOffset ahora, int lote, Func<TareaPorPlanificar, PlanDeOcurrencias> planificar, CancellationToken cancelacion)
        {
            Llamadas.Add((ahora, lote));
            Planificar = planificar;
            return Task.FromResult(_llamadas < respuestas.Length ? respuestas[_llamadas++] : 0);
        }
    }

    private Planificador Crear(IPlanificacion planificacion) =>
        new(planificacion, _estado, Options.Create(_opciones), _reloj, NullLogger<Planificador>.Instance);

    [Fact]
    public async Task Sigue_planificando_mientras_los_lotes_vengan_llenos()
    {
        var planificacion = new PlanificacionFalsa(10, 10, 3);

        var total = await Crear(planificacion).CicloAsync(default);

        Assert.Equal(23, total);
        Assert.Equal(3, planificacion.Llamadas.Count);
        Assert.All(planificacion.Llamadas, llamada => Assert.Equal(10, llamada.Lote));
    }

    [Fact]
    public async Task Un_lote_incompleto_termina_el_ciclo()
    {
        var planificacion = new PlanificacionFalsa(4);

        Assert.Equal(4, await Crear(planificacion).CicloAsync(default));
        Assert.Single(planificacion.Llamadas);
    }

    [Fact]
    public async Task Sin_nada_vencido_hace_una_sola_consulta()
    {
        var planificacion = new PlanificacionFalsa();

        Assert.Equal(0, await Crear(planificacion).CicloAsync(default));
        Assert.Single(planificacion.Llamadas);
    }

    [Fact]
    public async Task Planifica_con_la_hora_del_reloj_la_tolerancia_y_el_maximo_de_activas_de_la_configuracion()
    {
        var planificacion = new PlanificacionFalsa(1);
        await Crear(planificacion).CicloAsync(default);
        Assert.Equal(Contextos.Programada, planificacion.Llamadas[0].Ahora);

        // Una tarea que se perdió 5 minutos atrás, con 3 ejecuciones activas y traslape permitido: la perdida se omite.
        var tarea = new TareaPorPlanificar(
            Guid.NewGuid(), new ProgramacionCron("*/5 * * * *", "UTC"), Contextos.Programada.AddMinutes(-5),
            PoliticaDeTraslape.Permitir, PoliticaDeOcurrenciasPerdidas.EjecutarUna, EjecucionesActivas: 3);
        var plan = planificacion.Planificar!(tarea);

        var ocurrencia = Assert.Single(plan.Ocurrencias, o => o.ProgramadaPara == Contextos.Programada.AddMinutes(-5));
        Assert.True(ocurrencia.Omitida);
        Assert.Contains("el máximo", ocurrencia.Mensaje);
    }

    [Fact]
    public async Task El_ciclo_de_fondo_repite_cada_sondeo_hasta_que_se_apaga_el_host()
    {
        var planificacion = new PlanificacionFalsa();
        var planificador = Crear(planificacion);

        await planificador.StartAsync(default);
        await EsperarConReloj.HastaAvanzandoAsync(_reloj, TimeSpan.FromSeconds(1), () => planificacion.Llamadas.Count >= 3, "tres ciclos");

        await planificador.StopAsync(default);
        var llamadas = planificacion.Llamadas.Count;
        _reloj.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.Equal(llamadas, planificacion.Llamadas.Count);
    }

    [Fact]
    public async Task Un_error_de_la_base_de_datos_no_detiene_el_ciclo_de_fondo()
    {
        var planificacion = new PlanificacionQueFallaUnaVez();
        var planificador = Crear(planificacion);

        await planificador.StartAsync(default);
        await EsperarConReloj.HastaAvanzandoAsync(_reloj, TimeSpan.FromSeconds(1), () => planificacion.Llamadas >= 3, "tres intentos");
        await planificador.StopAsync(default);
    }

    private sealed class PlanificacionQueFallaUnaVez : IPlanificacion
    {
        public int Llamadas { get; private set; }

        public Task<int> PlanificarAsync(
            DateTimeOffset ahora, int lote, Func<TareaPorPlanificar, PlanDeOcurrencias> planificar, CancellationToken cancelacion) =>
            ++Llamadas == 1 ? throw new InvalidOperationException("La base de datos no responde.") : Task.FromResult(0);
    }
}

public class RecuperadorPruebas
{
    private readonly FakeTimeProvider _reloj = new(Contextos.Programada);
    private readonly ColaEnMemoria _cola = new();

    private Recuperador Crear(double azar = 0) =>
        new(_cola, new AzarFijo(azar), Options.Create(new OpcionesDelTrabajador { LoteDeRecuperacion = 5 }), _reloj, NullLogger<Recuperador>.Instance);

    private ColaEnMemoria.Registro EnCursoVencida(int fallos = 0, int maximos = 3)
    {
        var registro = _cola.Agregar(r =>
        {
            r.Estado = EstadoDeEjecucion.EnCurso;
            r.IntentosHechos = fallos + 1;
            r.Fallos = fallos;
            r.IntentosMaximos = maximos;
            r.TrabajadorId = "trabajador-muerto";
            r.ArrendadaHasta = Contextos.Programada.AddSeconds(-1);
        });
        registro.Intentos.Add(new ColaEnMemoria.IntentoRegistrado(fallos + 1, Cronista.Core.Ejecuciones.EstadoDeIntento.EnCurso, null, "", null));
        return registro;
    }

    [Fact]
    public async Task Una_ejecucion_huerfana_con_intentos_disponibles_espera_su_reintento()
    {
        var registro = EnCursoVencida(fallos: 0);

        Assert.Equal(1, await Crear().CicloAsync(default));

        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, registro.Estado);
        Assert.Equal(1, registro.Fallos);
        Assert.Equal(Contextos.Programada.AddSeconds(5), registro.DisponibleDesde);
    }

    [Fact]
    public async Task Una_huerfana_en_su_ultimo_intento_queda_fallida()
    {
        var registro = EnCursoVencida(fallos: 2, maximos: 3);

        await Crear().CicloAsync(default);

        Assert.Equal(EstadoDeEjecucion.Fallida, registro.Estado);
        Assert.Equal(3, registro.Fallos);
    }

    [Fact]
    public async Task Recupera_por_lotes_hasta_vaciar_lo_vencido()
    {
        for (var i = 0; i < 12; i++)
        {
            EnCursoVencida();
        }

        Assert.Equal(12, await Crear().CicloAsync(default));
        Assert.All(_cola.Ejecuciones, e => Assert.Equal(EstadoDeEjecucion.EsperandoReintento, e.Estado));
    }

    [Fact]
    public async Task No_toca_lo_que_aun_tiene_arrendamiento()
    {
        var registro = EnCursoVencida();
        registro.ArrendadaHasta = Contextos.Programada.AddSeconds(5);

        Assert.Equal(0, await Crear().CicloAsync(default));
        Assert.Equal(EstadoDeEjecucion.EnCurso, registro.Estado);
    }
}

public class OpcionesYEstadoPruebas
{
    private readonly ValidadorDeOpciones _validador = new();

    [Fact]
    public void La_configuracion_de_siempre_es_valida()
    {
        Assert.True(_validador.Validate(null, new OpcionesDelTrabajador()).Succeeded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public void La_concurrencia_tiene_limites(int concurrencia)
    {
        var resultado = _validador.Validate(null, new OpcionesDelTrabajador { Concurrencia = concurrencia });

        Assert.True(resultado.Failed);
        Assert.Contains("Concurrencia", resultado.FailureMessage);
    }

    [Fact]
    public void El_arrendamiento_debe_ser_al_menos_el_triple_del_latido()
    {
        Assert.True(_validador.Validate(null, new OpcionesDelTrabajador { ArriendoSegundos = 30, LatidoSegundos = 10 }).Succeeded);

        var resultado = _validador.Validate(null, new OpcionesDelTrabajador { ArriendoSegundos = 20, LatidoSegundos = 10 });
        Assert.True(resultado.Failed);
        Assert.Contains("triple", resultado.FailureMessage);
    }

    [Fact]
    public void Varios_errores_se_reportan_juntos()
    {
        var resultado = _validador.Validate(null, new OpcionesDelTrabajador { Concurrencia = 0, SondeoMilisegundos = 1, LoteDePlanificacion = 0 });

        Assert.Equal(3, resultado.Failures!.Count());
    }

    [Fact]
    public void El_estado_del_trabajador_lleva_su_nombre_y_cuenta_lo_que_corre()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);

        var estado = new EstadoDelTrabajador(reloj, 4);
        var otro = new EstadoDelTrabajador(reloj, 4);

        Assert.StartsWith(Environment.MachineName.ToLowerInvariant(), estado.Id);
        Assert.NotEqual(estado.Id, otro.Id);
        Assert.Equal(Contextos.Programada, estado.IniciadoEn);
        Assert.Equal(0, estado.EnCurso);
        estado.AjustarEnCurso(3);
        Assert.Equal(3, estado.EnCurso);
    }

    [Fact]
    public void Esta_vivo_mientras_todos_sus_servicios_completen_ciclos_dentro_de_la_tolerancia()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);
        var estado = new EstadoDelTrabajador(reloj, 4);
        var tolerancia = TimeSpan.FromSeconds(30);

        Assert.True(estado.EstaVivo(reloj.GetUtcNow(), tolerancia));

        reloj.Advance(TimeSpan.FromSeconds(31));
        Assert.False(estado.EstaVivo(reloj.GetUtcNow(), tolerancia));

        estado.RegistrarCicloDelPlanificador(reloj.GetUtcNow());
        estado.RegistrarCicloDelEjecutor(reloj.GetUtcNow());
        Assert.False(estado.EstaVivo(reloj.GetUtcNow(), tolerancia));

        estado.RegistrarLatido(reloj.GetUtcNow());
        Assert.True(estado.EstaVivo(reloj.GetUtcNow(), tolerancia));
    }
}
