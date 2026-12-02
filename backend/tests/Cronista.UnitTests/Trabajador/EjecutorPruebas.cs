using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Reintentos;
using Cronista.Trabajador.Configuracion;
using Cronista.Trabajador.Servicios;
using Cronista.UnitTests.Apoyo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.UnitTests.Trabajador;

public class EjecutorPruebas
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _reloj = new(Contextos.Programada);
    private readonly ColaEnMemoria _cola = new();
    private readonly OpcionesDelTrabajador _opciones = new() { Concurrencia = 4, ApagadoSegundos = 25 };
    private readonly EstadoDelTrabajador _estado;
    private readonly TaskCompletionSource _compuerta = new();

    public EjecutorPruebas()
    {
        _estado = new EstadoDelTrabajador(_reloj, capacidad: 4);
    }

    private Ejecutor Crear(IManejadorDeTarea manejador)
    {
        var opciones = Options.Create(_opciones);
        var intentos = new EjecutorDeIntentos(
            _cola, new CatalogoDeManejadores([manejador]), SinSecretos.Instancia, new AzarFijo(), opciones, _estado, _reloj,
            NullLogger<EjecutorDeIntentos>.Instance);
        return new Ejecutor(_cola, intentos, _estado, opciones, _reloj, NullLogger<Ejecutor>.Instance);
    }

    /// <summary>Un manejador que no termina hasta que se abre la compuerta (o se cancela).</summary>
    private ManejadorPorFuncion Bloqueado() => new("prueba", (_, cancelacion) => _compuerta.Task.WaitAsync(cancelacion));

    private void Agregar(int cuantas)
    {
        for (var i = 0; i < cuantas; i++)
        {
            _cola.Agregar(r => r.Tipo = "prueba");
        }
    }

    [Fact]
    public async Task No_corre_mas_ejecuciones_a_la_vez_que_su_concurrencia()
    {
        Agregar(6);
        var ejecutor = Crear(Bloqueado());

        Assert.Equal(4, await ejecutor.CicloAsync(default));
        Assert.Equal(4, ejecutor.EnCurso);
        Assert.Equal(4, _estado.EnCurso);
        Assert.Equal(4, _cola.Ejecuciones.Count(e => e.Estado == EstadoDeEjecucion.EnCurso));
        Assert.Equal(2, _cola.Ejecuciones.Count(e => e.Estado == EstadoDeEjecucion.Pendiente));

        // Con la capacidad llena no reclama nada.
        Assert.Equal(0, await ejecutor.CicloAsync(default));
        Assert.Equal(2, _cola.Ejecuciones.Count(e => e.Estado == EstadoDeEjecucion.Pendiente));

        // Al liberarse lugar, toma las que faltaban.
        _compuerta.SetResult();
        await Esperar.HastaAsync(() => ejecutor.EnCurso == 0, "que terminen las cuatro");
        Assert.Equal(2, await ejecutor.CicloAsync(default));
        await ejecutor.EsperarALasQueCorrenAsync();

        Assert.All(_cola.Ejecuciones, e => Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado));
        Assert.Equal(0, _estado.EnCurso);
    }

    [Fact]
    public async Task Reclama_solo_lo_que_le_cabe()
    {
        Agregar(10);
        var ejecutor = Crear(Bloqueado());
        await ejecutor.CicloAsync(default);

        _compuerta.SetResult();
        await Esperar.HastaAsync(() => ejecutor.EnCurso == 0);

        // Con 10 pendientes y 6 restantes, un ciclo pide como máximo 4.
        Assert.Equal(4, await ejecutor.CicloAsync(default));
        await ejecutor.EsperarALasQueCorrenAsync();
    }

    [Fact]
    public async Task Al_apagarse_cancela_lo_que_corre_y_lo_devuelve_a_la_cola()
    {
        Agregar(2);
        var ejecutor = Crear(Bloqueado());
        await ejecutor.CicloAsync(default);
        Assert.Equal(2, ejecutor.EnCurso);

        await ejecutor.StopAsync(default);

        Assert.Equal(0, ejecutor.EnCurso);
        Assert.All(_cola.Ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Pendiente, e.Estado);
            Assert.Equal(0, e.Fallos);
            Assert.Equal(EstadoDeIntento.Interrumpido, Assert.Single(e.Intentos).Estado);
        });
    }

    [Fact]
    public async Task Despues_de_apagarse_ya_no_reclama()
    {
        Agregar(2);
        var ejecutor = Crear(Bloqueado());

        await ejecutor.StopAsync(default);

        Assert.Equal(0, await ejecutor.CicloAsync(default));
        Assert.All(_cola.Ejecuciones, e => Assert.Equal(EstadoDeEjecucion.Pendiente, e.Estado));
    }

    [Fact]
    public async Task Si_un_manejador_ignora_la_cancelacion_el_apagado_no_se_queda_esperando_para_siempre()
    {
        _opciones.ApagadoSegundos = 1;
        Agregar(1);
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, _) => Task.Delay(Timeout.Infinite)));
        await ejecutor.CicloAsync(default);

        var apagado = ejecutor.StopAsync(default);
        for (var i = 0; i < 1_000 && !apagado.IsCompleted; i++)
        {
            _reloj.Advance(TimeSpan.FromSeconds(2));
            await Task.Delay(5);
        }

        await apagado.WaitAsync(Espera);

        // No alcanzó a cerrarse: se recuperará cuando venza su arrendamiento.
        Assert.Equal(EstadoDeEjecucion.EnCurso, Assert.Single(_cola.Ejecuciones).Estado);
    }

    [Fact]
    public async Task El_ciclo_de_fondo_reclama_cada_segundo_y_se_detiene_con_el_host()
    {
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, _) => Task.CompletedTask));
        Agregar(1);

        await ejecutor.StartAsync(default);
        await Esperar.HastaAsync(() => _cola.Ejecuciones.All(e => e.Estado == EstadoDeEjecucion.Exitosa), "la primera ejecución");

        // Una ejecución que llega después se toma en el siguiente sondeo, un segundo más tarde.
        Agregar(1);
        await EsperarConReloj.HastaAvanzandoAsync(
            _reloj, TimeSpan.FromSeconds(1), () => _cola.Ejecuciones.All(e => e.Estado == EstadoDeEjecucion.Exitosa), "la segunda ejecución");

        await ejecutor.StopAsync(default);
        Assert.Equal(2, _cola.Aceptados.Count);
    }

    [Fact]
    public async Task Un_error_al_reclamar_no_detiene_el_ciclo_de_fondo()
    {
        var fallida = new ColaQueFallaUnaVez(_cola);
        var opciones = Options.Create(_opciones);
        var intentos = new EjecutorDeIntentos(
            fallida, new CatalogoDeManejadores([new ManejadorPorFuncion("prueba", (_, _) => Task.CompletedTask)]), SinSecretos.Instancia,
            new AzarFijo(), opciones, _estado, _reloj, NullLogger<EjecutorDeIntentos>.Instance);
        var ejecutor = new Ejecutor(fallida, intentos, _estado, opciones, _reloj, NullLogger<Ejecutor>.Instance);
        Agregar(1);

        await ejecutor.StartAsync(default);
        await EsperarConReloj.HastaAvanzandoAsync(
            _reloj, TimeSpan.FromSeconds(1), () => _cola.Ejecuciones.All(e => e.Estado == EstadoDeEjecucion.Exitosa), "que un ciclo posterior sí la tome");
        Assert.True(fallida.Intentos >= 2);

        await ejecutor.StopAsync(default);
    }

    private sealed class ColaQueFallaUnaVez(ColaEnMemoria interna) : IColaDeEjecuciones
    {
        public int Intentos { get; private set; }

        public Task<IReadOnlyList<EjecucionReclamada>> ReclamarAsync(
            string trabajadorId, int cantidad, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion)
        {
            Intentos++;
            return Intentos == 1
                ? throw new InvalidOperationException("La base de datos no responde.")
                : interna.ReclamarAsync(trabajadorId, cantidad, arriendo, ahora, cancelacion);
        }

        public Task<LatidoDeEjecucion> RenovarAsync(Guid ejecucionId, int intento, string trabajadorId, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion) =>
            interna.RenovarAsync(ejecucionId, intento, trabajadorId, arriendo, ahora, cancelacion);

        public Task<bool> TerminarAsync(TerminoDeIntento termino, CancellationToken cancelacion) => interna.TerminarAsync(termino, cancelacion);

        public Task<int> RecuperarVencidasAsync(DateTimeOffset ahora, Func<EjecucionHuerfana, DecisionDeFallo> decidir, int lote, CancellationToken cancelacion) =>
            interna.RecuperarVencidasAsync(ahora, decidir, lote, cancelacion);
    }
}
