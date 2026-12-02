using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Reintentos;
using Cronista.Trabajador.Configuracion;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cronista.Trabajador.Servicios;

/// <summary>
/// Corre un intento de principio a fin: arma el contexto, deja que un latido renueve el arrendamiento mientras el manejador
/// trabaja, aplica el tiempo límite y la cancelación (de una persona o del apagado), juzga cómo terminó y lo escribe en la
/// cola. Es la pieza donde se juntan los reintentos, el cercado y el apagado ordenado, y se prueba contra una cola falsa.
/// </summary>
public sealed class EjecutorDeIntentos(
    IColaDeEjecuciones cola,
    CatalogoDeManejadores catalogo,
    IProveedorDeSecretos secretos,
    IFuenteDeAzar azar,
    IOptions<OpcionesDelTrabajador> opciones,
    EstadoDelTrabajador trabajador,
    TimeProvider reloj,
    ILogger<EjecutorDeIntentos> registro)
{
    /// <summary>Cuánto se espera a que la base de datos acepte el resultado de un intento.</summary>
    private static readonly TimeSpan PlazoParaEscribir = TimeSpan.FromSeconds(15);

    /// <summary>Cómo terminó el manejador, juzgado a partir de lo que lanzó y de por qué se canceló (si se canceló).</summary>
    private sealed record Veredicto(
        ResultadoDelIntento Resultado,
        EstadoDeIntento EstadoDelIntento,
        string? Error,
        bool EsReintentable = false,
        TimeSpan? EsperarAlMenos = null);

    public async Task EjecutarAsync(EjecucionReclamada reclamada, CancellationToken apagado)
    {
        var inicio = reloj.GetTimestamp();
        using var alcance = registro.BeginScope(new Dictionary<string, object>
        {
            ["Ejecucion"] = reclamada.EjecucionId,
            ["Tarea"] = reclamada.NombreDeTarea,
            ["Intento"] = reclamada.Intento,
        });

        var contexto = new ContextoDeEjecucion
        {
            EjecucionId = reclamada.EjecucionId,
            TareaId = reclamada.TareaId,
            Intento = reclamada.Intento,
            IntentosMaximos = reclamada.IntentosMaximos,
            ProgramadaPara = reclamada.ProgramadaPara,
            Parametros = reclamada.Parametros,
            Reloj = reloj,
            Secretos = secretos,
        };

        // Cuatro razones para dejar de correr, cada una con su propia fuente para saber cuál fue: el tiempo límite, que alguien
        // pidiera cancelar, que se perdiera el arrendamiento y el apagado del trabajador.
        using var tiempoLimite = new CancellationTokenSource(TimeSpan.FromSeconds(reclamada.TiempoLimiteSegundos), reloj);
        using var pedidaPorUnaPersona = new CancellationTokenSource();
        using var arriendoPerdido = new CancellationTokenSource();
        using var detenerElLatido = new CancellationTokenSource();
        using var enlazada = CancellationTokenSource.CreateLinkedTokenSource(
            apagado, tiempoLimite.Token, pedidaPorUnaPersona.Token, arriendoPerdido.Token);

        registro.LogInformation(
            "Empieza el intento {Intento} de {Maximo} de «{Tarea}» ({Tipo})", reclamada.Intento, reclamada.IntentosMaximos, reclamada.NombreDeTarea, reclamada.Tipo);
        var latido = MantenerElArriendoAsync(reclamada, pedidaPorUnaPersona, arriendoPerdido, detenerElLatido.Token);

        Exception? fallo = null;
        try
        {
            var manejador = catalogo.Buscar(reclamada.Tipo)
                ?? throw new ErrorPermanente($"No existe el tipo de tarea «{reclamada.Tipo}».");
            await manejador.EjecutarAsync(contexto, enlazada.Token);
        }
        catch (Exception excepcion)
        {
            fallo = excepcion;
        }

        await detenerElLatido.CancelAsync();
        await latido;

        var duracion = reloj.GetElapsedTime(inicio);
        var veredicto = Juzgar(fallo, apagado, pedidaPorUnaPersona, tiempoLimite, arriendoPerdido, reclamada.TiempoLimiteSegundos);
        if (veredicto is null)
        {
            // El arrendamiento se perdió: otro trabajador es el dueño del intento y nada de lo que escribamos valdría.
            registro.LogWarning("Se perdió el arrendamiento del intento {Intento}: se descarta lo que haya hecho", reclamada.Intento);
            return;
        }

        await CerrarAsync(reclamada, contexto, veredicto, duracion);
    }

    private async Task CerrarAsync(EjecucionReclamada reclamada, ContextoDeEjecucion contexto, Veredicto veredicto, TimeSpan duracion)
    {
        var ahora = reloj.GetUtcNow();
        DecisionDeFallo? decision = null;
        switch (veredicto.Resultado)
        {
            case ResultadoDelIntento.Fallo:
                contexto.Registrar($"Error: {veredicto.Error}");
                decision = DecisionDeFallo.Decidir(
                    reclamada.Reintentos, reclamada.IntentosMaximos, reclamada.Fallos + 1,
                    veredicto.EsReintentable, veredicto.EsperarAlMenos, ahora, azar.Siguiente());
                contexto.Registrar(decision switch
                {
                    DecisionDeFallo.Reintentar reintento =>
                        $"Se reintenta en {reintento.Espera.TotalSeconds:0.#} s (fallo {reclamada.Fallos + 1} de {reclamada.IntentosMaximos} intentos).",
                    DecisionDeFallo.Rendirse { Motivo: MotivoDeRendicion.ErrorPermanente } => "El error es permanente: no se reintenta.",
                    _ => $"Se agotaron los {reclamada.IntentosMaximos} intentos.",
                });
                break;
            case ResultadoDelIntento.Cancelado:
                contexto.Registrar("Se canceló el intento.");
                break;
            case ResultadoDelIntento.Devuelto:
                contexto.Registrar("El trabajador se apagó: la ejecución vuelve a la cola.");
                break;
        }

        var termino = new TerminoDeIntento(
            reclamada.EjecucionId, reclamada.Intento, trabajador.Id, ahora, veredicto.Resultado, veredicto.EstadoDelIntento,
            contexto.Salida, duracion, veredicto.Error, decision);

        registro.LogInformation(
            "Terminó el intento {Intento}: {Resultado} en {Milisegundos:0} ms", reclamada.Intento, veredicto.EstadoDelIntento, duracion.TotalMilliseconds);

        // Se escribe aunque el trabajador se esté apagando: es justo cuando más importa devolver la ejecución a la cola.
        using var plazo = new CancellationTokenSource(PlazoParaEscribir, reloj);
        try
        {
            if (!await cola.TerminarAsync(termino, plazo.Token))
            {
                registro.LogWarning("Se descartó el resultado del intento {Intento}: la ejecución ya no era de este trabajador", reclamada.Intento);
            }
        }
        catch (Exception excepcion)
        {
            // Sin base de datos no hay nada más que hacer: al vencer el arrendamiento, otro trabajador recupera la ejecución.
            registro.LogError(excepcion, "No se pudo escribir el resultado del intento {Intento}; se recuperará al vencer su arrendamiento", reclamada.Intento);
        }
    }

    /// <summary>Qué fue lo que pasó: salió bien, falló (y de qué clase), alguien la canceló, se acabó el tiempo o el trabajador se apaga. <c>null</c> si se perdió el arrendamiento.</summary>
    private Veredicto? Juzgar(
        Exception? fallo,
        CancellationToken apagado,
        CancellationTokenSource pedidaPorUnaPersona,
        CancellationTokenSource tiempoLimite,
        CancellationTokenSource arriendoPerdido,
        int tiempoLimiteSegundos)
    {
        if (fallo is null)
        {
            return new Veredicto(ResultadoDelIntento.Exito, EstadoDeIntento.Exitoso, null);
        }

        if (arriendoPerdido.IsCancellationRequested)
        {
            return null;
        }

        // Si algo canceló el intento, lo que lanzó el manejador (casi siempre un OperationCanceledException, a veces otra cosa
        // por tener un flujo cerrado a medias) es consecuencia de eso: lo que cuenta es quién canceló.
        if (apagado.IsCancellationRequested)
        {
            return new Veredicto(ResultadoDelIntento.Devuelto, EstadoDeIntento.Interrumpido, null);
        }

        if (pedidaPorUnaPersona.IsCancellationRequested)
        {
            return new Veredicto(ResultadoDelIntento.Cancelado, EstadoDeIntento.Cancelado, null);
        }

        if (tiempoLimite.IsCancellationRequested)
        {
            return new Veredicto(
                ResultadoDelIntento.Fallo, EstadoDeIntento.TiempoAgotado, $"Se agotó el tiempo límite de {tiempoLimiteSegundos} s.", EsReintentable: true);
        }

        return fallo switch
        {
            ErrorDeTarea error => new Veredicto(ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido, error.Message, error.EsReintentable, error.EsperarAlMenos),
            OperationCanceledException => new Veredicto(
                ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido, "El manejador canceló el intento por su cuenta.", EsReintentable: true),
            _ => InesperadoComoFallo(fallo),
        };
    }

    private Veredicto InesperadoComoFallo(Exception fallo)
    {
        // El mensaje y el tipo van a la salida; el seguimiento de la pila, solo al registro del servidor.
        registro.LogError(fallo, "Error inesperado en un manejador");
        return new Veredicto(
            ResultadoDelIntento.Fallo, EstadoDeIntento.Fallido, $"Error inesperado ({fallo.GetType().Name}): {fallo.Message}", EsReintentable: true);
    }

    /// <summary>
    /// Mientras el manejador corre, renueva el arrendamiento cada latido y se entera de si alguien pidió cancelar. Si ya no es
    /// el dueño (otro trabajador recuperó la ejecución), o si lleva un arrendamiento entero sin poder renovarlo, avisa para
    /// que el manejador se detenga: seguir trabajando sería competir con quien ya la tiene.
    /// </summary>
    private async Task MantenerElArriendoAsync(
        EjecucionReclamada reclamada, CancellationTokenSource pedidaPorUnaPersona, CancellationTokenSource arriendoPerdido, CancellationToken parar)
    {
        var configuracion = opciones.Value;
        var ultimoLatidoBueno = reloj.GetUtcNow();
        using var temporizador = new PeriodicTimer(configuracion.Latido, reloj);
        try
        {
            while (await temporizador.WaitForNextTickAsync(parar))
            {
                try
                {
                    var ahora = reloj.GetUtcNow();
                    var latido = await cola.RenovarAsync(reclamada.EjecucionId, reclamada.Intento, trabajador.Id, configuracion.Arriendo, ahora, parar);
                    if (!latido.Vigente)
                    {
                        registro.LogWarning("La ejecución ya no es de este trabajador: se detiene el intento {Intento}", reclamada.Intento);
                        await arriendoPerdido.CancelAsync();
                        return;
                    }

                    ultimoLatidoBueno = ahora;
                    if (latido.CancelacionSolicitada && !pedidaPorUnaPersona.IsCancellationRequested)
                    {
                        registro.LogInformation("Alguien pidió cancelar la ejecución {Ejecucion}", reclamada.EjecucionId);
                        await pedidaPorUnaPersona.CancelAsync();
                    }
                }
                catch (Exception excepcion) when (excepcion is not OperationCanceledException)
                {
                    registro.LogWarning(excepcion, "No se pudo renovar el arrendamiento; se intenta en el siguiente latido");
                    if (reloj.GetUtcNow() - ultimoLatidoBueno >= configuracion.Arriendo)
                    {
                        registro.LogError("Pasó un arrendamiento entero sin renovarlo: se da por perdido");
                        await arriendoPerdido.CancelAsync();
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // El manejador terminó: ya no hace falta latir.
        }
    }
}
