using System.Collections.Concurrent;
using Cronista.Core.Ejecuciones;
using Cronista.Trabajador.Configuracion;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cronista.Trabajador.Servicios;

/// <summary>
/// Cada segundo reclama las ejecuciones que le quepan (hasta <c>Concurrencia</c> a la vez) y las corre en segundo plano. Al
/// apagarse deja de reclamar, cancela lo que está corriendo y espera a que cada intento escriba su resultado (las
/// ejecuciones interrumpidas vuelven a la cola, sin gastar un intento).
/// </summary>
public sealed class Ejecutor(
    IColaDeEjecuciones cola,
    EjecutorDeIntentos intentos,
    EstadoDelTrabajador estado,
    IOptions<OpcionesDelTrabajador> opciones,
    TimeProvider reloj,
    ILogger<Ejecutor> registro) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, Task> _activas = new();
    private readonly CancellationTokenSource _apagado = new();
    private volatile bool _cerrando;

    /// <summary>Cuántas ejecuciones está corriendo ahora.</summary>
    public int EnCurso => _activas.Count;

    protected override async Task ExecuteAsync(CancellationToken parada)
    {
        while (!parada.IsCancellationRequested)
        {
            try
            {
                await CicloAsync(parada);
                estado.RegistrarCicloDelEjecutor(reloj.GetUtcNow());
            }
            catch (OperationCanceledException) when (parada.IsCancellationRequested)
            {
                break;
            }
            catch (Exception excepcion)
            {
                registro.LogError(excepcion, "Falló un ciclo del ejecutor; se intenta de nuevo");
            }

            try
            {
                await Task.Delay(opciones.Value.Sondeo, reloj, parada);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Reclama lo que quepa y lo echa a correr. Devuelve cuántas ejecuciones empezó.</summary>
    public async Task<int> CicloAsync(CancellationToken cancelacion)
    {
        var configuracion = opciones.Value;
        var libres = configuracion.Concurrencia - _activas.Count;
        if (_cerrando || libres <= 0)
        {
            return 0;
        }

        var reclamadas = await cola.ReclamarAsync(estado.Id, libres, configuracion.Arriendo, reloj.GetUtcNow(), cancelacion);
        foreach (var reclamada in reclamadas)
        {
            Iniciar(reclamada);
        }

        return reclamadas.Count;
    }

    /// <summary>Espera a que terminen las ejecuciones que están corriendo. Es para las pruebas.</summary>
    public Task EsperarALasQueCorrenAsync() => Task.WhenAll(_activas.Values);

    public override async Task StopAsync(CancellationToken cancelacion)
    {
        _cerrando = true;
        await base.StopAsync(cancelacion);

        if (_activas.IsEmpty)
        {
            return;
        }

        registro.LogInformation("Apagado: se cancelan {Cantidad} ejecuciones y se espera a que vuelvan a la cola", _activas.Count);
        await _apagado.CancelAsync();
        try
        {
            await Task.WhenAll(_activas.Values).WaitAsync(TimeSpan.FromSeconds(opciones.Value.ApagadoSegundos), reloj, cancelacion);
        }
        catch (TimeoutException)
        {
            registro.LogWarning(
                "Pasaron {Segundos} s y {Cantidad} ejecuciones no terminaron de cerrarse: se recuperarán cuando venza su arrendamiento",
                opciones.Value.ApagadoSegundos, _activas.Count);
        }
    }

    public override void Dispose()
    {
        _apagado.Dispose();
        base.Dispose();
    }

    private void Iniciar(EjecucionReclamada reclamada)
    {
        // Se anota antes de arrancar: si el intento termina de inmediato, quien lo quita ya lo encuentra.
        var terminado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _activas[reclamada.EjecucionId] = terminado.Task;
        estado.AjustarEnCurso(_activas.Count);

        _ = Task.Run(async () =>
        {
            try
            {
                await intentos.EjecutarAsync(reclamada, _apagado.Token);
            }
            catch (Exception excepcion)
            {
                // EjecutorDeIntentos atrapa lo que lance un manejador: esto es un fallo del propio trabajador.
                registro.LogError(excepcion, "Falló el intento {Intento} de la ejecución {Ejecucion}", reclamada.Intento, reclamada.EjecucionId);
            }
            finally
            {
                _activas.TryRemove(reclamada.EjecucionId, out _);
                estado.AjustarEnCurso(_activas.Count);
                terminado.SetResult();
            }
        });
    }
}
