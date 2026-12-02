using Cronista.Core.Ejecuciones;
using Cronista.Core.Reintentos;
using Cronista.Datos.Modelo;
using Cronista.Trabajador.Configuracion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cronista.Trabajador.Servicios;

/// <summary>
/// Cada segundo busca las tareas cuya hora ya llegó y crea sus ejecuciones. Todos los trabajadores lo hacen a la vez: la base
/// de datos reparte las tareas (<c>SKIP LOCKED</c>) y no deja planear dos veces la misma ocurrencia.
/// </summary>
public sealed class Planificador(
    IPlanificacion planificacion,
    EstadoDelTrabajador estado,
    IOptions<OpcionesDelTrabajador> opciones,
    TimeProvider reloj,
    ILogger<Planificador> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken parada) =>
        await Ciclos.RepetirAsync(
            opciones.Value.Sondeo, reloj, registro, "el planificador", parada,
            async () =>
            {
                await CicloAsync(parada);
                estado.RegistrarCicloDelPlanificador(reloj.GetUtcNow());
            });

    /// <summary>Planifica todo lo vencido, por lotes. Devuelve cuántas tareas planificó.</summary>
    public async Task<int> CicloAsync(CancellationToken cancelacion)
    {
        var configuracion = opciones.Value;
        var total = 0;
        int hechas;
        do
        {
            var ahora = reloj.GetUtcNow();
            hechas = await planificacion.PlanificarAsync(
                ahora,
                configuracion.LoteDePlanificacion,
                tarea => PlanificadorDeOcurrencias.Planificar(tarea, ahora, configuracion.Tolerancia, configuracion.MaximoDeActivasPorTarea),
                cancelacion);
            total += hechas;
        }
        while (hechas >= configuracion.LoteDePlanificacion && !cancelacion.IsCancellationRequested);

        if (total > 0)
        {
            registro.LogDebug("Se planificaron {Cantidad} tareas", total);
        }

        return total;
    }
}

/// <summary>
/// Cada diez segundos busca las ejecuciones en curso con el arrendamiento vencido (su trabajador murió o quedó aislado) y las
/// manda a reintentar o las da por fallidas. Cuenta como un fallo, así una tarea que tumba el proceso en cada intento se agota.
/// </summary>
public sealed class Recuperador(
    IColaDeEjecuciones cola,
    IFuenteDeAzar azar,
    IOptions<OpcionesDelTrabajador> opciones,
    TimeProvider reloj,
    ILogger<Recuperador> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken parada) =>
        await Ciclos.RepetirAsync(
            TimeSpan.FromSeconds(opciones.Value.RecuperacionSegundos), reloj, registro, "el recuperador", parada,
            () => CicloAsync(parada));

    /// <summary>Recupera todo lo vencido, por lotes. Devuelve cuántas ejecuciones recuperó.</summary>
    public async Task<int> CicloAsync(CancellationToken cancelacion)
    {
        var total = 0;
        int hechas;
        do
        {
            var ahora = reloj.GetUtcNow();
            hechas = await cola.RecuperarVencidasAsync(
                ahora,
                huerfana => DecisionDeFallo.Decidir(
                    huerfana.Reintentos, huerfana.IntentosMaximos, huerfana.Fallos + 1, esReintentable: true, null, ahora, azar.Siguiente()),
                opciones.Value.LoteDeRecuperacion,
                cancelacion);
            total += hechas;
        }
        while (hechas >= opciones.Value.LoteDeRecuperacion && !cancelacion.IsCancellationRequested);

        if (total > 0)
        {
            registro.LogWarning("Se recuperaron {Cantidad} ejecuciones con el arrendamiento vencido", total);
        }

        return total;
    }
}

/// <summary>Anota en la base de datos, cada pocos segundos, que este trabajador sigue vivo; al apagarse, que se detuvo.</summary>
public sealed class LatidoDelTrabajador(
    IRegistroDeTrabajadores registroDeTrabajadores,
    EstadoDelTrabajador estado,
    IOptions<OpcionesDelTrabajador> opciones,
    TimeProvider reloj,
    ILogger<LatidoDelTrabajador> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken parada) =>
        await Ciclos.RepetirAsync(
            TimeSpan.FromSeconds(opciones.Value.LatidoDelTrabajadorSegundos), reloj, registro, "el latido del trabajador", parada,
            () => LatirAsync(parada));

    public async Task LatirAsync(CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        await registroDeTrabajadores.LatirAsync(
            new InstanciaDeTrabajador(estado.Id, estado.Host, VersionDelServicio, estado.Capacidad, estado.EnCurso, estado.IniciadoEn),
            ahora,
            cancelacion);
        estado.RegistrarLatido(ahora);
    }

    public override async Task StopAsync(CancellationToken cancelacion)
    {
        await base.StopAsync(cancelacion);
        try
        {
            await registroDeTrabajadores.DetenerAsync(estado.Id, reloj.GetUtcNow(), cancelacion);
        }
        catch (Exception excepcion)
        {
            registro.LogWarning(excepcion, "No se pudo anotar que el trabajador se detuvo");
        }
    }

    private static string VersionDelServicio =>
        typeof(LatidoDelTrabajador).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}

/// <summary>Antes de hacer nada, espera a que la base de datos tenga el esquema al día: lo migra la API y puede tardar unos segundos.</summary>
public sealed class EsperaDelEsquema(
    IServiceScopeFactory ambitos,
    IOptions<OpcionesDelTrabajador> opciones,
    TimeProvider reloj,
    ILogger<EsperaDelEsquema> registro) : IHostedService
{
    public async Task StartAsync(CancellationToken cancelacion)
    {
        var limite = reloj.GetUtcNow().AddSeconds(opciones.Value.EsperarEsquemaSegundos);
        while (true)
        {
            try
            {
                await using var ambito = ambitos.CreateAsyncScope();
                var contexto = ambito.ServiceProvider.GetRequiredService<CronistaDbContext>();
                var pendientes = (await contexto.Database.GetPendingMigrationsAsync(cancelacion)).Count();
                if (pendientes == 0)
                {
                    registro.LogInformation("El esquema de la base de datos está al día");
                    return;
                }

                registro.LogInformation("Falta aplicar {Pendientes} migraciones: se espera a que la API las aplique", pendientes);
            }
            catch (Exception excepcion) when (excepcion is not OperationCanceledException)
            {
                registro.LogWarning("La base de datos todavía no responde ({Mensaje}); se espera", excepcion.Message);
            }

            if (reloj.GetUtcNow() >= limite)
            {
                throw new InvalidOperationException(
                    $"La base de datos no tuvo el esquema esperado en {opciones.Value.EsperarEsquemaSegundos} s. ¿Está corriendo la API, que aplica las migraciones?");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), reloj, cancelacion);
        }
    }

    public Task StopAsync(CancellationToken cancelacion) => Task.CompletedTask;
}

/// <summary>El ciclo de siempre de un servicio periódico: hacer algo, esperar, y no morirse si una vez sale mal.</summary>
internal static class Ciclos
{
    public static async Task RepetirAsync(
        TimeSpan cada, TimeProvider reloj, ILogger registro, string quien, CancellationToken parada, Func<Task> accion)
    {
        while (!parada.IsCancellationRequested)
        {
            try
            {
                await accion();
            }
            catch (OperationCanceledException) when (parada.IsCancellationRequested)
            {
                return;
            }
            catch (Exception excepcion)
            {
                registro.LogError(excepcion, "Falló un ciclo de {Servicio}; se intenta de nuevo", quien);
            }

            try
            {
                await Task.Delay(cada, reloj, parada);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
