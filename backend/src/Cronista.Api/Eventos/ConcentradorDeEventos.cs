using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Cronista.Api.Seguridad;
using Cronista.Datos.Cola;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Cronista.Api.Eventos;

/// <summary>Un aviso para el navegador: qué cambió (<c>ejecuciones</c>, <c>tareas</c>, <c>trabajadores</c>) y, si se sabe, de qué tarea.</summary>
/// <param name="Datos">El JSON tal como llegó por <c>NOTIFY</c>.</param>
public sealed record EventoDelPanel(string Tipo, string Datos);

/// <summary>Una conexión abierta de un navegador; al cerrarla deja de recibir avisos.</summary>
public sealed class SuscripcionDeEventos(ChannelReader<EventoDelPanel> lector, Action alCerrar) : IDisposable
{
    public ChannelReader<EventoDelPanel> Lector { get; } = lector;

    public void Dispose() => alCerrar();
}

/// <summary>
/// Escucha los avisos de PostgreSQL (<c>LISTEN cronista</c>) con una sola conexión y los reparte a todos los navegadores que
/// tienen abierta la conexión de eventos. Los avisos solo dicen "algo cambió": el navegador vuelve a pedir lo que le interesa.
/// Si la conexión con la base de datos se cae, se reintenta con espera creciente y, al volver, se avisa a todos con un evento
/// <c>reconectado</c> para que lean de nuevo (los avisos que cayeron mientras tanto se perdieron).
/// </summary>
public sealed class ConcentradorDeEventos(NpgsqlDataSource datos, IOptions<LimitesOptions> limites, ILogger<ConcentradorDeEventos> registro) : BackgroundService
{
    private const int AvisosPorNavegador = 64;
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, Channel<EventoDelPanel>> _suscriptores = new();

    public int Suscriptores => _suscriptores.Count;

    /// <summary>Si la conexión que escucha a PostgreSQL ya está lista. Los avisos que ocurren antes no llegan.</summary>
    public bool Escuchando { get; private set; }

    /// <summary>Abre una suscripción, o devuelve <c>null</c> si ya hay el máximo de conexiones abiertas.</summary>
    public SuscripcionDeEventos? Suscribir()
    {
        if (_suscriptores.Count >= limites.Value.ConexionesDeEventos)
        {
            return null;
        }

        // Si un navegador es lento, lo que se acumula se descarta (lo más viejo): un aviso perdido no importa, el siguiente dice lo mismo.
        var canal = Channel.CreateBounded<EventoDelPanel>(new BoundedChannelOptions(AvisosPorNavegador)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        var id = Guid.NewGuid();
        _suscriptores[id] = canal;
        return new SuscripcionDeEventos(canal.Reader, () =>
        {
            _suscriptores.TryRemove(id, out _);
            canal.Writer.TryComplete();
        });
    }

    /// <summary>Reparte un aviso a todos los suscriptores. Es pública para que las pruebas puedan simular avisos.</summary>
    public void Difundir(string carga)
    {
        var evento = new EventoDelPanel(TipoDe(carga), carga);
        foreach (var canal in _suscriptores.Values)
        {
            canal.Writer.TryWrite(evento);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken parada)
    {
        var espera = TimeSpan.FromSeconds(1);
        while (!parada.IsCancellationRequested)
        {
            try
            {
                await using var conexion = await datos.OpenConnectionAsync(parada);
                conexion.Notification += (_, aviso) => Difundir(aviso.Payload);
                await using (var escuchar = new NpgsqlCommand($"LISTEN {Avisos.Canal}", conexion))
                {
                    await escuchar.ExecuteNonQueryAsync(parada);
                }

                registro.LogInformation("Escuchando los avisos de la base de datos");
                espera = TimeSpan.FromSeconds(1);
                Escuchando = true;
                Difundir(Avisos.Carga("reconectado"));

                while (!parada.IsCancellationRequested)
                {
                    await conexion.WaitAsync(parada);
                }
            }
            catch (OperationCanceledException) when (parada.IsCancellationRequested)
            {
                break;
            }
            catch (Exception excepcion)
            {
                Escuchando = false;
                registro.LogWarning("Se perdió la conexión con la base de datos para los avisos ({Mensaje}); se reintenta en {Espera} s", excepcion.Message, espera.TotalSeconds);
                try
                {
                    await Task.Delay(espera, parada);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                espera = TimeSpan.FromSeconds(Math.Min(EsperaMaxima.TotalSeconds, espera.TotalSeconds * 2));
            }
        }

        foreach (var canal in _suscriptores.Values)
        {
            canal.Writer.TryComplete();
        }
    }

    private static string TipoDe(string carga)
    {
        try
        {
            using var documento = JsonDocument.Parse(carga);
            if (documento.RootElement.TryGetProperty("t", out var tipo) && tipo.ValueKind == JsonValueKind.String && tipo.GetString() is { Length: > 0 } texto)
            {
                return texto;
            }
        }
        catch (JsonException)
        {
            // Un aviso que no es de Cronista: se reparte como un cambio cualquiera.
        }

        return "cambio";
    }
}
