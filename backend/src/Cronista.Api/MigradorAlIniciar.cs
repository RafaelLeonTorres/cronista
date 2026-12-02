using Cronista.Datos.Siembra;

namespace Cronista.Api;

/// <summary>Antes de atender solicitudes, la base de datos queda migrada y, si estaba vacía, con las tareas de ejemplo.</summary>
internal sealed class MigradorAlIniciar(Sembrador sembrador) : IHostedService
{
    public Task StartAsync(CancellationToken cancelacion) => sembrador.PrepararAsync(cancelacion);

    public Task StopAsync(CancellationToken cancelacion) => Task.CompletedTask;
}

/// <summary>
/// Para que las pruebas de integración arranquen la API con <c>WebApplicationFactory</c> sin chocar con el <c>Program</c> del
/// trabajador (los dos proyectos tienen uno, en el espacio de nombres global): basta cualquier tipo público del ensamblado.
/// </summary>
public sealed class AplicacionDeLaApi;
