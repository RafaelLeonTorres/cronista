using System.Globalization;
using System.Text.Json;
using Cronista.Core.Comun;

namespace Cronista.Core.Manejadores;

/// <summary>
/// La tarea <c>espera</c>: no hace nada durante unos segundos, anotando su avance. Sirve para ver el tiempo límite, la
/// cancelación y cómo un latido mantiene viva una ejecución larga.
/// </summary>
public sealed class ManejadorEspera : IManejadorDeTarea
{
    public const string TipoEspera = "espera";

    private const int SegundosMaximos = 600;

    private static readonly DescripcionDeTipo DescripcionDelTipo = new(
        TipoEspera,
        "Espera",
        "Espera unos segundos y termina bien. Sirve para probar el tiempo límite y la cancelación.",
        [
            new("segundos", "Segundos", TipoDeCampo.Entero, Obligatorio: true, Minimo: 1, Maximo: SegundosMaximos,
                Ayuda: "Si pasa del tiempo límite de la tarea, el intento se cancela."),
        ],
        ElementosJson.Desde("""{ "segundos": 10 }"""));

    private sealed record Parametros(int? Segundos);

    public string Tipo => TipoEspera;

    public DescripcionDeTipo Descripcion => DescripcionDelTipo;

    public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros)
    {
        var leidos = LectorDeParametros.Leer<Parametros>(parametros, out var error);
        if (leidos is null)
        {
            return [error!];
        }

        return leidos.Segundos is >= 1 and <= SegundosMaximos
            ? []
            : [new("segundos", $"Los segundos van de 1 a {SegundosMaximos}.")];
    }

    public async Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
    {
        var parametros = LectorDeParametros.Leer<Parametros>(contexto.Parametros, out var error)
            ?? throw new ErrorPermanente(error!.Mensaje);
        var segundos = parametros.Segundos is >= 1 and <= SegundosMaximos
            ? parametros.Segundos.Value
            : throw new ErrorPermanente($"Los segundos van de 1 a {SegundosMaximos}.");

        contexto.Registrar($"Espera de {segundos} segundos.");
        for (var transcurridos = 1; transcurridos <= segundos; transcurridos++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), contexto.Reloj, cancelacion);
            if (transcurridos % 5 == 0 && transcurridos < segundos)
            {
                contexto.Registrar(string.Create(CultureInfo.InvariantCulture, $"Van {transcurridos} de {segundos} segundos."));
            }
        }

        contexto.Registrar("Listo.");
    }
}

/// <summary>
/// La tarea <c>falla</c>: falla los primeros intentos y después sale bien. Sirve para ver los reintentos, la espera que
/// crece y el estado "fallida" sin depender de que un servicio de verdad se caiga.
/// </summary>
public sealed class ManejadorFalla : IManejadorDeTarea
{
    public const string TipoFalla = "falla";

    private static readonly DescripcionDeTipo DescripcionDelTipo = new(
        TipoFalla,
        "Falla controlada",
        "Falla a propósito los primeros intentos y después sale bien. Un fallo permanente termina la ejecución sin reintentos.",
        [
            new("fallosAntesDeExito", "Fallos antes del éxito", TipoDeCampo.Entero, Obligatorio: true, Minimo: 0, Maximo: 20,
                Ayuda: "Cuántos intentos fallan antes de que uno salga bien."),
            new("tipo", "Tipo de fallo", TipoDeCampo.Seleccion, Opciones: ["transitorio", "permanente"],
                Ayuda: "Transitorio se reintenta; permanente, no. Por omisión, transitorio."),
            new("duracionMs", "Duración (ms)", TipoDeCampo.Entero, Minimo: 0, Maximo: 10_000,
                Ayuda: "Cuánto tarda cada intento antes de fallar o salir bien. Por omisión, 200."),
        ],
        ElementosJson.Desde("""{ "fallosAntesDeExito": 2, "tipo": "transitorio", "duracionMs": 300 }"""));

    private sealed record Parametros(int? FallosAntesDeExito, string? Tipo, int? DuracionMs);

    public string Tipo => TipoFalla;

    public DescripcionDeTipo Descripcion => DescripcionDelTipo;

    public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros)
    {
        var leidos = LectorDeParametros.Leer<Parametros>(parametros, out var error);
        return leidos is null ? [error!] : Revisar(leidos);
    }

    public async Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
    {
        var parametros = LectorDeParametros.Leer<Parametros>(contexto.Parametros, out var error)
            ?? throw new ErrorPermanente(error!.Mensaje);
        if (Revisar(parametros) is { Count: > 0 } errores)
        {
            throw new ErrorPermanente($"Los parámetros ya no son válidos: {errores[0].Campo} {errores[0].Mensaje}");
        }

        var duracion = parametros.DuracionMs ?? 200;
        if (duracion > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(duracion), contexto.Reloj, cancelacion);
        }

        var fallos = parametros.FallosAntesDeExito!.Value;
        if (contexto.Intento <= fallos)
        {
            var mensaje = string.Create(CultureInfo.InvariantCulture,
                $"Falla controlada: el intento {contexto.Intento} es de los {fallos} que fallan.");
            contexto.Registrar(mensaje);
            throw parametros.Tipo == "permanente" ? new ErrorPermanente(mensaje) : new ErrorTransitorio(mensaje);
        }

        contexto.Registrar(string.Create(CultureInfo.InvariantCulture, $"Salió bien en el intento {contexto.Intento}."));
    }

    private static List<ErrorDeCampo> Revisar(Parametros parametros)
    {
        var errores = new List<ErrorDeCampo>();
        if (parametros.FallosAntesDeExito is not (>= 0 and <= 20))
        {
            errores.Add(new("fallosAntesDeExito", "Los fallos antes del éxito van de 0 a 20."));
        }

        if (parametros.Tipo is not (null or "transitorio" or "permanente"))
        {
            errores.Add(new("tipo", "El tipo de fallo es transitorio o permanente."));
        }

        if (parametros.DuracionMs is < 0 or > 10_000)
        {
            errores.Add(new("duracionMs", "La duración va de 0 a 10,000 milisegundos."));
        }

        return errores;
    }
}
