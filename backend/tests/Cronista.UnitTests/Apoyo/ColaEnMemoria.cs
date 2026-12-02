using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Reintentos;

namespace Cronista.UnitTests.Apoyo;

/// <summary>
/// Una cola de ejecuciones en memoria con las mismas reglas que la de PostgreSQL (reclamar, arrendar, cerrar con cercado,
/// recuperar), para probar al trabajador sin base de datos. Que la de PostgreSQL cumple esas reglas lo prueban las pruebas de
/// integración.
/// </summary>
internal sealed class ColaEnMemoria : IColaDeEjecuciones
{
    private readonly object _candado = new();

    public sealed class Registro
    {
        public Guid Id { get; } = Guid.NewGuid();

        public Guid TareaId { get; } = Guid.NewGuid();

        public string Nombre { get; set; } = "Tarea de prueba";

        public string Tipo { get; set; } = "falla";

        public JsonElement Parametros { get; set; } = ElementosJson.Vacio;

        public EstadoDeEjecucion Estado { get; set; } = EstadoDeEjecucion.Pendiente;

        public int IntentosHechos { get; set; }

        public int Fallos { get; set; }

        public int IntentosMaximos { get; set; } = 3;

        public PoliticaDeReintentos Reintentos { get; set; } = new(3, EstrategiaDeEspera.Fija, 5, 2, 300, TipoDeJitter.Ninguno);

        public int TiempoLimiteSegundos { get; set; } = 60;

        public DateTimeOffset ProgramadaPara { get; set; } = Contextos.Programada;

        public DateTimeOffset DisponibleDesde { get; set; } = Contextos.Programada;

        public string? TrabajadorId { get; set; }

        public DateTimeOffset? ArrendadaHasta { get; set; }

        public bool CancelacionSolicitada { get; set; }

        public string? Mensaje { get; set; }

        public DateTimeOffset? TerminadaEn { get; set; }

        public List<IntentoRegistrado> Intentos { get; } = [];
    }

    public sealed record IntentoRegistrado(int Numero, EstadoDeIntento Estado, string? Error, string Salida, TimeSpan? Duracion);

    public List<Registro> Ejecuciones { get; } = [];

    /// <summary>Los cierres que la cola aceptó.</summary>
    public List<TerminoDeIntento> Aceptados { get; } = [];

    /// <summary>Los cierres que rechazó por el cercado.</summary>
    public List<TerminoDeIntento> Rechazados { get; } = [];

    public int Renovaciones { get; private set; }

    /// <summary>Hace que toda renovación lance un error, como si la base de datos no respondiera.</summary>
    public bool FallanLasRenovaciones { get; set; }

    /// <summary>Hace que escribir un resultado lance un error.</summary>
    public bool FallaTerminar { get; set; }

    public Registro Agregar(Action<Registro>? ajustar = null)
    {
        var registro = new Registro();
        ajustar?.Invoke(registro);
        lock (_candado)
        {
            Ejecuciones.Add(registro);
        }

        return registro;
    }

    public Task<IReadOnlyList<EjecucionReclamada>> ReclamarAsync(
        string trabajadorId, int cantidad, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        lock (_candado)
        {
            var elegidas = Ejecuciones
                .Where(e => e.Estado is EstadoDeEjecucion.Pendiente or EstadoDeEjecucion.EsperandoReintento && e.DisponibleDesde <= ahora)
                .OrderBy(e => e.DisponibleDesde)
                .Take(cantidad)
                .ToList();

            foreach (var e in elegidas)
            {
                e.Estado = EstadoDeEjecucion.EnCurso;
                e.TrabajadorId = trabajadorId;
                e.ArrendadaHasta = ahora + arriendo;
                e.IntentosHechos++;
                e.Intentos.Add(new IntentoRegistrado(e.IntentosHechos, EstadoDeIntento.EnCurso, null, "", null));
            }

            return Task.FromResult<IReadOnlyList<EjecucionReclamada>>(
            [
                .. elegidas.Select(e => new EjecucionReclamada(
                    e.Id, e.TareaId, e.Nombre, e.Tipo, e.Parametros, e.IntentosHechos, e.Fallos, e.IntentosMaximos, e.Reintentos,
                    e.TiempoLimiteSegundos, e.ProgramadaPara)),
            ]);
        }
    }

    public Task<LatidoDeEjecucion> RenovarAsync(
        Guid ejecucionId, int intento, string trabajadorId, TimeSpan arriendo, DateTimeOffset ahora, CancellationToken cancelacion)
    {
        if (FallanLasRenovaciones)
        {
            throw new InvalidOperationException("La base de datos no responde.");
        }

        lock (_candado)
        {
            Renovaciones++;
            var e = Ejecuciones.Single(x => x.Id == ejecucionId);
            if (e.Estado != EstadoDeEjecucion.EnCurso || e.TrabajadorId != trabajadorId || e.IntentosHechos != intento)
            {
                return Task.FromResult(new LatidoDeEjecucion(false, false));
            }

            e.ArrendadaHasta = ahora + arriendo;
            return Task.FromResult(new LatidoDeEjecucion(true, e.CancelacionSolicitada));
        }
    }

