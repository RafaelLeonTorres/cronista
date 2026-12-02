using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Datos.Manejadores;
using Cronista.Trabajador.Configuracion;
using Cronista.Trabajador.Servicios;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cronista.IntegrationTests.Apoyo;

/// <summary>
/// Un trabajador armado a mano (el planificador, el ejecutor y el recuperador de verdad, con la cola de PostgreSQL de verdad), sin
/// los ciclos de fondo: la prueba da cada vuelta cuando quiere, con el reloj que quiere.
/// </summary>
public sealed class TrabajadorDePrueba
{
    public TrabajadorDePrueba(Escenario escenario, TimeProvider? reloj = null, Action<OpcionesDelTrabajador>? ajustar = null)
    {
        reloj ??= escenario.Reloj;
        var configuracion = new OpcionesDelTrabajador { Concurrencia = 4 };
        ajustar?.Invoke(configuracion);
        var opciones = Options.Create(configuracion);

        Estado = new EstadoDelTrabajador(reloj, configuracion.Concurrencia);
        var catalogo = new CatalogoDeManejadores([new ManejadorEspera(), new ManejadorFalla(), new ManejadorPurga(escenario.Datos)]);
        var intentos = new EjecutorDeIntentos(
            escenario.Cola, catalogo, SinSecretos.Instancia, new AzarCero(), opciones, Estado, reloj, NullLogger<EjecutorDeIntentos>.Instance);
        Ejecutor = new Ejecutor(escenario.Cola, intentos, Estado, opciones, reloj, NullLogger<Ejecutor>.Instance);
        Planificador = new Planificador(escenario.Planificacion, Estado, opciones, reloj, NullLogger<Planificador>.Instance);
        Recuperador = new Recuperador(escenario.Cola, new AzarCero(), opciones, reloj, NullLogger<Recuperador>.Instance);
    }

    public EstadoDelTrabajador Estado { get; }

    public Ejecutor Ejecutor { get; }

    public Planificador Planificador { get; }

    public Recuperador Recuperador { get; }

    private sealed class AzarCero : IFuenteDeAzar
    {
        public double Siguiente() => 0;
    }
}

public static class EsperasDeEscenario
{
    /// <summary>
    /// Espera a que la ejecución llegue a ese estado adelantando el reloj de mentira un paso en cada vuelta. Un intento arranca en
    /// otro hilo y registra sus temporizadores (el tiempo límite, el latido, una espera) un instante después de reclamarse: si la
    /// prueba adelantara el reloj una sola vez, podría hacerlo antes y el temporizador nunca se cumpliría.
    /// </summary>
    public static async Task<Cronista.Datos.Modelo.EjecucionEntidad> EsperarEstadoAvanzandoElRelojAsync(
        this Escenario escenario, Guid ejecucionId, EstadoDeEjecucion estado, TimeSpan paso, int milisegundos = 15_000)
    {
        using var limite = new CancellationTokenSource(milisegundos);
        while (true)
        {
            var actual = await escenario.LeerAsync(ejecucionId);
            if (actual.Estado == estado)
            {
                return actual;
            }

            escenario.Reloj.Advance(paso);
            try
            {
                await Task.Delay(20, limite.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"La ejecución {ejecucionId} siguió {actual.Estado} y no llegó a {estado} en {milisegundos} ms, aun adelantando el reloj.");
            }
        }
    }

    /// <summary>Espera, en tiempo real, a que la ejecución llegue a ese estado en la base de datos.</summary>
    public static async Task<Cronista.Datos.Modelo.EjecucionEntidad> EsperarEstadoAsync(
        this Escenario escenario, Guid ejecucionId, EstadoDeEjecucion estado, int milisegundos = 10_000)
    {
        using var limite = new CancellationTokenSource(milisegundos);
        while (true)
        {
            var actual = await escenario.LeerAsync(ejecucionId);
            if (actual.Estado == estado)
            {
                return actual;
            }

            try
            {
                await Task.Delay(20, limite.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"La ejecución {ejecucionId} siguió {actual.Estado} y no llegó a {estado} en {milisegundos} ms.");
            }
        }
    }
}