    public Task<bool> TerminarAsync(TerminoDeIntento termino, CancellationToken cancelacion)
    {
        if (FallaTerminar)
        {
            throw new InvalidOperationException("La base de datos no responde.");
        }

        lock (_candado)
        {
            var e = Ejecuciones.Single(x => x.Id == termino.EjecucionId);
            if (e.Estado != EstadoDeEjecucion.EnCurso || e.TrabajadorId != termino.TrabajadorId || e.IntentosHechos != termino.Intento)
            {
                Rechazados.Add(termino);
                return Task.FromResult(false);
            }

            Aceptados.Add(termino);
            e.TrabajadorId = null;
            e.ArrendadaHasta = null;
            switch (termino.Resultado)
            {
                case ResultadoDelIntento.Exito:
                    e.Estado = EstadoDeEjecucion.Exitosa;
                    e.TerminadaEn = termino.Cuando;
                    e.Mensaje = null;
                    break;
                case ResultadoDelIntento.Cancelado:
                    e.Estado = EstadoDeEjecucion.Cancelada;
                    e.TerminadaEn = termino.Cuando;
                    break;
                case ResultadoDelIntento.Devuelto:
                    e.Estado = EstadoDeEjecucion.Pendiente;
                    e.DisponibleDesde = termino.Cuando;
                    break;
                case ResultadoDelIntento.Fallo when termino.Decision is DecisionDeFallo.Reintentar reintento:
                    e.Estado = EstadoDeEjecucion.EsperandoReintento;
                    e.Fallos++;
                    e.DisponibleDesde = reintento.Cuando;
                    e.Mensaje = termino.Error;
                    break;
                case ResultadoDelIntento.Fallo:
                    e.Estado = EstadoDeEjecucion.Fallida;
                    e.Fallos++;
                    e.TerminadaEn = termino.Cuando;
                    e.Mensaje = termino.Error;
                    break;
            }

            var indice = e.Intentos.FindIndex(i => i.Numero == termino.Intento);
            e.Intentos[indice] = new IntentoRegistrado(termino.Intento, termino.EstadoDelIntento, termino.Error, termino.Salida, termino.Duracion);
            return Task.FromResult(true);
        }
    }

    public Task<int> RecuperarVencidasAsync(
        DateTimeOffset ahora, Func<EjecucionHuerfana, DecisionDeFallo> decidir, int lote, CancellationToken cancelacion)
    {
        lock (_candado)
        {
            var vencidas = Ejecuciones.Where(e => e.Estado == EstadoDeEjecucion.EnCurso && e.ArrendadaHasta < ahora).Take(lote).ToList();
            foreach (var e in vencidas)
            {
                var trabajador = e.TrabajadorId;
                var decision = e.CancelacionSolicitada
                    ? null
                    : decidir(new EjecucionHuerfana(e.Id, e.TareaId, e.IntentosHechos, e.Fallos, e.IntentosMaximos, e.Reintentos, trabajador));
                e.TrabajadorId = null;
                e.ArrendadaHasta = null;
                var indice = e.Intentos.FindIndex(i => i.Numero == e.IntentosHechos);
                e.Intentos[indice] = e.Intentos[indice] with { Estado = EstadoDeIntento.Interrumpido };
                switch (decision)
                {
                    case null:
                        e.Estado = EstadoDeEjecucion.Cancelada;
                        e.TerminadaEn = ahora;
                        break;
                    case DecisionDeFallo.Reintentar reintento:
                        e.Estado = EstadoDeEjecucion.EsperandoReintento;
                        e.Fallos++;
                        e.DisponibleDesde = reintento.Cuando;
                        break;
                    default:
                        e.Estado = EstadoDeEjecucion.Fallida;
                        e.Fallos++;
                        e.TerminadaEn = ahora;
                        break;
                }
            }

            return Task.FromResult(vencidas.Count);
        }
    }
}

/// <summary>Un tipo de tarea que hace lo que diga una función, para armar escenarios en las pruebas.</summary>
internal sealed class ManejadorPorFuncion(string tipo, Func<ContextoDeEjecucion, CancellationToken, Task> accion) : IManejadorDeTarea
{
    public string Tipo => tipo;

    public DescripcionDeTipo Descripcion => new(tipo, tipo, tipo, [], ElementosJson.Vacio);

    public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros) => [];

    public Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion) => accion(contexto, cancelacion);
}

internal static class Esperar
{
    /// <summary>Espera, en tiempo real, a que se cumpla la condición (las pruebas con reloj de mentira terminan en otro hilo).</summary>
    public static async Task HastaAsync(Func<bool> condicion, string descripcion = "la condición", int milisegundos = 10_000)
    {
        using var limite = new CancellationTokenSource(milisegundos);
        while (!condicion())
        {
            try
            {
                await Task.Delay(10, limite.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"No se cumplió en {milisegundos} ms: {descripcion}.");
            }
        }
    }
}

internal static class EsperarConReloj
{
    /// <summary>
    /// Espera a que se cumpla la condición adelantando el reloj de mentira un paso en cada vuelta. Un ciclo de fondo registra su
    /// espera en otro hilo, y adelantar el reloj una sola vez puede ocurrir antes de que la registre; así no importa.
    /// </summary>
    public static Task HastaAvanzandoAsync(
        Microsoft.Extensions.Time.Testing.FakeTimeProvider reloj, TimeSpan paso, Func<bool> condicion, string descripcion = "la condición") =>
        Esperar.HastaAsync(
            () =>
            {
                if (condicion())
                {
                    return true;
                }

                reloj.Advance(paso);
                return false;
            },
            descripcion);
}

/// <summary>Un azar fijo, para que el jitter dé siempre lo mismo.</summary>
internal sealed class AzarFijo(double valor = 0) : Cronista.Trabajador.Servicios.IFuenteDeAzar
{
    public double Siguiente() => valor;
}
